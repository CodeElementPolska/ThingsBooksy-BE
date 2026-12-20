using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Humanizer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure.Contexts;
using ThingsBooksy.Shared.Infrastructure.Messaging.Contexts;
using ThingsBooksy.Shared.Infrastructure.Postgres;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>
/// Delivers one stored event to every receiving module through that module's inbox (story 017,
/// research.md R2): each receiver gets its own DI scope, so its handlers and its inbox share one
/// DbContext and one transaction. Retry and parking are per receiver; a receiver whose next attempt is
/// not due is skipped, never awaited.
/// </summary>
public sealed class InboxDelivery
{
    private static readonly MethodInfo DispatchMethod =
        typeof(InboxDelivery).GetMethod(nameof(DispatchAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, IMessage, Task>> Dispatchers = new();

    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly EventReceiverRegistry _receivers;
    private readonly InboxTypeRegistry _inboxes;
    private readonly IMessageContextRegistry _messageContextRegistry;
    private readonly ContextAccessor _contextAccessor;
    private readonly ILogger<InboxDelivery> _logger;

    public InboxDelivery(IServiceScopeFactory serviceScopeFactory, EventReceiverRegistry receivers, InboxTypeRegistry inboxes,
        IMessageContextRegistry messageContextRegistry, ContextAccessor contextAccessor, ILogger<InboxDelivery> logger)
    {
        _serviceScopeFactory = serviceScopeFactory;
        _receivers = receivers;
        _inboxes = inboxes;
        _messageContextRegistry = messageContextRegistry;
        _contextAccessor = contextAccessor;
        _logger = logger;
    }

    /// <summary>
    /// Delivers <paramref name="message"/> (stored as <paramref name="stored"/>) to every receiving module.
    /// Returns true when every receiver has processed or parked it, i.e. the stored event is complete;
    /// an event without receivers is complete at once.
    /// </summary>
    /// <exception cref="AggregateException">
    /// The event could not be delivered to at least one receiver for a reason outside its handler, so that
    /// receiver's inbox has no record of the failure. Every other receiver was still offered the event.
    /// </exception>
    public async Task<bool> DeliverAsync(OutboxMessage stored, IMessage message)
    {
        var completed = true;
        var failedModules = new List<string>();
        var failures = new List<Exception>();
        foreach (var module in _receivers.Resolve(message.GetType()))
        {
            try
            {
                var result = await DeliverAsync(module, stored, message);
                completed &= result.IsCompleted;
            }
            catch (Exception exception)
            {
                failedModules.Add(module);
                failures.Add(exception);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException($"The event could not be delivered to: {string.Join(", ", failedModules)}.", failures);
        }

        return completed;
    }

    private async Task<InboxResult> DeliverAsync(string module, OutboxMessage stored, IMessage message)
    {
        var inboxType = _inboxes.Resolve(module)
                        ?? throw new InvalidOperationException($"Inbox is not registered for module: '{module}'.");
        var name = message.GetType().Name.Underscore();
        var context = new Context(stored.CorrelationId, stored.TraceId, new IdentityContext(stored.UserId));
        _contextAccessor.Context = context;
        _messageContextRegistry.Set(message, new MessageContext(stored.Id, context));

        using var scope = _serviceScopeFactory.CreateScope();
        var serviceProvider = scope.ServiceProvider;
        serviceProvider.GetRequiredService<UnitOfWorkScope>().Module = module;
        var inbox = (IInbox)serviceProvider.GetRequiredService(inboxType);

        var result = await inbox.HandleAsync(stored.Id, name, () => GetDispatcher(message.GetType())(serviceProvider, message));
        if (result.ParkedNow)
        {
            LogParked(module, name, stored.Id, message, result);
        }

        return result;
    }

    /// <summary>
    /// The one Error entry of a parked event (story 017, AC-6): event type, receiving module, reason of
    /// the last failure and the event's business identifiers.
    /// </summary>
    private void LogParked(string module, string name, Guid messageId, IMessage message, InboxResult result)
        => _logger.LogError(
            "Integration event {EventName} was parked in receiving module {ReceivingModule} after {Attempts} failed attempts and will not be retried [{BusinessIdentifiers}, Message ID: {MessageId}]. Last error: {LastError}",
            name, module, result.Attempts, BusinessIdentifiers(message), messageId, result.LastError);

    /// <summary>The event's identifier properties (e.g. "GroupId: …, UserId: …").</summary>
    internal static string BusinessIdentifiers(IMessage message)
        => string.Join(", ", message.GetType()
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => (p.PropertyType == typeof(Guid) || p.PropertyType == typeof(Guid?))
                        && p.Name.EndsWith("Id", StringComparison.Ordinal))
            .Select(p => $"{p.Name}: {p.GetValue(message)}"));

    private static Func<IServiceProvider, IMessage, Task> GetDispatcher(Type messageType)
        => Dispatchers.GetOrAdd(messageType, type => typeof(IEvent).IsAssignableFrom(type) && type.IsClass
            ? DispatchMethod.MakeGenericMethod(type).CreateDelegate<Func<IServiceProvider, IMessage, Task>>()
            : (_, _) => Task.CompletedTask);

    /// <summary>Runs the event handlers of the scope one after another (they share the scope's DbContext).</summary>
    private static async Task DispatchAsync<T>(IServiceProvider serviceProvider, IMessage message) where T : class, IEvent
    {
        foreach (var handler in serviceProvider.GetServices<IEventHandler<T>>())
        {
            await handler.HandleAsync((T)message);
        }
    }
}
