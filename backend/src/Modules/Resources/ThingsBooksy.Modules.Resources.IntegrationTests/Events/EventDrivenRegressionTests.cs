using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Hosting;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-9: the three event-driven behaviours of today still give the same result, within the
/// delivery window of 10 s (DEC-6):
/// (a) a signed-up user can be added to a group by e-mail;
/// (b) a created group can get resource schemas from its owner;
/// (c) an added member can read the group's resources.
///
/// A user who acts inside the window gets, unchanged, today's answer for a not-yet-known user or group
/// (F-11). "Inside the window" is made deterministic on a host of its own database whose delivery has
/// not started (<see cref="IsolatedDatabase"/>, <c>outbox:startDelay</c> far in the future): the change
/// is stored and not yet delivered.
/// </summary>
[Collection("IntegrationTestCollection")]
public class EventDrivenRegressionTests : IntegrationTestBase
{
    private const string GroupForbidden = "Access to this group is forbidden.";

    // The isolated host must not deliver anything while the test acts inside the window.
    private static readonly Dictionary<string, string?> DeliveryNotStarted = new()
    {
        ["outbox:startDelay"] = "1.00:00:00",
    };

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;
    private readonly ResourcesResourceSchemaFactory _schemas;

    public EventDrivenRegressionTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
        _schemas = new ResourcesResourceSchemaFactory(factory);
    }

    // (a) signed-up user added by e-mail ------------------------------------------------------------

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task SignUpUser_ThenOwnerAddsByEmail_SucceedsWithinDeliveryWindow()
    {
        // Arrange — a group of an owner in ManagementGroups
        const string email = "a9a_signup_member@test.com";
        var owner = await _users.CreateUserAsync("a9a_signup_owner@test.com");
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, "A9a Signup Group");
        var ownerClient = new ResourcesTestClient(Factory, owner);

        // Act — the user signs up; the owner adds them by e-mail as soon as it works
        var clock = Stopwatch.StartNew();
        var signUp = await new UsersTestClient(Factory).SignUpAsync(email);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

        HttpResponseMessage? add = null;
        var added = await Eventually.WaitUntilAsync(async () =>
        {
            add = await ownerClient.AddMemberAsync(group.GroupId, email);
            return add.StatusCode == HttpStatusCode.Created;
        }, interval: PollInterval);
        var elapsed = clock.Elapsed;

        // Assert — same result as before the story, within the window
        Assert.True(added, $"The signed-up user could not be added by e-mail; last answer {(int?)add?.StatusCode}.");
        Assert.True(elapsed <= Eventually.DeliveryWindow,
            $"Adding the signed-up user succeeded after {elapsed.TotalSeconds:F1} s, more than {Eventually.DeliveryWindow.TotalSeconds} s.");

        var copy = Assert.Single(await data.GetUserCopiesByEmailAsync(email));
        Assert.Equal(new[] { copy.Id }, (await data.GetManagementGroupMemberIdsAsync(group.GroupId)).ToArray());
    }

    // (b) created group gets resource schemas from its owner -----------------------------------------

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task CreateGroup_ThenOwnerCreatesResourceSchema_SucceedsWithinDeliveryWindow()
    {
        // Arrange
        var owner = await _users.CreateUserAsync("a9b_group_owner@test.com");
        var client = new ResourcesTestClient(Factory, owner);

        // Act — the group is created; the owner creates a schema as soon as it works
        var clock = Stopwatch.StartNew();
        var groupId = await client.CreateGroupAndGetIdAsync("A9b Created Group");

        HttpResponseMessage? create = null;
        var createdSchema = await Eventually.WaitUntilAsync(async () =>
        {
            create = await client.CreateResourceSchemaAsync(groupId, "A9b Tents");
            return create.StatusCode == HttpStatusCode.Created;
        }, interval: PollInterval);
        var elapsed = clock.Elapsed;

        // Assert — same result as before the story, within the window
        Assert.True(createdSchema, $"The owner of a created group could not create a schema; last answer {(int?)create?.StatusCode}.");
        Assert.True(elapsed <= Eventually.DeliveryWindow,
            $"Creating the schema succeeded after {elapsed.TotalSeconds:F1} s, more than {Eventually.DeliveryWindow.TotalSeconds} s.");

        var schema = Assert.Single(await client.GetResourceSchemasByGroupFromDbAsync(groupId));
        Assert.Equal("A9b Tents", schema.Name);
        Assert.Null(schema.DeletedAt);
    }

    // (c) added member reads the group's resources ---------------------------------------------------

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task AddMember_ThenMemberReadsResourceSchemas_SucceedsWithinDeliveryWindow()
    {
        // Arrange — a group in ManagementGroups and its Resources copy, with one schema
        var owner = await _users.CreateUserAsync("a9c_member_owner@test.com");
        var member = await _users.CreateUserAsync("a9c_member_member@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A9c Member Group");
        var schema = await _schemas.CreateResourceSchemaAsync(group.GroupId, owner.UserId, "A9c Lanterns");
        var ownerClient = new ResourcesTestClient(Factory, owner);
        var memberClient = new ResourcesTestClient(Factory, member);

        // Act — the owner adds the member; the member reads as soon as it works
        var clock = Stopwatch.StartNew();
        var add = await ownerClient.AddMemberAsync(group.GroupId, member.Email);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        HttpResponseMessage? read = null;
        var readable = await Eventually.WaitUntilAsync(async () =>
        {
            read = await memberClient.GetResourceSchemasAsync(group.GroupId);
            return read.StatusCode == HttpStatusCode.OK;
        }, interval: PollInterval);
        var elapsed = clock.Elapsed;

        // Assert — same result as before the story, within the window
        Assert.True(readable, $"The added member could not read the group's resources; last answer {(int?)read?.StatusCode}.");
        Assert.True(elapsed <= Eventually.DeliveryWindow,
            $"The member's read succeeded after {elapsed.TotalSeconds:F1} s, more than {Eventually.DeliveryWindow.TotalSeconds} s.");

        var list = await ResourcesResponseAssert.OkJsonAsync(read!);
        Assert.Contains(list.EnumerateArray(), e => ResourcesResponseAssert.GetGuid(e, "id") == schema.Id);
        Assert.True(await ownerClient.GroupCopyHasMemberAsync(group.GroupId, member.UserId),
            "The Resources group copy does not list the added member.");
    }

    // Inside the window — today's answers for a not-yet-known user or group ---------------------------

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task SignUpUser_WhenOwnerAddsByEmailBeforeDelivery_Returns404UserNotFound()
    {
        await using var database = await IsolatedDatabase.CreateAsync(Factory);
        await using var host = database.CreateHost(DeliveryNotStarted);
        var data = new ModuleDataAccess(host.Services);

        // Arrange — an owner and a group in ManagementGroups of the isolated host
        const string email = "a9a_window_member@test.com";
        var ownerId = Guid.CreateVersion7();
        const string ownerEmail = "a9a_window_owner@test.com";
        await data.SeedUserCopyAsync(ownerId, ownerEmail);
        var group = await data.SeedManagementGroupAsync(ownerId, "A9a Window Group");
        var owner = new ResourcesTestClient(Factory, TestTokens.SignedIn(host, ownerId, ownerEmail));

        var signUp = await new UsersTestClient(host).SignUpAsync(email);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");
        Assert.Empty(await data.GetUserCopiesByEmailAsync(email));

        // Act — the owner acts inside the delivery window
        var add = await owner.AddMemberAsync(group.GroupId, email);

        // Assert — today's answer for a not-yet-known user, nothing stored
        await ErrorResponse.AssertAsync(add, HttpStatusCode.NotFound, "user_not_found", $"User with email '{email}' was not found.");
        Assert.Empty(await data.GetManagementGroupMemberIdsAsync(group.GroupId));
    }

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task CreateGroup_WhenOwnerCreatesResourceSchemaBeforeDelivery_Returns400GroupNotFound()
    {
        await using var database = await IsolatedDatabase.CreateAsync(Factory);
        await using var host = database.CreateHost(DeliveryNotStarted);
        var data = new ModuleDataAccess(host.Services);

        // Arrange — the owner creates a group on the isolated host (delivery not started)
        var ownerId = Guid.CreateVersion7();
        const string ownerEmail = "a9b_window_owner@test.com";
        await data.SeedUserCopyAsync(ownerId, ownerEmail);
        var owner = new ResourcesTestClient(Factory, TestTokens.SignedIn(host, ownerId, ownerEmail));
        var groupId = await owner.CreateGroupAndGetIdAsync("A9b Window Group");
        Assert.Null(await data.GetGroupCopyAsync(groupId));

        // Act — the owner acts inside the delivery window
        var create = await owner.CreateResourceSchemaAsync(groupId, "A9b Window Tents");

        // Assert — today's answer for a not-yet-known group
        await ErrorResponse.AssertAsync(create, HttpStatusCode.BadRequest, "resources_domain", "Group not found.");
    }

    [Fact]
    [Trait("AC", "AC-9")]
    public async Task AddMember_WhenMemberReadsBeforeDelivery_Returns403Forbidden()
    {
        await using var database = await IsolatedDatabase.CreateAsync(Factory);
        await using var host = database.CreateHost(DeliveryNotStarted);
        var data = new ModuleDataAccess(host.Services);

        // Arrange — a group in ManagementGroups and its Resources copy on the isolated host
        var ownerId = Guid.CreateVersion7();
        const string ownerEmail = "a9c_window_owner@test.com";
        var memberId = Guid.CreateVersion7();
        const string memberEmail = "a9c_window_member@test.com";
        await data.SeedUserCopyAsync(ownerId, ownerEmail);
        await data.SeedUserCopyAsync(memberId, memberEmail);
        var group = await data.SeedManagementGroupAsync(ownerId, "A9c Window Group");
        await data.SeedGroupCopyAsync(group.GroupId, group.Version, group.State);
        var owner = new ResourcesTestClient(Factory, TestTokens.SignedIn(host, ownerId, ownerEmail));
        var member = new ResourcesTestClient(Factory, TestTokens.SignedIn(host, memberId, memberEmail));

        var add = await owner.AddMemberAsync(group.GroupId, memberEmail);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        // Act — the member acts inside the delivery window
        var read = await member.GetResourceSchemasAsync(group.GroupId);

        // Assert — today's answer for a not-yet-known membership
        await ErrorResponse.AssertAsync(read, HttpStatusCode.Forbidden, "resources_forbidden", GroupForbidden);
        var copy = await data.GetGroupCopyAsync(group.GroupId);
        Assert.NotNull(copy);
        Assert.DoesNotContain(memberId, copy.Data.MemberIds);
    }
}
