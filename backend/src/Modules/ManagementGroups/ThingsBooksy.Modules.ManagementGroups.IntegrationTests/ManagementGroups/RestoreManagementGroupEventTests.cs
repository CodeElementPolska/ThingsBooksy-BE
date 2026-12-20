using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests;

/// <summary>
/// Story 017, AC-16 (FR-008, DEC-15), the publishing side: restoring a group raises its version and
/// publishes GroupRestored with the group's state, which is what unlocks the group in Resources.
/// </summary>
public class RestoreManagementGroupEventTests : IntegrationTestBase
{
    private readonly ManagementGroupsUserFactory _users;

    public RestoreManagementGroupEventTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-16")]
    public async Task RestoreGroup_AsOwner_RaisesVersionAndPublishesGroupRestoredWithState()
    {
        // Arrange — a deleted group with one member
        var owner = await _users.CreateUserAsync("a16_event_owner@test.com");
        var member = await _users.CreateUserAsync("a16_event_member@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, "A16 Event Group", (member.UserId, member.Email));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteGroupAsync(group.GroupId)).StatusCode);
        var deletedVersion = await data.GetManagementGroupVersionAsync(group.GroupId);

        // Act
        var response = await client.RestoreGroupAsync(group.GroupId);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(deletedVersion + 1, await data.GetManagementGroupVersionAsync(group.GroupId));

        var restored = Assert.Single(Factory.PublishedMessages.OfType<GroupRestored>(), e => e.GroupId == group.GroupId);
        Assert.Equal(deletedVersion + 1, restored.Version);
        Assert.Equal(owner.UserId, restored.Data.OwnerId);
        Assert.Equal(member.UserId, Assert.Single(restored.Data.MemberIds));
        Assert.False(restored.Data.Deleted);
    }
}
