using System;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Verifies that the four Resources event handlers keep the Resources group copy in step with
/// ManagementGroups integration events (T009–T029 foundation).
///
/// Story 017 (FR-007..FR-009, ASM-19): the copy is one ReadModel&lt;GroupState&gt; per group (Id,
/// Version, Data { OwnerId, MemberIds, Deleted }). Membership lives in MemberIds; a deleted group keeps
/// its copy marked Deleted (AC-14) instead of losing it.
///
/// Events flow through ManagementGroups HTTP endpoints → ManagementGroups command handlers →
/// background delivery → Resources event handlers → ResourcesDbContext, so assertions poll with
/// the shared <see cref="Eventually"/> helper.
/// </summary>
[Collection("IntegrationTestCollection")]
public class GroupReadModelEventHandlerTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;

    public GroupReadModelEventHandlerTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
    }

    // -----------------------------------------------------------------------------------------
    // T009-T014 — GroupCreatedHandler: GroupCreated → group copy created
    // -----------------------------------------------------------------------------------------

    [Fact]
    public async Task CreateGroup_WithValidData_UpsertGroupReadModelInResourcesSchema()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("groupcreated_happy_owner@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        // Act
        var response = await client.CreateGroupAsync("Resources GroupCreated Happy Path");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<CreateGroupResponse>();
        Assert.NotNull(result);
        var groupId = result.Id;
        Assert.NotEqual(Guid.Empty, groupId);

        // Assert — GroupCreatedHandler must create the group copy with matching OwnerId
        var populated = await Eventually.WaitUntilAsync(() => client.GroupCopyExistsAsync(groupId));
        Assert.True(populated,
            "The Resources group copy was not created after group creation — GroupCreated event was not published or handled.");

        var copy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.Equal(groupId, copy.Id);
        Assert.Equal(owner.UserId, copy.Data.OwnerId);
        Assert.Empty(copy.Data.MemberIds);
        Assert.False(copy.Data.Deleted);
    }

    [Fact]
    public async Task CreateGroup_GroupReadModelContainsCorrectOwnerId()
    {
        // Arrange — verifies GroupCreatedHandler stores the correct OwnerId, not just the GroupId.
        var owner1 = await _users.CreateUserAsync("groupcreated_owner1@test.com");
        var owner2 = await _users.CreateUserAsync("groupcreated_owner2@test.com");
        var client1 = new ResourcesTestClient(Factory, owner1);
        var client2 = new ResourcesTestClient(Factory, owner2);

        // Act — each owner creates their own group
        var groupId1 = await client1.CreateGroupAndGetIdAsync("Resources Owner1 Group");
        var groupId2 = await client2.CreateGroupAndGetIdAsync("Resources Owner2 Group");

        // Assert — each group copy carries the correct OwnerId
        var populated1 = await Eventually.WaitUntilAsync(() => client1.GroupCopyExistsAsync(groupId1));
        Assert.True(populated1, "The group copy for owner1 was not created.");

        var populated2 = await Eventually.WaitUntilAsync(() => client1.GroupCopyExistsAsync(groupId2));
        Assert.True(populated2, "The group copy for owner2 was not created.");

        var copy1 = await client1.GetGroupCopyFromDbAsync(groupId1);
        var copy2 = await client1.GetGroupCopyFromDbAsync(groupId2);

        Assert.NotNull(copy1);
        Assert.Equal(owner1.UserId, copy1.Data.OwnerId);

        Assert.NotNull(copy2);
        Assert.Equal(owner2.UserId, copy2.Data.OwnerId);
    }

    // -----------------------------------------------------------------------------------------
    // T015-T019 — GroupDeletedHandler: GroupDeleted → group copy marked deleted (kept, AC-14)
    // -----------------------------------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task DeleteGroup_AfterGroupCreated_MarksGroupCopyDeletedAndKeepsIt()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("groupdeleted_absent_owner@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("Resources GroupDeleted Absent");
        var rowCreated = await Eventually.WaitUntilAsync(() => client.GroupCopyExistsAsync(groupId));
        Assert.True(rowCreated, "Pre-condition failed: the group copy was not created.");
        var created = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(created);

        // Act
        var deleteResponse = await client.DeleteGroupAsync(groupId);
        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);

        // Assert — the copy stays, marked deleted, with a higher version (story 017: a late
        // "group created" must never make the group usable again)
        var deleted = await Eventually.WaitUntilAsync(() => client.GroupCopyDeletedAsync(groupId));
        Assert.True(deleted, "The group copy should be marked deleted after group deletion.");

        var copy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.True(copy.Version > created.Version, $"Expected a version above {created.Version}, got {copy.Version}.");
    }

    // -----------------------------------------------------------------------------------------
    // T020-T024 — GroupMemberAddedHandler: GroupMemberAdded → member in the group copy
    // -----------------------------------------------------------------------------------------

    [Fact]
    public async Task AddMember_WithValidEmail_InsertsGroupMemberReadModelInResourcesSchema()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("membadded_happy_owner@test.com");
        var member = await _users.CreateUserAsync("membadded_happy_member@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("Resources MemberAdded Happy Path");

        // Act
        var addResponse = await client.AddMemberAsync(groupId, member.Email);
        Assert.Equal(HttpStatusCode.Created, addResponse.StatusCode);

        // Assert — GroupMemberAddedHandler must put the member into the group copy
        var populated = await Eventually.WaitUntilAsync(() => client.GroupCopyHasMemberAsync(groupId, member.UserId));
        Assert.True(populated,
            "The member is not in the Resources group copy after AddMember — GroupMemberAdded event was not published or handled.");

        var copy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.Equal(owner.UserId, copy.Data.OwnerId);
        Assert.Equal(new[] { member.UserId }, copy.Data.MemberIds.ToArray());
    }

    [Fact]
    public async Task AddMember_SameMemberAddedTwice_DoesNotInsertDuplicateRow()
    {
        // Arrange — the member must appear once in the copy
        var owner = await _users.CreateUserAsync("membadded_idempotent_owner@test.com");
        var member = await _users.CreateUserAsync("membadded_idempotent_member@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("Resources MemberAdded Idempotent");

        // First add
        var firstAdd = await client.AddMemberAsync(groupId, member.Email);
        Assert.Equal(HttpStatusCode.Created, firstAdd.StatusCode);

        var firstRow = await Eventually.WaitUntilAsync(() => client.GroupCopyHasMemberAsync(groupId, member.UserId));
        Assert.True(firstRow, "Pre-condition: the member did not reach the group copy after the first add.");

        // Act — ManagementGroups enforces its own uniqueness (second add returns 409)
        await client.AddMemberAsync(groupId, member.Email);

        // Assert — the member is listed exactly once
        var copy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.Single(copy.Data.MemberIds, id => id == member.UserId);
    }

    // -----------------------------------------------------------------------------------------
    // T025-T029 — GroupMemberRemovedHandler: GroupMemberRemoved → member out of the group copy
    // -----------------------------------------------------------------------------------------

    [Fact]
    public async Task RemoveMember_AsOwner_DeletesGroupMemberReadModelFromResourcesSchema()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("membremoved_happy_owner@test.com");
        var member = await _users.CreateUserAsync("membremoved_happy_member@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("Resources MemberRemoved Happy Path");
        await client.AddMemberAsync(groupId, member.Email);

        var rowCreated = await Eventually.WaitUntilAsync(() => client.GroupCopyHasMemberAsync(groupId, member.UserId));
        Assert.True(rowCreated, "Pre-condition failed: the member did not reach the group copy after AddMember.");

        // Act
        var removeResponse = await client.RemoveMemberAsync(groupId, member.UserId);
        Assert.Equal(HttpStatusCode.NoContent, removeResponse.StatusCode);

        // Assert — GroupMemberRemovedHandler must take the member out of the copy; the group copy stays
        var removed = await Eventually.WaitUntilAsync(() => client.GroupCopyLacksMemberAsync(groupId, member.UserId));
        Assert.True(removed,
            "The member is still in the Resources group copy after RemoveMember — GroupMemberRemoved event was not published or handled.");

        var copy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.DoesNotContain(member.UserId, copy.Data.MemberIds);
        Assert.False(copy.Data.Deleted);
    }

    [Fact]
    public async Task RemoveMember_WhenMemberReadModelAbsent_HandlesGracefully()
    {
        // Arrange — after the removal is applied, the copy simply lists no such member
        var owner = await _users.CreateUserAsync("membremoved_absent_owner@test.com");
        var member = await _users.CreateUserAsync("membremoved_absent_member@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        var groupId = await client.CreateGroupAndGetIdAsync("Resources MemberRemoved Absent");

        await client.AddMemberAsync(groupId, member.Email);
        var rowCreated = await Eventually.WaitUntilAsync(() => client.GroupCopyHasMemberAsync(groupId, member.UserId));
        Assert.True(rowCreated, "Pre-condition: the member did not reach the group copy.");

        // Act — removal
        var firstRemove = await client.RemoveMemberAsync(groupId, member.UserId);
        Assert.Equal(HttpStatusCode.NoContent, firstRemove.StatusCode);

        var rowRemoved = await Eventually.WaitUntilAsync(() => client.GroupCopyLacksMemberAsync(groupId, member.UserId));
        Assert.True(rowRemoved, "The member should be absent from the group copy after removal.");

        // Assert — the copy is still there and lists no such member
        var finalCopy = await client.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(finalCopy);
        Assert.DoesNotContain(member.UserId, finalCopy.Data.MemberIds);
    }
}
