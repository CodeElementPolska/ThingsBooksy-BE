using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-7: an event marked as failed in one receiving module (Resources) does not hold up
/// anything else — further events for that module (another group's membership change) and for another
/// module (a sign-up for ManagementGroups) are delivered and processed normally, within the delivery
/// window (10 s).
///
/// The failed event is a GroupMemberAdded of group A whose Resources write fails on every attempt
/// (<see cref="DbWriteFault"/>); the fault stays active while the further events are delivered.
/// </summary>
[Collection("IntegrationTestCollection")]
public class IsolationTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;

    public IsolationTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-7")]
    public async Task AddMember_WhileAnotherEventIsParkedInResources_IsProcessedNormallyAndSignUpReachesManagementGroups()
    {
        // Arrange — group A's membership event is parked in Resources
        var ownerA = await _users.CreateUserAsync("a7_isolation_owner_a@test.com");
        var memberA = await _users.CreateUserAsync("a7_isolation_member_a@test.com");
        var ownerB = await _users.CreateUserAsync("a7_isolation_owner_b@test.com");
        var memberB = await _users.CreateUserAsync("a7_isolation_member_b@test.com");
        var groupA = await _groups.CreateGroupWithCopyAsync(ownerA, "A7 Isolation Group A");
        var groupB = await _groups.CreateGroupWithCopyAsync(ownerB, "A7 Isolation Group B");
        var clientA = new ResourcesTestClient(Factory, ownerA);
        var clientB = new ResourcesTestClient(Factory, ownerB);
        var data = new ModuleDataAccess(Factory.Services);

        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources", new[] { memberA.UserId.ToString() });

        var addA = await clientA.AddMemberAsync(groupA.GroupId, memberA.Email);
        Assert.Equal(HttpStatusCode.Created, addA.StatusCode);
        var storedA = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            groupA.GroupId.ToString(), memberA.UserId.ToString());
        var parkedA = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, storedA.Id,
            e => e.FailedAt is not null, Eventually.ParkingTimeout);
        Assert.True(parkedA is { FailedAt: not null }, $"Precondition: group A's event was not marked as failed. Inbox row: {parkedA}");

        // Act — further events: one for the same module (Resources), one for another module (ManagementGroups)
        const string signUpEmail = "a7_isolation_signup@test.com";
        var clock = Stopwatch.StartNew();
        var addB = await clientB.AddMemberAsync(groupB.GroupId, memberB.Email);
        var signUp = await new UsersTestClient(Factory).SignUpAsync(signUpEmail);

        // Assert — both are delivered and processed within the delivery window
        Assert.Equal(HttpStatusCode.Created, addB.StatusCode);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

        // Resources: the inbox row is marked processed in the same transaction as the handler's effect
        // (data-model.md), so "processed, not failed" proves the handling succeeded.
        var processedB = await WaitUntilResourcesProcessedAsync(data, groupB.GroupId, memberB.UserId);
        var userCopyArrived = await Eventually.WaitUntilAsync(async () =>
            (await data.GetUserCopiesByEmailAsync(signUpEmail)).Count == 1);
        var elapsed = clock.Elapsed;

        Assert.True(processedB is { ProcessedAt: not null, FailedAt: null },
            $"Group B's membership event was not processed by Resources while group A's event was parked. Inbox row: {processedB}");
        Assert.True(userCopyArrived, "The sign-up was not processed by ManagementGroups while a Resources event was parked.");
        Assert.True(elapsed <= Eventually.DeliveryWindow,
            $"The further events took {elapsed.TotalSeconds:F1} s, more than the delivery window of {Eventually.DeliveryWindow.TotalSeconds} s.");
        Assert.Equal(1, processedB!.Attempts);

        var userCopy = Assert.Single(await data.GetUserCopiesByEmailAsync(signUpEmail));
        Assert.Equal(signUpEmail, userCopy.Data.Email, ignoreCase: true);

        // Group A's event stays failed
        var stillParked = await data.GetInboxEntryAsync(ModuleDataAccess.Resources, storedA.Id);
        Assert.NotNull(stillParked);
        Assert.Equal(parkedA!.FailedAt, stillParked.FailedAt);
        Assert.Null(stillParked.ProcessedAt);
    }

    /// <summary>
    /// Waits until Resources' inbox row of the GroupMemberAdded of <paramref name="groupId"/> /
    /// <paramref name="userId"/> is processed; returns the last row seen (null when none was stored or written).
    /// </summary>
    private static async Task<InboxEntry?> WaitUntilResourcesProcessedAsync(ModuleDataAccess data, Guid groupId, Guid userId)
    {
        InboxEntry? last = null;
        await Eventually.WaitUntilAsync(async () =>
        {
            var stored = await data.FindOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
                groupId.ToString(), userId.ToString());
            if (stored is null)
                return false;
            last = await data.GetInboxEntryAsync(ModuleDataAccess.Resources, stored.Id);
            return last is { ProcessedAt: not null };
        });
        return last;
    }

    [Fact]
    [Trait("AC", "AC-7")]
    public async Task AddMember_WhileAnotherEventIsRetryingInResources_IsProcessedWithinDeliveryWindow()
    {
        // Arrange — group A's membership event keeps failing in Resources (still being retried)
        var ownerA = await _users.CreateUserAsync("a7_retrying_owner_a@test.com");
        var memberA = await _users.CreateUserAsync("a7_retrying_member_a@test.com");
        var ownerB = await _users.CreateUserAsync("a7_retrying_owner_b@test.com");
        var memberB = await _users.CreateUserAsync("a7_retrying_member_b@test.com");
        var groupA = await _groups.CreateGroupWithCopyAsync(ownerA, "A7 Retrying Group A");
        var groupB = await _groups.CreateGroupWithCopyAsync(ownerB, "A7 Retrying Group B");
        var clientA = new ResourcesTestClient(Factory, ownerA);
        var clientB = new ResourcesTestClient(Factory, ownerB);
        var data = new ModuleDataAccess(Factory.Services);

        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources", new[] { memberA.UserId.ToString() });

        var addA = await clientA.AddMemberAsync(groupA.GroupId, memberA.Email);
        Assert.Equal(HttpStatusCode.Created, addA.StatusCode);
        var storedA = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            groupA.GroupId.ToString(), memberA.UserId.ToString());
        var failingA = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, storedA.Id, e => e.Attempts >= 1);
        Assert.True(failingA is { Attempts: >= 1, ProcessedAt: null }, $"Precondition: group A's event has not failed yet. Inbox row: {failingA}");

        // Act — another group's membership event for the same module
        var clock = Stopwatch.StartNew();
        var addB = await clientB.AddMemberAsync(groupB.GroupId, memberB.Email);
        Assert.Equal(HttpStatusCode.Created, addB.StatusCode);

        // Assert — processed within the delivery window while A is still failing
        var processedB = await WaitUntilResourcesProcessedAsync(data, groupB.GroupId, memberB.UserId);
        var elapsed = clock.Elapsed;
        Assert.True(processedB is { ProcessedAt: not null, FailedAt: null },
            $"Group B's membership event was not processed while group A's event was being retried. Inbox row: {processedB}");
        Assert.True(elapsed <= Eventually.DeliveryWindow,
            $"Group B's event took {elapsed.TotalSeconds:F1} s, more than the delivery window of {Eventually.DeliveryWindow.TotalSeconds} s.");

        var inboxA = await data.GetInboxEntryAsync(ModuleDataAccess.Resources, storedA.Id);
        Assert.NotNull(inboxA);
        Assert.Null(inboxA.ProcessedAt);
    }
}
