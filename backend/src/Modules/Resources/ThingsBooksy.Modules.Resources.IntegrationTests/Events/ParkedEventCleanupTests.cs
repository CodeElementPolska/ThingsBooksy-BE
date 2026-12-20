using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Hosting;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-5 (ASM-17), receiving module Resources: the periodic inbox and outbox cleanup removes a
/// processed membership event and keeps an older, parked one.
/// </summary>
[Collection("IntegrationTestCollection")]
public class ParkedEventCleanupTests
{
    // Cleanup runs every second and removes everything older than one second; the retry waits are short,
    // the number of attempts stays 5 (T011(g)).
    private static readonly Dictionary<string, string?> FastCleanup = new()
    {
        ["outbox:startDelay"] = "00:00:01",
        ["outbox:inboxCleanupInterval"] = "00:00:01",
        ["outbox:outboxCleanupInterval"] = "00:00:01",
        ["outbox:backoff:0"] = "00:00:00.100",
        ["outbox:backoff:1"] = "00:00:00.100",
        ["outbox:backoff:2"] = "00:00:00.100",
        ["outbox:backoff:3"] = "00:00:00.100",
    };

    private readonly ThingsBooksyWebAppFactory _factory;

    public ParkedEventCleanupTests(ThingsBooksyWebAppFactory factory) => _factory = factory;

    [Fact]
    [Trait("AC", "AC-5")]
    public async Task CleanUpEvents_WhenMemberRemovedEventIsParked_KeepsItAndRemovesProcessedOne()
    {
        // Arrange — a host whose cleanup runs every second, with two groups known to both modules
        await using var database = await IsolatedDatabase.CreateAsync(_factory);
        await using var host = database.CreateHost(FastCleanup);
        var ownerId = Guid.CreateVersion7();
        var memberId = Guid.CreateVersion7();
        const string memberEmail = "a5_cleanup_member@test.com";
        var owner = TestTokens.SignedIn(host, ownerId, "a5_cleanup_owner@test.com");
        // Only the HTTP methods are used: they go through the owner's client of this host.
        var client = new ResourcesTestClient(_factory, owner);
        var data = new ModuleDataAccess(host.Services);
        await data.SeedUserCopyAsync(memberId, memberEmail);
        var parkedGroup = await data.SeedManagementGroupAsync(ownerId, "A5 Cleanup Parked", (memberId, memberEmail));
        await data.SeedGroupCopyAsync(parkedGroup.GroupId, parkedGroup.Version, parkedGroup.State);
        var processedGroup = await data.SeedManagementGroupAsync(ownerId, "A5 Cleanup Processed");
        await data.SeedGroupCopyAsync(processedGroup.GroupId, processedGroup.Version, processedGroup.State);
        await using var fault = await DbWriteFault.FailWritesAsync(
            database.ConnectionString, "resources", new[] { parkedGroup.GroupId.ToString() });

        // Arrange — a removal parked in Resources and completed in ManagementGroups
        Assert.Equal(HttpStatusCode.NoContent, (await client.RemoveMemberAsync(parkedGroup.GroupId, memberId)).StatusCode);
        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberRemoved",
            parkedGroup.GroupId.ToString());
        var parked = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, stored.Id,
            e => e.FailedAt is not null, Eventually.ParkingTimeout);
        Assert.True(parked is { FailedAt: not null, Attempts: 5 }, $"Precondition: the event was not parked. Inbox row: {parked}");
        Assert.True(await Eventually.WaitUntilAsync(async () =>
                (await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups)).Any(o => o.Id == stored.Id && o.SentAt is not null)),
            "Precondition: the stored event was not completed after parking.");

        // Act — a later event is processed, and the cleanup removes it from both tables
        Assert.Equal(HttpStatusCode.Created, (await client.AddMemberAsync(processedGroup.GroupId, memberEmail)).StatusCode);
        var processed = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            processedGroup.GroupId.ToString());
        Assert.True(await Eventually.WaitUntilAsync(async () =>
                (await data.GetGroupCopyAsync(processedGroup.GroupId))!.Data.MemberIds.Contains(memberId)),
            "Precondition: the later event was not processed.");
        Assert.True(await Eventually.WaitUntilAsync(async () =>
                await data.GetInboxEntryAsync(ModuleDataAccess.Resources, processed.Id) is null
                && (await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups)).All(o => o.Id != processed.Id)),
            "Precondition: the cleanup did not remove the processed event.");

        // Assert — the older, parked event is still there, unchanged
        Assert.Equal(parked, await data.GetInboxEntryAsync(ModuleDataAccess.Resources, stored.Id));
        Assert.Contains(await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups), o => o.Id == stored.Id);
    }
}
