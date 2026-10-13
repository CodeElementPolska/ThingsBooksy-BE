using System;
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
/// Story 017, AC-14 and AC-15: membership and group events that reach Resources late or in reverse order
/// never leave Resources with access that ManagementGroups no longer grants, and a person removed and
/// added again gets access back whatever the order of arrival.
///
/// The reverse order is produced with <see cref="DbWriteFault"/>: the Resources write of the earlier
/// event fails on its first two attempts (times = 2), so with the 1 s and 2 s back-off it is processed
/// after the later event. Each test asserts that the arrival order was indeed reversed (inbox
/// ProcessedAt of the two events), then the access in Resources (HTTP) and the copy (EF) against the
/// latest state in ManagementGroups.
/// </summary>
[Collection("IntegrationTestCollection")]
public class MembershipOrderingTests : IntegrationTestBase
{
    private const string GroupForbidden = "Access to this group is forbidden.";

    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;

    public MembershipOrderingTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
    }

    // AC-14 (a) — added, then removed; the "added" event arrives after the removal ----------------------

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task RemoveMember_WhenAddedEventArrivesAfterRemovedEvent_PersonStaysWithoutAccess()
    {
        // Arrange — a group in ManagementGroups and its Resources copy at the same version
        var owner = await _users.CreateUserAsync("a14_late_added_owner@test.com");
        var control = await _users.CreateUserAsync("a14_late_added_control@test.com");
        var person = await _users.CreateUserAsync("a14_late_added_person@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A14 Late Added Group");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var controlClient = new ResourcesTestClient(Factory, control);
        var personClient = new ResourcesTestClient(Factory, person);
        var data = new ModuleDataAccess(Factory.Services);

        // Positive control: an "added" delivered alone gives member access (the copy is what access reads)
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.AddMemberAsync(group.GroupId, control.Email)).StatusCode);
        Assert.True(await Eventually.WaitUntilAsync(() => controlClient.CanReadGroupAsync(group.GroupId)),
            "Positive control: a member whose GroupMemberAdded was delivered cannot read the group's resources.");

        // The first two Resources writes that carry the person's id fail: the "added" copy write
        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources", new[] { person.UserId.ToString() }, times: 2);

        // Act — added, then removed
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.AddMemberAsync(group.GroupId, person.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.RemoveMemberAsync(group.GroupId, person.UserId)).StatusCode);

        // Assert — both delivered, the "added" one after the removal
        var added = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            group.GroupId.ToString(), person.UserId.ToString());
        var removed = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberRemoved",
            group.GroupId.ToString(), person.UserId.ToString());
        await AssertArrivedInReverseOrderAsync(data, earlier: added.Id, later: removed.Id);

        // Assert — access matches ManagementGroups' latest state: the person is not a member
        Assert.DoesNotContain(person.UserId, await data.GetManagementGroupMemberIdsAsync(group.GroupId));
        await ErrorResponse.AssertAsync(await personClient.GetResourceSchemasAsync(group.GroupId),
            HttpStatusCode.Forbidden, "resources_forbidden", GroupForbidden);
        await AssertCopyMatchesManagementGroupsAsync(ownerClient, data, group.GroupId, owner.UserId);
        Assert.True(await controlClient.CanReadGroupAsync(group.GroupId), "The other member lost access.");
    }

    // AC-15 — removed, then added again, in both orders of arrival ------------------------------------

    [Fact]
    [Trait("AC", "AC-15")]
    public async Task AddMember_AfterRemovalDeliveredInOrder_PersonCanUseGroupResourcesAgain()
    {
        // Arrange — the person is a member and can read the group (positive control)
        var owner = await _users.CreateUserAsync("a15_inorder_owner@test.com");
        var person = await _users.CreateUserAsync("a15_inorder_person@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A15 In Order Group", person);
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var personClient = new ResourcesTestClient(Factory, person);
        var data = new ModuleDataAccess(Factory.Services);
        Assert.True(await personClient.CanReadGroupAsync(group.GroupId), "Positive control: the member cannot read the group's resources.");

        // Act — removed, then added again
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.RemoveMemberAsync(group.GroupId, person.UserId)).StatusCode);
        Assert.True(await Eventually.WaitUntilAsync(() => personClient.IsRefusedReadingGroupAsync(group.GroupId)),
            "The removal was never delivered to Resources.");
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.AddMemberAsync(group.GroupId, person.Email)).StatusCode);

        // Assert — the person can use the group's resources like any other member
        Assert.True(await Eventually.WaitUntilAsync(() => personClient.CanReadGroupAsync(group.GroupId)),
            "After being added again the person cannot read the group's resources.");
        Assert.Contains(person.UserId, await data.GetManagementGroupMemberIdsAsync(group.GroupId));
        await AssertCopyMatchesManagementGroupsAsync(ownerClient, data, group.GroupId, owner.UserId);
    }

    [Fact]
    [Trait("AC", "AC-15")]
    [Trait("AC", "AC-14")]
    public async Task AddMember_WhenRemovedEventArrivesAfterReAddedEvent_PersonCanUseGroupResources()
    {
        // Arrange — the person is a member and can read the group (positive control)
        var owner = await _users.CreateUserAsync("a15_reversed_owner@test.com");
        var person = await _users.CreateUserAsync("a15_reversed_person@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A15 Reversed Group", person);
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var personClient = new ResourcesTestClient(Factory, person);
        var data = new ModuleDataAccess(Factory.Services);
        Assert.True(await personClient.CanReadGroupAsync(group.GroupId), "Positive control: the member cannot read the group's resources.");

        // The first two Resources writes of this group that do NOT carry the person's id fail: the
        // copy write of the removal (its state no longer lists the person); the re-add is not affected
        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources",
            whenRowContainsAll: new[] { group.GroupId.ToString() },
            unlessRowContainsAny: new[] { person.UserId.ToString() },
            times: 2);

        // Act — removed, then added again
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.RemoveMemberAsync(group.GroupId, person.UserId)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await ownerClient.AddMemberAsync(group.GroupId, person.Email)).StatusCode);

        // Assert — both delivered, the removal after the re-add
        var removed = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberRemoved",
            group.GroupId.ToString(), person.UserId.ToString());
        var reAdded = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            group.GroupId.ToString(), person.UserId.ToString());
        await AssertArrivedInReverseOrderAsync(data, earlier: removed.Id, later: reAdded.Id);

        // Assert — the person can use the group's resources like any other member
        Assert.Contains(person.UserId, await data.GetManagementGroupMemberIdsAsync(group.GroupId));
        var read = await personClient.GetResourceSchemasAsync(group.GroupId);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        await AssertCopyMatchesManagementGroupsAsync(ownerClient, data, group.GroupId, owner.UserId);
    }

    // AC-14 (c) — a deleted group is never made usable again by a late "group created" ---------------

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task DeleteGroup_WhenGroupCreatedEventArrivesAfterGroupDeletedEvent_GroupStaysDeletedInResources()
    {
        // Arrange — the owner is known; every first two Resources writes for the owner's group that are
        // not the deleted state fail: the copy write of "group created"
        var owner = await _users.CreateUserAsync("a14_late_created_owner@test.com");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);

        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources",
            whenRowContainsAll: new[] { owner.UserId.ToString() },
            unlessRowContainsAny: new[] { "\"deleted\": true", "\"deleted\":true" },
            times: 2);

        // Act — the group is created, then deleted
        var groupId = await ownerClient.CreateGroupAndGetIdAsync("A14 Late Created Group");
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteGroupAsync(groupId)).StatusCode);

        // Assert — both delivered, "group created" after "group deleted"
        var created = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupCreated", groupId.ToString());
        var deleted = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupDeleted", groupId.ToString());
        await AssertArrivedInReverseOrderAsync(data, earlier: created.Id, later: deleted.Id);

        // Assert — the copy stays deleted at ManagementGroups' latest version
        var copy = await ownerClient.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.True(copy.Data.Deleted, "A late GroupCreated made the deleted group usable again in Resources.");
        Assert.Equal(await data.GetManagementGroupVersionAsync(groupId), copy.Version);

        // Assert — Resources answers as for a group it does not know (F-11)
        await ErrorResponse.AssertAsync(await ownerClient.CreateResourceSchemaAsync(groupId, "A14 Late Schema"),
            HttpStatusCode.BadRequest, "resources_domain", "Group not found.");
        await ErrorResponse.AssertAsync(await ownerClient.GetResourceSchemasAsync(groupId),
            HttpStatusCode.Forbidden, "resources_forbidden", GroupForbidden);
        Assert.Empty(await ownerClient.GetResourceSchemasByGroupFromDbAsync(groupId));
    }

    // helpers ------------------------------------------------------------------------------------------

    /// <summary>
    /// Waits until Resources has processed both events and asserts the event of the earlier change was
    /// processed after the event of the later one (the arrival order was reversed).
    /// </summary>
    private static async Task AssertArrivedInReverseOrderAsync(ModuleDataAccess data, Guid earlier, Guid later)
    {
        var laterRow = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, later,
            e => e.ProcessedAt is not null, Eventually.ParkingTimeout);
        var earlierRow = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, earlier,
            e => e.ProcessedAt is not null, Eventually.ParkingTimeout);

        Assert.True(laterRow is { ProcessedAt: not null, FailedAt: null },
            $"Resources did not process the event of the later change. Inbox row: {laterRow}");
        Assert.True(earlierRow is { ProcessedAt: not null, FailedAt: null },
            $"Resources did not process the event of the earlier change. Inbox row: {earlierRow}");
        Assert.True(earlierRow!.Attempts > 1, $"The event of the earlier change was not delayed by failed attempts. Inbox row: {earlierRow}");
        Assert.True(earlierRow.ProcessedAt > laterRow!.ProcessedAt,
            $"Precondition: the event of the earlier change must arrive after the later one (earlier {earlierRow.ProcessedAt:O}, later {laterRow.ProcessedAt:O}).");
    }

    /// <summary>The Resources copy carries ManagementGroups' latest version, owner and member list.</summary>
    private static async Task AssertCopyMatchesManagementGroupsAsync(
        ResourcesTestClient client, ModuleDataAccess data, Guid groupId, Guid ownerId)
    {
        var copy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.Equal(await data.GetManagementGroupVersionAsync(groupId), copy.Version);
        Assert.Equal(ownerId, copy.Data.OwnerId);
        Assert.False(copy.Data.Deleted);
        Assert.Equal(
            (await data.GetManagementGroupMemberIdsAsync(groupId)).OrderBy(x => x),
            copy.Data.MemberIds.OrderBy(x => x));
    }
}
