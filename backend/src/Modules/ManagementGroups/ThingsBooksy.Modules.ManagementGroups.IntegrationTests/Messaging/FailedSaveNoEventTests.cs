using System;
using System.Linq;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-2: when saving a change fails and nothing is stored, no event is stored for delivery
/// and no event is delivered to any other module.
///
/// The save is made to fail in the database (<see cref="DbWriteFault"/>): the write of the change's row
/// raises an error, so the producing module's save fails. Delivery bookkeeping tables are not affected.
/// </summary>
public class FailedSaveNoEventTests : IntegrationTestBase
{
    private readonly ManagementGroupsUserFactory _users;

    public FailedSaveNoEventTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-2")]
    public async Task AddMember_WhenSavingMembershipFails_StoresNoEventAndResourcesCopyStaysUnchanged()
    {
        // Arrange — a group in ManagementGroups and its Resources copy at the same version
        var owner = await _users.CreateUserAsync("a2_failedsave_owner@test.com");
        var member = await _users.CreateUserAsync("a2_failedsave_member@test.com");
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, "A2 Failed Save Group");
        await data.SeedGroupCopyAsync(group.GroupId, group.Version, group.State);
        var groups = new ManagementGroupsTestClient(Factory, owner);

        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "management_groups", new[] { member.UserId.ToString() });

        // Act
        var response = await groups.AddMemberAsync(group.GroupId, member.Email);

        // Assert — the save failed and nothing of the change is stored
        Assert.False(response.IsSuccessStatusCode,
            $"Adding the member succeeded ({(int)response.StatusCode}) although its save was made to fail.");
        Assert.True(await fault.MatchedWritesAsync() >= 1, "The membership write never reached the database.");
        Assert.Empty(await groups.GetMembersFromDbAsync(group.GroupId));
        Assert.Equal(group.Version, await data.GetManagementGroupVersionAsync(group.GroupId));

        // Assert — no event is stored for delivery
        var outbox = await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups);
        Assert.DoesNotContain(outbox, o => o.PayloadContains(group.GroupId.ToString()));
        Assert.DoesNotContain(outbox, o => o.PayloadContains(member.UserId.ToString()));

        // Assert — after the delivery window Resources has received nothing
        await Task.Delay(Eventually.DeliveryWindow);

        var copy = await data.GetGroupCopyAsync(group.GroupId);
        Assert.NotNull(copy);
        Assert.Equal(group.Version, copy.Version);
        Assert.Equal(owner.UserId, copy.Data.OwnerId);
        Assert.DoesNotContain(member.UserId, copy.Data.MemberIds);
        Assert.False(copy.Data.Deleted);

        var resourcesInbox = await data.GetInboxAsync(ModuleDataAccess.Resources);
        Assert.DoesNotContain(resourcesInbox, e => IsEvent(e.Name, "GroupMemberAdded"));
    }

    [Fact]
    [Trait("AC", "AC-2")]
    public async Task SignUpUser_WhenSavingUserFails_StoresNoEventAndManagementGroupsNeverReceivesIt()
    {
        // Arrange
        const string email = "a2_failedsave_signup@test.com";
        var users = new UsersTestClient(Factory);
        var data = new ModuleDataAccess(Factory.Services);

        await using var fault = await DbWriteFault.FailWritesAsync(Factory.ConnectionString, "users", new[] { email });

        // Act
        var response = await users.SignUpAsync(email);

        // Assert — the save failed and nothing is stored
        Assert.False(response.IsSuccessStatusCode,
            $"Sign-up succeeded ({(int)response.StatusCode}) although its save was made to fail.");
        Assert.True(await fault.MatchedWritesAsync() >= 1, "The user write never reached the database.");

        // Assert — no event is stored for delivery
        var outbox = await data.GetOutboxAsync(ModuleDataAccess.Users);
        Assert.DoesNotContain(outbox, o => o.PayloadContains(email));

        // Assert — after the delivery window ManagementGroups has received nothing
        await Task.Delay(Eventually.DeliveryWindow);

        Assert.Empty(await data.GetUserCopiesByEmailAsync(email));
        var inbox = await data.GetInboxAsync(ModuleDataAccess.ManagementGroups);
        Assert.DoesNotContain(inbox, e => IsEvent(e.Name, "UserSignedUp"));
    }

    private static bool IsEvent(string? name, string eventTypeName)
        => Normalize(name).Contains(Normalize(eventTypeName));

    private static string Normalize(string? value)
        => new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
}
