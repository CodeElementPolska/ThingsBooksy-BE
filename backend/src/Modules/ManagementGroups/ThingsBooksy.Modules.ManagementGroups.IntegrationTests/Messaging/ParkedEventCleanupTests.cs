using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Hosting;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-5 (ASM-17), receiving module ManagementGroups: the periodic inbox and outbox cleanup
/// removes a processed sign-up event and keeps an older, parked one.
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
    public async Task CleanUpEvents_WhenSignUpEventIsParked_KeepsItAndRemovesProcessedOne()
    {
        // Arrange — a host whose cleanup runs every second
        const string parkedEmail = "a5_cleanup_parked@test.com";
        const string processedEmail = "a5_cleanup_processed@test.com";
        await using var database = await IsolatedDatabase.CreateAsync(_factory);
        await using var host = database.CreateHost(FastCleanup);
        var users = new UsersTestClient(host);
        _ = host.CreateClient(); // starts the host, which creates the tables the fault needs
        var data = new ModuleDataAccess(host.Services);
        await using var fault = await DbWriteFault.FailWritesAsync(
            database.ConnectionString, "management_groups", new[] { parkedEmail });

        // Arrange — a sign-up event parked in ManagementGroups and completed in Users
        Assert.True((await users.SignUpAsync(parkedEmail)).IsSuccessStatusCode, "Sign-up failed.");
        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", parkedEmail);
        var parked = await data.WaitForInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id,
            e => e.FailedAt is not null, Eventually.ParkingTimeout);
        Assert.True(parked is { FailedAt: not null, Attempts: 5 }, $"Precondition: the event was not parked. Inbox row: {parked}");
        Assert.True(await Eventually.WaitUntilAsync(async () =>
                (await data.GetOutboxAsync(ModuleDataAccess.Users)).Any(o => o.Id == stored.Id && o.SentAt is not null)),
            "Precondition: the stored event was not completed after parking.");

        // Act — a later event is processed, and the cleanup removes it from both tables
        Assert.True((await users.SignUpAsync(processedEmail)).IsSuccessStatusCode, "Sign-up failed.");
        var processed = await data.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", processedEmail);
        Assert.True(await Eventually.WaitUntilAsync(async () => (await data.GetUserCopiesByEmailAsync(processedEmail)).Count == 1),
            "Precondition: the later event was not processed.");
        Assert.True(await Eventually.WaitUntilAsync(async () =>
                await data.GetInboxEntryAsync(ModuleDataAccess.ManagementGroups, processed.Id) is null
                && (await data.GetOutboxAsync(ModuleDataAccess.Users)).All(o => o.Id != processed.Id)),
            "Precondition: the cleanup did not remove the processed event.");

        // Assert — the older, parked event is still there, unchanged
        Assert.Equal(parked, await data.GetInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id));
        Assert.Contains(await data.GetOutboxAsync(ModuleDataAccess.Users), o => o.Id == stored.Id);
    }
}
