using System;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure.Postgres;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>
/// Stores published messages in the outbox of the module whose unit of work runs in the current scope
/// (story 017, research.md R1): the module of the command being handled, not of the event type (events
/// live in Shared.Abstractions and have no module). The rows join that module's scoped DbContext and are
/// committed with the change.
/// </summary>
public class OutboxBroker : IOutboxBroker
{
    private readonly IServiceProvider _serviceProvider;
    private readonly OutboxTypeRegistry _registry;
    private readonly UnitOfWorkScope _unitOfWorkScope;

    public OutboxBroker(IServiceProvider serviceProvider, OutboxTypeRegistry registry, UnitOfWorkScope unitOfWorkScope,
        IOptions<OutboxOptions> options)
    {
        _serviceProvider = serviceProvider;
        _registry = registry;
        _unitOfWorkScope = unitOfWorkScope;
        Enabled = options.Value.Enabled;
    }

    public bool Enabled { get; }

    public async Task SendAsync(params IMessage[] messages)
    {
        var module = _unitOfWorkScope.Module;
        if (string.IsNullOrWhiteSpace(module))
        {
            throw new InvalidOperationException(
                $"Message '{messages[0].GetType().Name}' was published outside a module unit of work, so it cannot be stored for delivery.");
        }

        var outboxType = _registry.Resolve(module)
                         ?? throw new InvalidOperationException($"Outbox is not registered for module: '{module}'.");

        var outbox = (IOutbox)_serviceProvider.GetRequiredService(outboxType);
        await outbox.SaveAsync(messages);
    }
}
