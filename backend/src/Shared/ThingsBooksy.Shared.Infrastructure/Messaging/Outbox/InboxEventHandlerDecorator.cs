using System.Threading;
using System.Threading.Tasks;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Infrastructure.Postgres;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>
/// Innermost event handler decorator (story 017, research.md R2). While the inbox delivers a stored event
/// to one receiving module (<see cref="UnitOfWorkScope.Module"/> set by <see cref="InboxDelivery"/>),
/// only that module's handlers run, inside that module's inbox transaction. Outside an inbox delivery
/// every handler runs as before.
/// </summary>
[Decorator]
public class InboxEventHandlerDecorator<T> : IEventHandler<T> where T : class, IEvent
{
    private readonly IEventHandler<T> _handler;
    private readonly UnitOfWorkScope _unitOfWorkScope;

    public InboxEventHandlerDecorator(IEventHandler<T> handler, UnitOfWorkScope unitOfWorkScope)
    {
        _handler = handler;
        _unitOfWorkScope = unitOfWorkScope;
    }

    public Task HandleAsync(T @event, CancellationToken cancellationToken = default)
    {
        var receivingModule = _unitOfWorkScope.Module;
        if (!string.IsNullOrWhiteSpace(receivingModule) && _handler.GetType().GetModuleName() != receivingModule)
        {
            return Task.CompletedTask;
        }

        return _handler.HandleAsync(@event, cancellationToken);
    }
}
