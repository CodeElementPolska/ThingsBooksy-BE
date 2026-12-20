using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;
using ThingsBooksy.Shared.Tests.Unit.Messaging;

// Module-shaped namespaces (ThingsBooksy.Modules.{Module}.…), so the receiving modules resolve to "broken"
// and "healthy" exactly as they do for real modules.
namespace ThingsBooksy.Shared.Tests.Unit.Messaging
{
    internal sealed record SharedEvent : IEvent;
}

namespace ThingsBooksy.Modules.Broken.Core
{
    internal sealed class BrokenReceiver : IEventHandler<SharedEvent>
    {
        public Task HandleAsync(SharedEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>An inbox that cannot record anything.</summary>
    internal sealed class BrokenInbox : IInbox
    {
        public const string Failure = "The inbox is not available.";

        public bool Enabled => true;

        public Task<InboxResult> HandleAsync(Guid messageId, string name, Func<Task> handler)
            => throw new InvalidOperationException(Failure);

        public Task<IReadOnlyCollection<Guid>> FindParkedAsync(IReadOnlyCollection<Guid> messageIds)
            => Task.FromResult<IReadOnlyCollection<Guid>>([]);

        public Task CleanupAsync(DateTime? to = null) => Task.CompletedTask;
    }
}

namespace ThingsBooksy.Modules.Healthy.Core
{
    internal sealed class HealthyReceiver : IEventHandler<SharedEvent>
    {
        public Task HandleAsync(SharedEvent @event, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    internal sealed class HealthyInbox : IInbox
    {
        public List<Guid> Offered { get; } = [];

        public bool Enabled => true;

        public Task<InboxResult> HandleAsync(Guid messageId, string name, Func<Task> handler)
        {
            Offered.Add(messageId);
            return Task.FromResult(new InboxResult(InboxStatus.Processed, 1));
        }

        public Task<IReadOnlyCollection<Guid>> FindParkedAsync(IReadOnlyCollection<Guid> messageIds)
            => Task.FromResult<IReadOnlyCollection<Guid>>([]);

        public Task CleanupAsync(DateTime? to = null) => Task.CompletedTask;
    }
}
