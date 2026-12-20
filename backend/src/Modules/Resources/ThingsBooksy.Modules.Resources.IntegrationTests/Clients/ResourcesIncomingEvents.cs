using System;
using System.Threading.Tasks;
using Humanizer;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;
using ThingsBooksy.Shared.Infrastructure.Serialization;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Clients;

/// <summary>
/// Stores a ManagementGroups event for delivery to Resources, in the shape the application itself stores
/// (story 017, AC-14, AC-16), through that module's own DbContext without importing its types. It lets a
/// test choose the version of the event the background worker delivers, and when.
/// </summary>
public sealed class ResourcesIncomingEvents
{
    private readonly ThingsBooksyWebAppFactory _factory;

    public ResourcesIncomingEvents(ThingsBooksyWebAppFactory factory) => _factory = factory;

    /// <summary>Stores <paramref name="message"/> in the ManagementGroups outbox; returns its message id.</summary>
    public async Task<Guid> StoreAsync(IMessage message)
    {
        var row = new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            CorrelationId = Guid.CreateVersion7(),
            Name = message.GetType().Name.Underscore(),
            Type = message.GetType().AssemblyQualifiedName!,
            Data = _factory.Services.GetRequiredService<IJsonSerializer>().Serialize((object)message),
            TraceId = "test",
            CreatedAt = DateTime.UtcNow,
        };
        await new ModuleDataAccess(_factory.Services).WithContextAsync(ModuleDataAccess.ManagementGroups, async db =>
        {
            db.Add(row);
            return await db.SaveChangesAsync();
        });
        return row.Id;
    }
}
