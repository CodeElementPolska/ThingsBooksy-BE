using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ThingsBooksy.Modules.Broken.Core;
using ThingsBooksy.Modules.Healthy.Core;
using ThingsBooksy.Shared.Infrastructure.Contexts;
using ThingsBooksy.Shared.Infrastructure.Messaging.Contexts;
using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;
using ThingsBooksy.Shared.Infrastructure.Postgres;

namespace ThingsBooksy.Shared.Tests.Unit.Messaging;

/// <summary>
/// Story 017, AC-17 / FR-005: a receiver that fails outside its handler is reported to the outbox, but the
/// other receivers of the same event are still offered it.
/// </summary>
public class InboxDeliveryTests
{
    [Fact]
    [Trait("AC", "AC-17")]
    public async Task DeliverAsync_OneReceiverFailsOutsideItsHandler_StillOffersEventToTheOthersAndThrows()
    {
        var services = new ServiceCollection();
        services.AddScoped<UnitOfWorkScope>();
        services.AddSingleton<BrokenInbox>();
        services.AddSingleton<HealthyInbox>();
        using var provider = services.BuildServiceProvider();

        var inboxes = new InboxTypeRegistry();
        inboxes.Register<BrokenInbox>();
        inboxes.Register<HealthyInbox>();
        var receivers = new EventReceiverRegistry([typeof(BrokenReceiver), typeof(HealthyReceiver)]);
        var delivery = new InboxDelivery(provider.GetRequiredService<IServiceScopeFactory>(), receivers, inboxes,
            new NoMessageContextRegistry(), new ContextAccessor(), NullLogger<InboxDelivery>.Instance);
        var stored = new OutboxMessage { Id = Guid.CreateVersion7(), TraceId = "test" };

        var exception = await Assert.ThrowsAsync<AggregateException>(() => delivery.DeliverAsync(stored, new SharedEvent()));

        // "broken" sorts before "healthy", so the failure comes first.
        Assert.Equal(["broken", "healthy"], receivers.Resolve(typeof(SharedEvent)));
        Assert.Equal(BrokenInbox.Failure, Assert.Single(exception.InnerExceptions).Message);
        Assert.Contains("broken", exception.Message);
        Assert.Equal([stored.Id], provider.GetRequiredService<HealthyInbox>().Offered);
    }

    private sealed class NoMessageContextRegistry : IMessageContextRegistry
    {
        public void Set(Abstractions.Messaging.IMessage message, Abstractions.Messaging.IMessageContext context) { }
    }
}
