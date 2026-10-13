using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Hosting;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-1: a change whose integration event was saved but not yet processed by the receiving
/// module is processed after the application stops and starts again.
///
/// The test runs on its own database (<see cref="IsolatedDatabase"/>), because the shared fixture's host
/// delivers events from the shared database. The first host starts its delivery far in the future
/// (<c>outbox:startDelay</c>, research.md R6), so it stops before ManagementGroups processes the sign-up;
/// a second host on the same database plays the restarted application.
/// </summary>
[Collection("IntegrationTestCollection")]
public class DeliveryAfterRestartTests
{
    // The first host must not deliver anything before it is stopped.
    private static readonly Dictionary<string, string?> DeliveryNotStarted = new()
    {
        ["outbox:startDelay"] = "1.00:00:00",
    };

    // Time the first host is given to (wrongly) deliver the event before it is stopped: more than a
    // normal delivery takes (about 1-2 s, research.md R2).
    private static readonly TimeSpan BeforeStop = TimeSpan.FromSeconds(3);

    private readonly ThingsBooksyWebAppFactory _factory;

    public DeliveryAfterRestartTests(ThingsBooksyWebAppFactory factory) => _factory = factory;

    [Fact]
    [Trait("AC", "AC-1")]
    public async Task SignUpUser_WhenApplicationRestartsBeforeDelivery_UserCanBeAddedToGroupByEmailAfterRestart()
    {
        await using var database = await IsolatedDatabase.CreateAsync(_factory);
        const string email = "a1_restart_signup@test.com";

        // Arrange — first host: the sign-up is saved, delivery has not started
        var firstHost = database.CreateHost(DeliveryNotStarted);
        try
        {
            var signUp = await new UsersTestClient(firstHost).SignUpAsync(email);
            Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

            var firstData = new ModuleDataAccess(firstHost.Services);
            var stored = await firstData.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", email);
            Assert.Null(stored.SentAt);

            await Task.Delay(BeforeStop);
            Assert.Empty(await firstData.GetUserCopiesByEmailAsync(email));
            Assert.Null(await firstData.GetInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id));
        }
        finally
        {
            // Act (1) — the application stops after the change is saved and before ManagementGroups processed it
            await firstHost.DisposeAsync();
        }

        // Act (2) — the application is started again on the same database
        await using var secondHost = database.CreateHost();
        var data = new ModuleDataAccess(secondHost.Services);
        _ = secondHost.CreateClient(); // starts the host and its background delivery

        // Assert — ManagementGroups processes the event after the restart
        var copy = await Eventually.WaitForAsync(async () =>
            (await data.GetUserCopiesByEmailAsync(email)).SingleOrDefault());
        Assert.True(copy is not null, "After the restart ManagementGroups never received the sign-up of the user.");
        var userCopy = copy!;
        Assert.Equal(email, userCopy.Data.Email, ignoreCase: true);

        var outbox = await data.FindOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", email);
        Assert.NotNull(outbox);
        var inbox = await data.WaitForInboxEntryAsync(ModuleDataAccess.ManagementGroups, outbox.Id, e => e.ProcessedAt is not null);
        Assert.True(inbox is { ProcessedAt: not null, FailedAt: null },
            $"The sign-up event is not recorded as processed by ManagementGroups. Inbox row: {inbox}");

        // Assert — the change is visible: the owner of a group adds the new user by e-mail
        var ownerId = Guid.CreateVersion7();
        const string ownerEmail = "a1_restart_owner@test.com";
        await data.SeedUserCopyAsync(ownerId, ownerEmail);
        var group = await data.SeedManagementGroupAsync(ownerId, "A1 Restart Group");
        var owner = TestTokens.SignedIn(secondHost, ownerId, ownerEmail);
        // Only the HTTP methods are used: they go through the owner's client of the restarted host.
        var groups = new ManagementGroupsTestClient(_factory, owner);

        var add = await groups.AddMemberAsync(group.GroupId, email);

        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var memberIds = await data.GetManagementGroupMemberIdsAsync(group.GroupId);
        Assert.Equal(userCopy.Id, Assert.Single(memberIds));
    }
}
