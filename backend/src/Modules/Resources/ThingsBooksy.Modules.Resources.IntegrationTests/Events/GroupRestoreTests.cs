using System;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.Core.Domain;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-16 (DEC-15, FR-009): a restored group can be used in Resources again at once, with no
/// further membership change; what the deletion removed stays removed; and a deletion that arrives after a
/// newer event removes nothing.
/// </summary>
[Collection("IntegrationTestCollection")]
public class GroupRestoreTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;
    private readonly ResourcesResourceSchemaFactory _schemas;
    private readonly ResourcesResourceInstanceFactory _instances;

    public GroupRestoreTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
        _schemas = new ResourcesResourceSchemaFactory(factory);
        _instances = new ResourcesResourceInstanceFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-16")]
    public async Task RestoreGroup_AfterDeletionWasDelivered_OwnerAndMemberCanUseGroupAgainWithoutOldResources()
    {
        // Arrange — a group with a member, a schema and an instance, whose deletion reached Resources
        var owner = await _users.CreateUserAsync("a16_restore_owner@test.com");
        var member = await _users.CreateUserAsync("a16_restore_member@test.com");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var memberClient = new ResourcesTestClient(Factory, member);
        var data = new ModuleDataAccess(Factory.Services);
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A16 Restored Group", member);
        var (_, instance) = await SeedResourcesAsync(group.GroupId, owner.UserId);

        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteGroupAsync(group.GroupId)).StatusCode);
        Assert.True(await Eventually.WaitUntilAsync(() => ownerClient.GroupCopyDeletedAsync(group.GroupId)),
            "Precondition: the deletion never reached Resources.");
        Assert.True(await ownerClient.IsRefusedReadingGroupAsync(group.GroupId), "Precondition: the owner can still read the deleted group.");
        Assert.True(await memberClient.IsRefusedReadingGroupAsync(group.GroupId), "Precondition: the member can still read the deleted group.");

        // Act — restore, with no further membership change
        Assert.Equal(HttpStatusCode.OK, (await owner.RestoreGroupAsync(group.GroupId)).StatusCode);

        // Assert — the owner and the member can read the group again
        Assert.True(await Eventually.WaitUntilAsync(() => ownerClient.CanReadGroupAsync(group.GroupId)),
            "The owner cannot read the restored group in Resources.");
        Assert.True(await memberClient.CanReadGroupAsync(group.GroupId), "The member cannot read the restored group in Resources.");

        // Assert — the copy is ManagementGroups' state
        var copy = await ownerClient.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(copy);
        Assert.Equal(await data.GetManagementGroupVersionAsync(group.GroupId), copy.Version);
        Assert.False(copy.Data.Deleted);
        Assert.Equal(member.UserId, Assert.Single(copy.Data.MemberIds));

        // Assert — the schema and the instance removed by the deletion do not come back
        Assert.Empty(await ownerClient.GetResourceSchemasByGroupFromDbAsync(group.GroupId));
        var storedInstance = await ownerClient.GetResourceInstanceFromDbAsync(instance.Id);
        Assert.NotNull(storedInstance);
        Assert.NotNull(storedInstance.DeletedAt);

        // Assert — the owner can work in the group again
        Assert.Equal(HttpStatusCode.Created,
            (await ownerClient.CreateResourceSchemaAsync(group.GroupId, "After Restore")).StatusCode);
    }

    [Fact]
    [Trait("AC", "AC-16")]
    public async Task RestoreGroup_WhenDeletionArrivesAfterRestore_KeepsSchemasAndInstances()
    {
        // Arrange — Resources cannot store the deleted state of this group, so the deletion keeps failing
        // until a newer event has been applied
        var owner = await _users.CreateUserAsync("a16_late_owner@test.com");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A16 Late Deletion Group");
        var (schema, instance) = await SeedResourcesAsync(group.GroupId, owner.UserId);
        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources", new[] { group.GroupId.ToString(), "\"deleted\": true" });

        // Act
        Assert.Equal(HttpStatusCode.NoContent, (await ownerClient.DeleteGroupAsync(group.GroupId)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.RestoreGroupAsync(group.GroupId)).StatusCode);

        // Assert — the restore is applied although the deletion is still waiting for its retry
        var expectedVersion = await data.GetManagementGroupVersionAsync(group.GroupId);
        var restoreApplied = await Eventually.WaitUntilAsync(async () =>
            await ownerClient.GetGroupCopyFromDbAsync(group.GroupId) is { Data.Deleted: false } c && c.Version == expectedVersion);
        Assert.True(restoreApplied, "The restore was not applied in Resources.");

        // Assert — the deletion arrives afterwards
        var deleted = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupDeleted", group.GroupId.ToString());
        var deletion = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, deleted.Id,
            e => e.ProcessedAt is not null, Eventually.ParkingTimeout);
        Assert.True(deletion is { ProcessedAt: not null, Attempts: > 1 },
            $"Precondition: the deletion was not delivered after the restore. Inbox row: {deletion}");

        // Assert — it removed nothing
        await AssertNothingRemovedAsync(ownerClient, schema, instance);
        Assert.True(await ownerClient.CanReadGroupAsync(group.GroupId), "The owner lost access to the restored group.");
    }

    [Fact]
    [Trait("AC", "AC-16")]
    public async Task DeliverGroupDeleted_WhenNewerEventWasApplied_KeepsSchemasAndInstances()
    {
        // Arrange — the copy already has version 3 of a live group
        var owner = await _users.CreateUserAsync("a16_stale_deletion_owner@test.com");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);
        var groupId = Guid.CreateVersion7();
        await _groups.CreateGroupCopyAsync(groupId, owner.UserId, Array.Empty<Guid>(), version: 3);
        var (schema, instance) = await SeedResourcesAsync(groupId, owner.UserId);

        // Act — the deletion with version 2 is delivered now
        var deletionId = await new ResourcesIncomingEvents(Factory).StoreAsync(
            new GroupDeleted(groupId) { Version = 2, Data = new GroupState(owner.UserId, Array.Empty<Guid>(), true) });
        var deletion = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, deletionId, e => e.ProcessedAt is not null);
        Assert.True(deletion is { ProcessedAt: not null }, $"Precondition: the deletion was not delivered. Inbox row: {deletion}");

        // Assert — neither the group's resources nor its copy changed
        await AssertNothingRemovedAsync(ownerClient, schema, instance);
        var copy = await ownerClient.GetGroupCopyFromDbAsync(groupId);
        Assert.NotNull(copy);
        Assert.Equal(3, copy.Version);
        Assert.False(copy.Data.Deleted);
    }

    // helpers ------------------------------------------------------------------------------------------

    private async Task<(ResourceSchema Schema, ResourceInstance Instance)> SeedResourcesAsync(Guid groupId, Guid ownerId)
    {
        var schema = await _schemas.CreateResourceSchemaAsync(groupId, ownerId, "Kayaks");
        var instance = await _instances.CreateResourceInstanceAsync(schema, ownerId, "Kayak 1");
        return (schema, instance);
    }

    private static async Task AssertNothingRemovedAsync(ResourcesTestClient client, ResourceSchema schema, ResourceInstance instance)
    {
        var storedSchema = await client.GetResourceSchemaFromDbAsync(schema.Id);
        Assert.True(storedSchema is { DeletedAt: null }, "A late deletion event removed a schema of a live group.");
        var storedInstance = await client.GetResourceInstanceFromDbAsync(instance.Id);
        Assert.True(storedInstance is { DeletedAt: null }, "A late deletion event removed an instance of a live group.");
    }
}
