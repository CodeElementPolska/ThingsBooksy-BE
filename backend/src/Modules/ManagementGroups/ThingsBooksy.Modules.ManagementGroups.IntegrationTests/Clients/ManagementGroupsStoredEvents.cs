using System;
using System.Threading.Tasks;
using Humanizer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;
using ThingsBooksy.Shared.Infrastructure.Serialization;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Waiting;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;

/// <summary>
/// Seeds and reads stored events (outbox rows) of ManagementGroups through its own DbContext (story 017,
/// AC-17). Seeding a row lets a test give the background worker an event that cannot be read, or one whose
/// message id is known before it is delivered.
/// </summary>
public sealed class ManagementGroupsStoredEvents
{
    private readonly ThingsBooksyWebAppFactory _factory;

    public ManagementGroupsStoredEvents(ThingsBooksyWebAppFactory factory) => _factory = factory;

    /// <summary>A readable stored event, in the shape the application itself stores.</summary>
    public OutboxMessage Readable(IMessage message)
        => Row(
            message.GetType().Name.Underscore(),
            message.GetType().AssemblyQualifiedName!,
            _factory.Services.GetRequiredService<IJsonSerializer>().Serialize((object)message),
            DateTime.UtcNow);

    /// <summary>A stored event with exactly this content, readable or not.</summary>
    public static OutboxMessage Row(string name, string type, string data, DateTime createdAt)
        => new()
        {
            Id = Guid.CreateVersion7(),
            CorrelationId = Guid.CreateVersion7(),
            Name = name,
            Type = type,
            Data = data,
            TraceId = "test",
            CreatedAt = createdAt,
        };

    public async Task StoreAsync(OutboxMessage row)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        db.Set<OutboxMessage>().Add(row);
        await db.SaveChangesAsync();
    }

    public async Task<OutboxMessage?> GetFromDbAsync(Guid messageId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        return await db.Set<OutboxMessage>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == messageId);
    }

    /// <summary>Waits until the event is set aside; returns the last row seen (null when it does not exist).</summary>
    public async Task<OutboxMessage?> WaitUntilSetAsideAsync(Guid messageId, TimeSpan? timeout = null)
    {
        OutboxMessage? last = null;
        await Eventually.WaitUntilAsync(async () =>
        {
            last = await GetFromDbAsync(messageId);
            return last?.FailedAt is not null;
        }, timeout);
        return last;
    }

    /// <summary>Readable description of a row for assertion messages.</summary>
    public static string Describe(OutboxMessage? row)
        => row is null
            ? "no row"
            : $"{row.Name} {row.Id}: SentAt={row.SentAt:O}, Attempts={row.Attempts}, NextAttemptAt={row.NextAttemptAt:O}, " +
              $"FailedAt={row.FailedAt:O}, LastError={row.LastError}";
}
