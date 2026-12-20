using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests;

/// <summary>
/// Story 017, AC-14 (FR-008, spec edge case "two membership changes of one group at the same moment"):
/// each change gets its own version and a full, consistent member list, so the copy in Resources ends up
/// with exactly the members that ManagementGroups has.
///
/// The race is deterministic: the test holds the lock on the group row, starts both HTTP calls, waits
/// until both are blocked on the group, and only then releases the lock.
/// </summary>
public class ConcurrentMembershipChangesTests : IntegrationTestBase
{
    private readonly ManagementGroupsUserFactory _users;

    public ConcurrentMembershipChangesTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task RemoveMember_WhileAnotherMemberIsBeingRemoved_LatestEventCarriesNoRemovedMember()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("a14_remove_remove_owner@test.com");
        var first = await _users.CreateUserAsync("a14_remove_remove_first@test.com");
        var second = await _users.CreateUserAsync("a14_remove_remove_second@test.com");
        var staying = await _users.CreateUserAsync("a14_remove_remove_staying@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);
        var group = await SeedGroupWithCopyAsync(owner, "A14 Remove Remove Group", first, second, staying);

        // Act
        var responses = await RunAtTheSameMomentAsync(group.GroupId,
            () => client.RemoveMemberAsync(group.GroupId, first.UserId),
            () => client.RemoveMemberAsync(group.GroupId, second.UserId));

        // Assert
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.NoContent, r.StatusCode));
        await AssertLatestStateIsCompleteAsync(group, staying.UserId);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task AddMember_WhileAnotherMemberIsBeingRemoved_LatestEventCarriesExactlyTheCurrentMembers()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("a14_add_remove_owner@test.com");
        var removed = await _users.CreateUserAsync("a14_add_remove_removed@test.com");
        var added = await _users.CreateUserAsync("a14_add_remove_added@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);
        var group = await SeedGroupWithCopyAsync(owner, "A14 Add Remove Group", removed);

        // Act
        var responses = await RunAtTheSameMomentAsync(group.GroupId,
            () => client.RemoveMemberAsync(group.GroupId, removed.UserId),
            () => client.AddMemberAsync(group.GroupId, added.Email));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.Created, responses[1].StatusCode);
        await AssertLatestStateIsCompleteAsync(group, added.UserId);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task AddMember_WhileAnotherMemberIsBeingAdded_LatestEventCarriesBothMembers()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("a14_add_add_owner@test.com");
        var first = await _users.CreateUserAsync("a14_add_add_first@test.com");
        var second = await _users.CreateUserAsync("a14_add_add_second@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);
        var group = await SeedGroupWithCopyAsync(owner, "A14 Add Add Group");

        // Act
        var responses = await RunAtTheSameMomentAsync(group.GroupId,
            () => client.AddMemberAsync(group.GroupId, first.Email),
            () => client.AddMemberAsync(group.GroupId, second.Email));

        // Assert
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        await AssertLatestStateIsCompleteAsync(group, first.UserId, second.UserId);
    }

    // helpers ------------------------------------------------------------------------------------------

    private async Task<SeededManagementGroup> SeedGroupWithCopyAsync(AuthenticatedUser owner, string name, params AuthenticatedUser[] members)
    {
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, name, members.Select(m => (m.UserId, m.Email)).ToArray());
        await data.SeedGroupCopyAsync(group.GroupId, group.Version, group.State);
        return group;
    }

    /// <summary>Starts both changes while the group row is locked and lets them go once both wait for it.</summary>
    private async Task<HttpResponseMessage[]> RunAtTheSameMomentAsync(
        Guid groupId, Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second)
    {
        var changes = Array.Empty<Task<HttpResponseMessage>>();
        await new ModuleDataAccess(Factory.Services).WithContextAsync(ModuleDataAccess.ManagementGroups, async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            // Raw SQL: EF Core has no query for a row lock.
            await db.Database.ExecuteSqlAsync(
                $"""SELECT 1 FROM management_groups."ManagementGroups" WHERE "Id" = {groupId} FOR UPDATE""");

            changes = new[] { first(), second() };
            Assert.True(await BlockedStatements.WaitForAsync(Factory.ConnectionString, changes.Length),
                "Precondition: the two membership changes never waited for the lock on the group.");

            await transaction.CommitAsync();
            return 0;
        });
        return await Task.WhenAll(changes);
    }

    /// <summary>
    /// The two changes have consecutive versions, and the event with the highest one carries exactly the
    /// members stored in ManagementGroups; the copy in Resources ends up the same.
    /// </summary>
    private async Task AssertLatestStateIsCompleteAsync(SeededManagementGroup group, params Guid[] expectedMemberIds)
    {
        var data = new ModuleDataAccess(Factory.Services);
        var stored = await data.GetManagementGroupMemberIdsAsync(group.GroupId);
        Assert.Equal(Sorted(expectedMemberIds), Sorted(stored));

        var events = Factory.PublishedMessages.Published
            .OfType<IReadModelEvent<GroupState>>()
            .Where(e => e.ReadModelId == group.GroupId)
            .OrderBy(e => e.Version)
            .ToList();
        Assert.Equal(new[] { group.Version + 1, group.Version + 2 }, events.Select(e => e.Version));

        Assert.Equal(Sorted(stored), Sorted(events[^1].Data.MemberIds));

        var latestVersion = events[^1].Version;
        Assert.True(await Eventually.WaitUntilAsync(async () =>
                (await data.GetGroupCopyAsync(group.GroupId))?.Version == latestVersion),
            "The latest membership event was not applied in Resources.");
        var copy = await data.GetGroupCopyAsync(group.GroupId);
        Assert.Equal(Sorted(stored), Sorted(copy!.Data.MemberIds));
    }

    private static List<Guid> Sorted(IEnumerable<Guid> ids) => ids.OrderBy(x => x).ToList();
}
