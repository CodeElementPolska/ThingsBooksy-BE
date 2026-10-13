using System;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests;

/// <summary>
/// Verifies that each ManagementGroups command handler publishes the expected integration event
/// (T005–T008). Assertions inspect the Resources module's group copy — the concrete side-effect
/// that proves the event was published and handled end-to-end by the Resources module.
///
/// Story 017 (ASM-19): the copy is now one ReadModel&lt;GroupState&gt; per group (Id, Version,
/// Data { OwnerId, MemberIds, Deleted }); a deleted group keeps its copy marked Deleted (AC-14) instead
/// of losing it. Events are delivered in the background, so each assertion polls with the shared
/// <see cref="Eventually"/> helper.
/// </summary>
public class EventPublishingTests : IntegrationTestBase
{
    private readonly ManagementGroupsUserFactory _users;

    public EventPublishingTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
    }

    // -----------------------------------------------------------------------------------------
    // T005 — CreateManagementGroupHandler publishes GroupCreated
    // -----------------------------------------------------------------------------------------

    [Fact]
    public async Task CreateGroup_WithValidData_PublishesGroupCreatedEvent()
    {
        var owner = await _users.CreateUserAsync("eventpub_create_owner@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);

        var response = await client.CreateGroupAsync("EventPub Create Group");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CreateGroupResponse>();
        Assert.NotNull(result);
        var groupId = result.Id;

        // GroupCreated creates the Resources group copy of the group.
        var populated = await Eventually.WaitUntilAsync(() => client.ResourcesGroupCopyExistsAsync(groupId));

        Assert.True(populated, "The Resources group copy was not created after CreateManagementGroup — GroupCreated event was not published or handled.");
        var copy = await client.GetResourcesGroupCopyAsync(groupId);
        Assert.NotNull(copy);
        Assert.Equal(owner.UserId, copy.Data.OwnerId);
        Assert.False(copy.Data.Deleted);
    }

    // -----------------------------------------------------------------------------------------
    // T006 — DeleteManagementGroupHandler publishes GroupDeleted
    // -----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task DeleteGroup_AsOwner_PublishesGroupDeletedEvent()
    {
        var owner = await _users.CreateUserAsync("eventpub_delete_owner@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("EventPub Delete Group");

        // Pre-condition: GroupCreated must have created the copy before we test deletion.
        var rowCreated = await Eventually.WaitUntilAsync(() => client.ResourcesGroupCopyExistsAsync(groupId));
        Assert.True(rowCreated, "Pre-condition failed: the Resources group copy was not created after CreateManagementGroup. Cannot test GroupDeleted event propagation.");

        var deleteResponse = await client.DeleteGroupAsync(groupId);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // GroupDeleted marks the copy deleted; it is kept so a late event cannot revive the group (AC-14).
        var deleted = await Eventually.WaitUntilAsync(() => client.ResourcesGroupCopyDeletedAsync(groupId));

        Assert.True(deleted, "The Resources group copy was not marked deleted after DeleteManagementGroup — GroupDeleted event was not published or handled.");
    }

    // -----------------------------------------------------------------------------------------
    // T007 — AddGroupMemberHandler publishes GroupMemberAdded
    // -----------------------------------------------------------------------------------------

    [Fact]
    public async Task AddMember_WithValidEmail_PublishesGroupMemberAddedEvent()
    {
        var owner = await _users.CreateUserAsync("eventpub_addmember_owner@test.com");
        var member = await _users.CreateUserAsync("eventpub_addmember_member@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("EventPub AddMember Group");

        var addResponse = await client.AddMemberAsync(groupId, member.Email);
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);

        // GroupMemberAdded puts the member into the Resources group copy.
        var populated = await Eventually.WaitUntilAsync(
            () => client.ResourcesGroupCopyHasMemberAsync(groupId, member.UserId));

        Assert.True(populated, "The member is not in the Resources group copy after AddGroupMember — GroupMemberAdded event was not published or handled.");
    }

    // -----------------------------------------------------------------------------------------
    // T008 — RemoveGroupMemberHandler publishes GroupMemberRemoved
    // -----------------------------------------------------------------------------------------

    [Fact]
    public async Task RemoveMember_AsOwner_PublishesGroupMemberRemovedEvent()
    {
        var owner = await _users.CreateUserAsync("eventpub_removemember_owner@test.com");
        var member = await _users.CreateUserAsync("eventpub_removemember_member@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("EventPub RemoveMember Group");
        await client.AddMemberAsync(groupId, member.Email);

        // Pre-condition: GroupMemberAdded must have reached the copy before we test removal.
        var rowCreated = await Eventually.WaitUntilAsync(() => client.ResourcesGroupCopyHasMemberAsync(groupId, member.UserId));
        Assert.True(rowCreated, "Pre-condition failed: the member did not reach the Resources group copy after AddGroupMember. Cannot test GroupMemberRemoved event propagation.");

        var removeResponse = await client.RemoveMemberAsync(groupId, member.UserId);
        Assert.Equal(HttpStatusCode.NoContent, removeResponse.StatusCode);

        // GroupMemberRemoved takes the member out of the Resources group copy.
        var removed = await Eventually.WaitUntilAsync(
            () => client.ResourcesGroupCopyLacksMemberAsync(groupId, member.UserId));

        Assert.True(removed, "The member is still in the Resources group copy after RemoveGroupMember — GroupMemberRemoved event was not published or handled.");
    }
}
