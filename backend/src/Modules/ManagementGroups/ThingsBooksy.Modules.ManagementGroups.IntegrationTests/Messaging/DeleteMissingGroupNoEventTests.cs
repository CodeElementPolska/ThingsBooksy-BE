using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, sighted pass: deleting a group that ManagementGroups cannot find (it never existed, or it is
/// already deleted) is rejected, changes nothing and stores no event. No acceptance criterion describes
/// this case, hence the UNSPECIFIED tag.
/// </summary>
public class DeleteMissingGroupNoEventTests : IntegrationTestBase
{
    private readonly ManagementGroupsUserFactory _users;

    public DeleteMissingGroupNoEventTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
    }

    [Fact]
    [Trait("AC", "UNSPECIFIED")]
    public async Task DeleteGroup_WhenGroupNeverExisted_Returns400AndStoresNoEvent()
    {
        // Arrange
        var user = await _users.CreateUserAsync("un_delete_unknown_group@test.com");
        var groups = new ManagementGroupsTestClient(Factory, user);
        var data = new ModuleDataAccess(Factory.Services);
        var unknownGroupId = Guid.CreateVersion7();

        // Act
        var response = await groups.DeleteGroupAsync(unknownGroupId);

        // Assert
        await ErrorResponse.AssertAsync(response, HttpStatusCode.BadRequest,
            "management_groups_domain", $"Management group '{unknownGroupId}' was not found.");
        Assert.Empty(await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups));
    }

    [Fact]
    [Trait("AC", "UNSPECIFIED")]
    public async Task DeleteGroup_WhenAlreadyDeleted_Returns400AndStoresNoSecondEvent()
    {
        // Arrange — the owner has deleted the group once
        var owner = await _users.CreateUserAsync("un_delete_twice_owner@test.com");
        var groups = new ManagementGroupsTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, "UN Delete Twice Group");

        var first = await groups.DeleteGroupAsync(group.GroupId);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        var firstEvent = Assert.Single(await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups));
        Assert.True(firstEvent.IsEvent("GroupDeleted"), $"Unexpected stored event: {firstEvent}");
        var afterFirst = await groups.GetGroupFromDbAsync(group.GroupId);
        Assert.NotNull(afterFirst);

        // Act
        var second = await groups.DeleteGroupAsync(group.GroupId);

        // Assert
        await ErrorResponse.AssertAsync(second, HttpStatusCode.BadRequest,
            "management_groups_domain", $"Management group '{group.GroupId}' was not found.");

        // Assert — no second event, and the deleted group keeps its version and deletion time
        var stored = Assert.Single(await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups));
        Assert.Equal(firstEvent.Id, stored.Id);
        var afterSecond = await groups.GetGroupFromDbAsync(group.GroupId);
        Assert.NotNull(afterSecond);
        Assert.Equal(afterFirst.Version, afterSecond.Version);
        Assert.Equal(afterFirst.DeletedAt, afterSecond.DeletedAt);
    }
}
