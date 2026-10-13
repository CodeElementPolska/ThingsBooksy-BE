using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-3: an event whose handling in the receiving module fails on the first attempt and
/// succeeds on a later one is retried, and the receiving module applies the change exactly as if the
/// first attempt had succeeded.
///
/// The Resources handling of GroupMemberAdded fails once because its write in the resources schema
/// fails once (<see cref="DbWriteFault"/>, times = 1); the retry then succeeds.
/// </summary>
[Collection("IntegrationTestCollection")]
public class RetryTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;

    public RetryTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-3")]
    public async Task AddMember_WhenResourcesHandlingFailsOnFirstAttempt_AppliesMemberAfterRetryAsIfFirstAttemptSucceeded()
    {
        // Arrange — the group in ManagementGroups and its Resources copy at the same version
        var owner = await _users.CreateUserAsync("a3_retry_owner@test.com");
        var member = await _users.CreateUserAsync("a3_retry_member@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A3 Retry Group");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var memberClient = new ResourcesTestClient(Factory, member);
        var data = new ModuleDataAccess(Factory.Services);

        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources", new[] { member.UserId.ToString() }, times: 1);

        // Act
        var add = await ownerClient.AddMemberAsync(group.GroupId, member.Email);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        // Assert — the event was retried and is processed after 2 attempts
        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberAdded",
            group.GroupId.ToString(), member.UserId.ToString());
        var inbox = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, stored.Id, e => e.ProcessedAt is not null);
        Assert.True(inbox is { ProcessedAt: not null }, $"Resources never processed the retried event. Inbox row: {inbox}");
        Assert.Equal(2, inbox!.Attempts);
        Assert.Null(inbox.FailedAt);
        Assert.True(await fault.MatchedWritesAsync() >= 2, "The first attempt was not made to fail or no retry wrote the change.");

        // Assert — the copy is exactly what ManagementGroups' latest state says (as if no failure happened)
        var expectedVersion = await data.GetManagementGroupVersionAsync(group.GroupId);
        var expectedMembers = await data.GetManagementGroupMemberIdsAsync(group.GroupId);
        var copy = await ownerClient.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(copy);
        Assert.Equal(expectedVersion, copy.Version);
        Assert.Equal(owner.UserId, copy.Data.OwnerId);
        Assert.Equal(expectedMembers.OrderBy(x => x), copy.Data.MemberIds.OrderBy(x => x));
        Assert.Equal(new[] { member.UserId }, copy.Data.MemberIds.ToArray());
        Assert.False(copy.Data.Deleted);

        // Assert — the added member can read the group's resources
        var read = await memberClient.GetResourceSchemasAsync(group.GroupId);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }
}
