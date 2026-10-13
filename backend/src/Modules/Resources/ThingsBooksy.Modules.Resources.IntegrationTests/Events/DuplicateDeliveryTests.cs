using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-4 (Resources receivers): the same event (same message id) that reaches Resources twice
/// leaves its data exactly as after the first copy — the group copy, and for GroupDeleted also the
/// cascade on schemas and instances — with no error and no parked row.
///
/// The second copy is produced by making the already completed stored event uncompleted again
/// (<see cref="ModuleDataAccess.MarkOutboxMessageUncompletedAsync"/>, tasks.md T018), so delivery sends
/// the same message id a second time.
/// </summary>
[Collection("IntegrationTestCollection")]
public class DuplicateDeliveryTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;
    private readonly ResourcesResourceSchemaFactory _schemas;
    private readonly ResourcesResourceInstanceFactory _instances;

    public DuplicateDeliveryTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
        _schemas = new ResourcesResourceSchemaFactory(factory);
        _instances = new ResourcesResourceInstanceFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-4")]
    public async Task AddMember_WhenSameEventIsDeliveredTwice_GroupCopyIsAppliedOnce()
    {
        // Arrange — the member is added and the event processed once by Resources
        var owner = await _users.CreateUserAsync("a4_dup_add_owner@test.com");
        var member = await _users.CreateUserAsync("a4_dup_add_member@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A4 Duplicate Add Group");
        var client = new ResourcesTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);

        var add = await client.AddMemberAsync(group.GroupId, member.Email);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            group.GroupId.ToString(), member.UserId.ToString());
        var firstInbox = await WaitUntilProcessedAndCompletedAsync(data, stored.Id);

        var before = await client.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(before);
        Assert.Contains(member.UserId, before.Data.MemberIds);
        var errorsBefore = Factory.CapturedLogs.AtLevel(LogLevel.Error).Count;

        // Act — the same message id is delivered a second time
        await data.MarkOutboxMessageUncompletedAsync(ModuleDataAccess.ManagementGroups, stored.Id);
        await WaitUntilCompletedAsync(data, stored.Id, "The second copy of GroupMemberAdded was never completed.");

        // Assert — the copy looks exactly as after the first copy
        var after = await client.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(after);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.Data.OwnerId, after.Data.OwnerId);
        Assert.Equal(before.Data.MemberIds.ToArray(), after.Data.MemberIds.ToArray());
        Assert.Equal(before.Data.Deleted, after.Data.Deleted);
        Assert.Single(after.Data.MemberIds, id => id == member.UserId);

        // Assert — applied once: one inbox row, processed by the first copy, no error, not parked
        await AssertProcessedOnceAsync(data, stored.Id, firstInbox, errorsBefore, group.GroupId);
    }

    [Fact]
    [Trait("AC", "AC-4")]
    public async Task DeleteGroup_WhenSameEventIsDeliveredTwice_CascadeAndGroupCopyAreAppliedOnce()
    {
        // Arrange — a group with 2 schemas and 3 instances; it is deleted and the event processed once
        var owner = await _users.CreateUserAsync("a4_dup_delete_owner@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A4 Duplicate Delete Group");
        var schema1 = await _schemas.CreateResourceSchemaAsync(group.GroupId, owner.UserId, "A4 Boats");
        var schema2 = await _schemas.CreateResourceSchemaAsync(group.GroupId, owner.UserId, "A4 Bikes");
        await _instances.CreateResourceInstanceAsync(schema1, owner.UserId, "A4 Boat 1");
        await _instances.CreateResourceInstanceAsync(schema1, owner.UserId, "A4 Boat 2");
        await _instances.CreateResourceInstanceAsync(schema2, owner.UserId, "A4 Bike 1");
        var client = new ResourcesTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);

        var delete = await client.DeleteGroupAsync(group.GroupId);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupDeleted",
            group.GroupId.ToString());
        var firstInbox = await WaitUntilProcessedAndCompletedAsync(data, stored.Id);

        var copyBefore = await client.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(copyBefore);
        Assert.True(copyBefore.Data.Deleted, "Precondition: the first copy of GroupDeleted marks the group copy deleted.");
        Assert.Empty(await client.GetResourceSchemasByGroupFromDbAsync(group.GroupId));
        var instancesBefore = (await client.GetResourceInstancesByGroupFromDbAsync(group.GroupId))
            .OrderBy(i => i.Id).Select(i => (i.Id, i.DeletedAt, i.UpdatedAt)).ToArray();
        Assert.Equal(3, instancesBefore.Length);
        Assert.All(instancesBefore, i => Assert.NotNull(i.DeletedAt));
        var errorsBefore = Factory.CapturedLogs.AtLevel(LogLevel.Error).Count;

        // Act — the same message id is delivered a second time
        await data.MarkOutboxMessageUncompletedAsync(ModuleDataAccess.ManagementGroups, stored.Id);
        await WaitUntilCompletedAsync(data, stored.Id, "The second copy of GroupDeleted was never completed.");

        // Assert — schemas, instances and the copy look exactly as after the first copy
        Assert.Empty(await client.GetResourceSchemasByGroupFromDbAsync(group.GroupId));
        var instancesAfter = (await client.GetResourceInstancesByGroupFromDbAsync(group.GroupId))
            .OrderBy(i => i.Id).Select(i => (i.Id, i.DeletedAt, i.UpdatedAt)).ToArray();
        Assert.Equal(instancesBefore, instancesAfter);

        var copyAfter = await client.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(copyAfter);
        Assert.Equal(copyBefore.Version, copyAfter.Version);
        Assert.True(copyAfter.Data.Deleted);
        Assert.Equal(copyBefore.Data.OwnerId, copyAfter.Data.OwnerId);
        Assert.Equal(copyBefore.Data.MemberIds.ToArray(), copyAfter.Data.MemberIds.ToArray());

        // Assert — applied once: one inbox row, processed by the first copy, no error, not parked
        await AssertProcessedOnceAsync(data, stored.Id, firstInbox, errorsBefore, group.GroupId);
    }

    private static async Task<InboxEntry> WaitUntilProcessedAndCompletedAsync(ModuleDataAccess data, Guid messageId)
    {
        var inbox = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, messageId, e => e.ProcessedAt is not null);
        Assert.True(inbox is { ProcessedAt: not null }, $"The first copy was not processed by Resources. Inbox row: {inbox}");
        await WaitUntilCompletedAsync(data, messageId, "The stored event was not completed after Resources processed it.");
        return inbox!;
    }

    private static async Task WaitUntilCompletedAsync(ModuleDataAccess data, Guid messageId, string failure)
    {
        var completed = await Eventually.WaitUntilAsync(async () =>
            (await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups)).Single(o => o.Id == messageId).SentAt is not null);
        Assert.True(completed, failure);
    }

    private async Task AssertProcessedOnceAsync(
        ModuleDataAccess data, Guid messageId, InboxEntry firstInbox, int errorsBefore, Guid groupId)
    {
        var row = Assert.Single(await data.GetInboxAsync(ModuleDataAccess.Resources), e => e.Id == messageId);
        Assert.Equal(firstInbox.ProcessedAt, row.ProcessedAt);
        Assert.Null(row.FailedAt);
        Assert.Null(row.LastError);

        Assert.DoesNotContain(Factory.CapturedLogs.AtLevel(LogLevel.Error).Skip(errorsBefore),
            e => e.FullText.Contains(groupId.ToString(), StringComparison.OrdinalIgnoreCase));
    }
}
