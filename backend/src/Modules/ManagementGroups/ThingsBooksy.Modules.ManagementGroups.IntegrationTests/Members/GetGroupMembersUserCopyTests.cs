using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests;

/// <summary>
/// Story 017, AC-9(a): people who signed up are known to ManagementGroups through the event-fed user copy.
/// The member list joins that copy, so it shows the owner's and the member's sign-up e-mails as before.
/// </summary>
public class GetGroupMembersUserCopyTests : IntegrationTestBase
{
    public GetGroupMembersUserCopyTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
    }

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task GetGroupMembers_WhenOwnerAndMemberSignedUp_ReturnsTheirEmailsFromUserCopy()
    {
        // Arrange — both people exist only through sign-up; their copies arrive with the events
        const string ownerEmail = "a9_memberlist_owner@test.com";
        const string memberEmail = "a9_memberlist_member@test.com";
        var users = new UsersTestClient(Factory);
        var data = new ModuleDataAccess(Factory.Services);
        var owner = await users.RegisterAndLoginAsync(ownerEmail);
        var member = await users.RegisterAndLoginAsync(memberEmail);

        var copied = await Eventually.WaitUntilAsync(async () =>
            await data.GetUserCopyAsync(owner.UserId) is not null && await data.GetUserCopyAsync(member.UserId) is not null);
        Assert.True(copied, "The signed-up users did not reach the ManagementGroups user copy.");

        var groups = new ManagementGroupsTestClient(Factory, owner);
        var groupId = await groups.CreateGroupAndGetIdAsync("A9 Member List Group");
        var added = await groups.AddMemberAsync(groupId, memberEmail);
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);

        // Act
        var response = await groups.GetGroupMembersAsync(groupId);

        // Assert — owner first, then the member, each with the e-mail they signed up with
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.Content.ReadFromJsonAsync<MembersPage>();
        Assert.NotNull(page);
        Assert.Collection(page.Items,
            first => Assert.Equal(new MemberItem(owner.UserId, ownerEmail, true), first),
            second => Assert.Equal(new MemberItem(member.UserId, memberEmail, false), second));
        Assert.Null(page.NextCursor);
    }

    // Response shape — test-only, the module's result types are internal
    private sealed record MembersPage(List<MemberItem> Items, Guid? NextCursor);

    private sealed record MemberItem(Guid UserId, string Email, bool IsOwner);
}
