using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Humanizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Abstractions.Time;
using ThingsBooksy.Shared.Infrastructure.Serialization;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

public sealed class EfOutbox<T> : IOutbox where T : DbContext
{
    private readonly T _dbContext;
    private readonly DbSet<OutboxMessage> _set;
    private readonly IMessageContextProvider _messageContextProvider;
    private readonly IClock _clock;
    private readonly InboxDelivery _inboxDelivery;
    private readonly IJsonSerializer _jsonSerializer;
    private readonly ILogger<EfOutbox<T>> _logger;
    private readonly InboxRetryPolicy _retryPolicy;

    public bool Enabled { get; }

    public EfOutbox(T dbContext, IMessageContextProvider messageContextProvider, IClock clock, InboxDelivery inboxDelivery,
        IJsonSerializer jsonSerializer, IOptions<OutboxOptions> outboxOptions, ILogger<EfOutbox<T>> logger)
    {
        _dbContext = dbContext;
        _set = dbContext.Set<OutboxMessage>();
        _messageContextProvider = messageContextProvider;
        _clock = clock;
        _inboxDelivery = inboxDelivery;
        _jsonSerializer = jsonSerializer;
        _logger = logger;
        _retryPolicy = InboxRetryPolicy.From(outboxOptions.Value);
        Enabled = outboxOptions.Value.Enabled;
    }

    /// <summary>
    /// Adds the messages to this module's DbContext without saving (story 017, research.md R1): they are
    /// saved and committed by the unit of work of the command being handled, together with its change.
    /// </summary>
    public async Task SaveAsync(params IMessage[] messages)
    {
        var module = _dbContext.GetModuleName();
        if (!Enabled)
        {
            _logger.LogWarning($"Outbox is disabled ('{module}'), outgoing messages won't be saved.");
            return;
        }

        if (messages is null || !messages.Any())
        {
            _logger.LogWarning($"No messages have been provided to be saved to the outbox ('{module}').");
            return;
        }

        var outboxMessages = messages.Where(x => x is not null)
            .Select(x =>
            {
                var context = _messageContextProvider.Get(x);
                return new OutboxMessage
                {
                    Id = context.MessageId,
                    CorrelationId = context.Context.CorrelationId,
                    Name = x.GetType().Name.Underscore(),
                    Data = _jsonSerializer.Serialize((object)x),
                    Type = x.GetType().AssemblyQualifiedName,
                    CreatedAt = _clock.CurrentDate(),
                    TraceId = context.Context.TraceId,
                    UserId = context.Context.Identity.Id
                };
            }).ToArray();

        if (!outboxMessages.Any())
        {
            _logger.LogWarning($"No messages have been provided to be saved to the outbox ('{module}').");
            return;
        }

        await _set.AddRangeAsync(outboxMessages);
        _logger.LogInformation($"Added {outboxMessages.Length} messages to the outbox ('{module}'), saved with the unit of work.");
    }

    /// <summary>
    /// Delivers every uncompleted stored message, oldest first, to its receiving modules (story 017,
    /// research.md R2). A message is completed (<see cref="OutboxMessage.SentAt"/>) once every receiver has
    /// processed or parked it; until then it is offered again on the next run. A message that cannot be read,
    /// or cannot be delivered for a reason outside a receiver's handler, is set aside
    /// (<see cref="OutboxMessage.FailedAt"/>, FR-015) and never offered again.
    /// </summary>
    public async Task PublishUnsentAsync()
    {
        var module = _dbContext.GetModuleName();
        if (!Enabled)
        {
            _logger.LogWarning($"Outbox is disabled ('{module}'), outgoing messages won't be sent.");
            return;
        }

        var now = _clock.CurrentDate();
        var unsentMessages = await _set
            .Where(x => x.SentAt == null && x.FailedAt == null && (x.NextAttemptAt == null || x.NextAttemptAt <= now))
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();
        if (!unsentMessages.Any())
        {
            _logger.LogTrace($"No unsent messages found in outbox ('{module}').");
            return;
        }

        _logger.LogTrace($"Found {unsentMessages.Count} unsent messages in outbox ('{module}'), sending...");
        foreach (var outboxMessage in unsentMessages)
        {
            IMessage message;
            try
            {
                message = Read(outboxMessage);
            }
            catch (Exception exception)
            {
                // Set aside at once: a retry cannot make the stored event readable.
                await SetAsideAsync(outboxMessage, exception, module, "unreadable event");
                continue;
            }

            try
            {
                if (!await _inboxDelivery.DeliverAsync(outboxMessage, message))
                {
                    continue;
                }
            }
            catch (Exception exception)
            {
                await RecordFailedDeliveryAsync(outboxMessage, message, exception, module);
                continue;
            }

            outboxMessage.SentAt = _clock.CurrentDate();
            outboxMessage.NextAttemptAt = null;
            await _dbContext.SaveChangesAsync();
            _logger.LogInformation("Completed a message from outbox ('{Module}'): {Name} [Message ID: {MessageId}, Correlation ID: {CorrelationId}].",
                module, outboxMessage.Name, outboxMessage.Id, outboxMessage.CorrelationId);
        }
    }

    /// <summary>The stored event; throws when its type is unknown or its payload is damaged.</summary>
    private IMessage Read(OutboxMessage outboxMessage)
    {
        var type = Type.GetType(outboxMessage.Type)
                   ?? throw new InvalidOperationException($"Unknown event type: '{outboxMessage.Type}'.");

        return _jsonSerializer.Deserialize(outboxMessage.Data, type) as IMessage
               ?? throw new InvalidOperationException($"The payload is not an event of type: '{outboxMessage.Type}'.");
    }

    /// <summary>
    /// A delivery that failed outside the receiver's handler has no record in the receiver's inbox, so it is
    /// counted here, with the same limits (FR-004): retried after the back-off, then set aside.
    /// </summary>
    private async Task RecordFailedDeliveryAsync(OutboxMessage outboxMessage, IMessage message, Exception exception, string module)
    {
        var attempts = outboxMessage.Attempts + 1;
        if (_retryPolicy.ShouldPark(attempts))
        {
            await SetAsideAsync(outboxMessage, exception, module, InboxDelivery.BusinessIdentifiers(message));
            return;
        }

        outboxMessage.Attempts = attempts;
        outboxMessage.LastError = FailureReason.Describe(exception);
        outboxMessage.NextAttemptAt = _clock.CurrentDate().Add(_retryPolicy.DelayAfter(attempts));
        await _dbContext.SaveChangesAsync();

        _logger.LogWarning(exception,
            "Delivering a message from outbox ('{Module}') failed on attempt {Attempts} of {MaxAttempts}: {Name} [Message ID: {MessageId}]; next attempt at {NextAttemptAt}.",
            module, attempts, _retryPolicy.MaxAttempts, outboxMessage.Name, outboxMessage.Id, outboxMessage.NextAttemptAt);
    }

    /// <summary>
    /// Marks the event as failed and writes its one Error entry (FR-015). <see cref="OutboxMessage.SentAt"/>
    /// stays empty, so the cleanup, which removes only completed messages, keeps it.
    /// </summary>
    private async Task SetAsideAsync(OutboxMessage outboxMessage, Exception exception, string module, string identifiers)
    {
        outboxMessage.Attempts++;
        outboxMessage.LastError = FailureReason.Describe(exception);
        outboxMessage.NextAttemptAt = null;
        outboxMessage.FailedAt = _clock.CurrentDate();
        await _dbContext.SaveChangesAsync();

        _logger.LogError(
            "Integration event {EventName} was set aside in the outbox of module {Module} after {Attempts} failed attempts and will not be retried [{Identifiers}, Message ID: {MessageId}]. Last error: {LastError}",
            outboxMessage.Name, module, outboxMessage.Attempts, identifiers, outboxMessage.Id, outboxMessage.LastError);
    }

    public async Task CleanupAsync(DateTime? to = null, Func<IReadOnlyCollection<Guid>, Task<IReadOnlyCollection<Guid>>>? findParked = null)
    {
        var module = _dbContext.GetModuleName();
        if (!Enabled)
        {
            _logger.LogWarning($"Outbox is disabled ('{module}'), outgoing messages won't be cleaned up.");
            return;
        }

        var dateTo = to ?? _clock.CurrentDate();
        var sentMessages = await _set.Where(x => x.SentAt != null && x.CreatedAt <= dateTo).ToListAsync();

        // A message parked by any receiver is kept (story 017, ASM-17).
        if (sentMessages.Any() && findParked is not null)
        {
            var parked = (await findParked(sentMessages.Select(x => x.Id).ToList())).ToHashSet();
            sentMessages = sentMessages.Where(x => !parked.Contains(x.Id)).ToList();
        }

        if (!sentMessages.Any())
        {
            _logger.LogTrace($"No sent messages found in outbox ('{module}') till: {dateTo}.");
            return;
        }

        _logger.LogTrace($"Found {sentMessages.Count} sent messages in outbox ('{module}') till: {dateTo}, cleaning up...");
        _set.RemoveRange(sentMessages);
        await _dbContext.SaveChangesAsync();
        _logger.LogTrace($"Removed {sentMessages.Count} sent messages from outbox ('{module}') till: {dateTo}.");
    }
}
