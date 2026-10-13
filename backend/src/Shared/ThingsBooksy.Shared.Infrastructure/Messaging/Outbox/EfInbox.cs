using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThingsBooksy.Shared.Abstractions.Time;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public class EfInbox<T> : IInbox where T : DbContext
{
    private readonly T _dbContext;
    private readonly DbSet<InboxMessage> _set;
    private readonly IClock _clock;
    private readonly ILogger<EfInbox<T>> _logger;
    private readonly bool _transactionsEnabled;
    private readonly InboxRetryPolicy _retryPolicy;

    public bool Enabled { get; }

    public EfInbox(T dbContext, IClock clock, IOptions<OutboxOptions> outboxOptions, ILogger<EfInbox<T>> logger)
    {
        _dbContext = dbContext;
        _set = dbContext.Set<InboxMessage>();
        _clock = clock;
        _logger = logger;
        Enabled = outboxOptions.Value.Enabled;
        _transactionsEnabled = !outboxOptions.Value.TransactionsDisabled;
        _retryPolicy = InboxRetryPolicy.From(outboxOptions.Value);
    }

    public async Task<InboxResult> HandleAsync(Guid messageId, string name, Func<Task> handler)
    {
        var module = _dbContext.GetModuleName();
        if (!Enabled)
        {
            _logger.LogWarning($"Outbox is disabled ('{module}'), incoming messages won't be processed.");
            return new InboxResult(InboxStatus.Pending);
        }

        var existing = await _set.AsNoTracking().SingleOrDefaultAsync(m => m.Id == messageId);
        if (existing?.ProcessedAt is not null)
        {
            _logger.LogTrace($"Message with ID: '{messageId}' was already processed ('{module}').");
            return new InboxResult(InboxStatus.Processed, existing.Attempts, existing.LastError);
        }

        if (existing?.FailedAt is not null)
        {
            return new InboxResult(InboxStatus.Parked, existing.Attempts, existing.LastError);
        }

        if (existing?.NextAttemptAt > _clock.CurrentDate())
        {
            return new InboxResult(InboxStatus.Pending, existing.Attempts, existing.LastError);
        }

        var attempts = (existing?.Attempts ?? 0) + 1;
        _logger.LogTrace($"Processing a message with ID: '{messageId}' ('{module}'), attempt {attempts}...");
        try
        {
            await ProcessAsync(existing, messageId, name, attempts, handler);
            _logger.LogTrace($"Processed a message with ID: '{messageId}' ('{module}').");
            return new InboxResult(InboxStatus.Processed, attempts, existing?.LastError);
        }
        catch (Exception exception)
        {
            return await RecordFailureAsync(existing, messageId, name, attempts, exception, module);
        }
    }

    /// <summary>The handler's effect and the "processed" mark commit in one transaction.</summary>
    private async Task ProcessAsync(InboxMessage? existing, Guid messageId, string name, int attempts, Func<Task> handler)
    {
        var transaction = _transactionsEnabled ? await _dbContext.Database.BeginTransactionAsync() : null;
        try
        {
            await handler();

            var inboxMessage = NextState(existing, messageId, name);
            inboxMessage.Attempts = attempts;
            inboxMessage.NextAttemptAt = null;
            inboxMessage.ProcessedAt = _clock.CurrentDate();
            Track(inboxMessage, existing is null);
            await _dbContext.SaveChangesAsync();

            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// The failed attempt was rolled back; its count, reason and next attempt time (or the parked time
    /// after the last attempt) are saved on their own.
    /// </summary>
    private async Task<InboxResult> RecordFailureAsync(InboxMessage? existing, Guid messageId, string name, int attempts,
        Exception exception, string module)
    {
        _dbContext.ChangeTracker.Clear();

        var now = _clock.CurrentDate();
        var lastError = Describe(exception);
        var parked = _retryPolicy.ShouldPark(attempts);
        var inboxMessage = NextState(existing, messageId, name);
        inboxMessage.Attempts = attempts;
        inboxMessage.LastError = lastError;
        inboxMessage.NextAttemptAt = parked ? null : now.Add(_retryPolicy.DelayAfter(attempts));
        inboxMessage.FailedAt = parked ? now : null;
        Track(inboxMessage, existing is null);
        await _dbContext.SaveChangesAsync();

        if (!parked)
        {
            _logger.LogWarning(exception,
                "Processing a message with ID: '{MessageId}' ({Name}) failed in module '{Module}' on attempt {Attempts} of {MaxAttempts}; next attempt at {NextAttemptAt}.",
                messageId, name, module, attempts, _retryPolicy.MaxAttempts, inboxMessage.NextAttemptAt);
        }

        return new InboxResult(parked ? InboxStatus.Parked : InboxStatus.Pending, attempts, lastError, parked);
    }

    public async Task<IReadOnlyCollection<Guid>> FindParkedAsync(IReadOnlyCollection<Guid> messageIds)
    {
        if (messageIds.Count == 0)
        {
            return Array.Empty<Guid>();
        }

        return await _set.AsNoTracking()
            .Where(x => messageIds.Contains(x.Id) && x.FailedAt != null)
            .Select(x => x.Id)
            .ToListAsync();
    }

    public async Task CleanupAsync(DateTime? to = null)
    {
        var module = _dbContext.GetModuleName();
        if (!Enabled)
        {
            _logger.LogWarning($"Outbox is disabled ('{module}'), incoming messages won't be cleaned up.");
            return;
        }

        // Only processed messages are cleaned up; parked ones are kept (story 017, ASM-17).
        var dateTo = to ?? _clock.CurrentDate();
        var sentMessages = await _set.Where(x => x.ProcessedAt != null && x.ReceivedAt <= dateTo).ToListAsync();
        if (!sentMessages.Any())
        {
            _logger.LogTrace($"No processed messages found in inbox ('{module}') till: {dateTo}.");
            return;
        }

        _logger.LogInformation($"Found {sentMessages.Count} processed messages in inbox ('{module}') till: {dateTo}, cleaning up...");
        _set.RemoveRange(sentMessages);
        await _dbContext.SaveChangesAsync();
        _logger.LogInformation($"Removed {sentMessages.Count} processed messages from inbox ('{module}') till: {dateTo}.");
    }

    /// <summary>
    /// A fresh, untracked copy of the stored row (or a new row on the first attempt), so a rolled-back
    /// attempt never leaks its changes into the failure record.
    /// </summary>
    private InboxMessage NextState(InboxMessage? existing, Guid messageId, string name)
        => existing is null
            ? new InboxMessage { Id = messageId, Name = name, ReceivedAt = _clock.CurrentDate() }
            : new InboxMessage
            {
                Id = existing.Id,
                Name = existing.Name,
                ReceivedAt = existing.ReceivedAt,
                ProcessedAt = existing.ProcessedAt,
                Attempts = existing.Attempts,
                LastError = existing.LastError,
                NextAttemptAt = existing.NextAttemptAt,
                FailedAt = existing.FailedAt
            };

    private void Track(InboxMessage inboxMessage, bool isNew)
    {
        if (isNew)
        {
            _set.Add(inboxMessage);
            return;
        }

        _set.Update(inboxMessage);
    }

    /// <summary>Messages of the exception and its inner exceptions, outermost first.</summary>
    private static string Describe(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        return string.Join(" ---> ", messages);
    }
}
