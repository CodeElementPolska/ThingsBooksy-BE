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
    /// processed or parked it; until then it is offered again on the next run.
    /// </summary>
    public async Task PublishUnsentAsync()
    {
        var module = _dbContext.GetModuleName();
        if (!Enabled)
        {
            _logger.LogWarning($"Outbox is disabled ('{module}'), outgoing messages won't be sent.");
            return;
        }

        var unsentMessages = await _set.Where(x => x.SentAt == null).OrderBy(x => x.CreatedAt).ToListAsync();
        if (!unsentMessages.Any())
        {
            _logger.LogTrace($"No unsent messages found in outbox ('{module}').");
            return;
        }

        _logger.LogTrace($"Found {unsentMessages.Count} unsent messages in outbox ('{module}'), sending...");
        foreach (var outboxMessage in unsentMessages)
        {
            var type = Type.GetType(outboxMessage.Type);
            var message = type is null ? null : _jsonSerializer.Deserialize(outboxMessage.Data, type) as IMessage;
            if (message is null)
            {
                _logger.LogError($"Invalid message type in outbox ('{module}'): '{outboxMessage.Type}', name: '{outboxMessage.Name}', " +
                                 $"ID: '{outboxMessage.Id}' ('{module}').");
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
                _logger.LogError(exception, "There was an error when delivering a message from outbox ('{Module}'): {Name} [Message ID: {MessageId}].",
                    module, outboxMessage.Name, outboxMessage.Id);
                continue;
            }

            outboxMessage.SentAt = _clock.CurrentDate();
            await _dbContext.SaveChangesAsync();
            _logger.LogInformation("Completed a message from outbox ('{Module}'): {Name} [Message ID: {MessageId}, Correlation ID: {CorrelationId}].",
                module, outboxMessage.Name, outboxMessage.Id, outboxMessage.CorrelationId);
        }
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
