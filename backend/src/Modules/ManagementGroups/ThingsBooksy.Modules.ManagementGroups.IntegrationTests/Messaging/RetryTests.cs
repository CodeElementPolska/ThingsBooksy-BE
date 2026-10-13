using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-3 (sign-up event, user copy): a UserSignedUp whose handling in ManagementGroups fails on
/// the first attempt (its user-copy write fails once, <see cref="DbWriteFault"/> times = 1) is retried,
/// and ManagementGroups applies the change exactly as if the first attempt had succeeded: one user copy
/// with the event's content, and the user can be added to a group by e-mail.
/// </summary>
public class RetryTests : IntegrationTestBase
{
    private readonly ManagementGroupsUserFactory _users;

    public RetryTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-3")]
    public async Task SignUpUser_WhenUserCopyHandlingFailsOnFirstAttempt_AppliesUserCopyAfterRetryAsIfFirstAttemptSucceeded()
    {
        // Arrange
        const string email = "a3_retry_signup@test.com";
        var owner = await _users.CreateUserAsync("a3_retry_signup_owner@test.com");
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, "A3 Retry Signup Group");
        var groups = new ManagementGroupsTestClient(Factory, owner);

        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "management_groups", new[] { email }, times: 1);

        // Act
        var signUp = await new UsersTestClient(Factory).SignUpAsync(email);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

        // Assert — the event was retried and is processed after 2 attempts
        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", email);
        var inbox = await data.WaitForInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id, e => e.ProcessedAt is not null);
        Assert.True(inbox is { ProcessedAt: not null }, $"ManagementGroups never processed the retried event. Inbox row: {inbox}");
        Assert.Equal(2, inbox!.Attempts);
        Assert.Null(inbox.FailedAt);
        Assert.True(await fault.MatchedWritesAsync() >= 2, "The first attempt was not made to fail or no retry wrote the change.");

        // Assert — the user copy is what a single successful delivery gives (Version 1, Data { Email })
        var copy = Assert.Single(await data.GetUserCopiesByEmailAsync(email));
        Assert.Equal(1, copy.Version);
        Assert.Equal(email, copy.Data.Email, ignoreCase: true);

        // Assert — the change is visible: the owner adds the user by e-mail
        var add = await groups.AddMemberAsync(group.GroupId, email);
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        Assert.Equal(new[] { copy.Id }, (await data.GetManagementGroupMemberIdsAsync(group.GroupId)).ToArray());
    }
}
