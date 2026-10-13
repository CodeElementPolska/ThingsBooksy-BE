using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-4 (user copy, ASM-7): the same sign-up event (same message id) that reaches
/// ManagementGroups twice leaves its data exactly as after the first copy — one user copy, unchanged,
/// processed once, with no error and no parked row.
///
/// The second copy is produced by making the already completed stored event uncompleted again
/// (<see cref="ModuleDataAccess.MarkOutboxMessageUncompletedAsync"/>, tasks.md T018), so delivery sends
/// the same message id a second time.
/// </summary>
public class DuplicateDeliveryTests : IntegrationTestBase
{
    public DuplicateDeliveryTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
    }

    [Fact]
    [Trait("AC", "AC-4")]
    public async Task SignUpUser_WhenSameEventIsDeliveredTwice_UserCopyIsAppliedOnce()
    {
        // Arrange — the sign-up event is stored and processed once by ManagementGroups
        const string email = "a4_duplicate_signup@test.com";
        var users = new UsersTestClient(Factory);
        var data = new ModuleDataAccess(Factory.Services);

        var signUp = await users.SignUpAsync(email);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", email);
        var firstInbox = await data.WaitForInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id, e => e.ProcessedAt is not null);
        Assert.True(firstInbox is { ProcessedAt: not null }, $"The first copy was not processed by ManagementGroups. Inbox row: {firstInbox}");
        var completed = await Eventually.WaitUntilAsync(async () =>
            (await data.GetOutboxAsync(ModuleDataAccess.Users)).Single(o => o.Id == stored.Id).SentAt is not null);
        Assert.True(completed, "The stored sign-up event was not completed after ManagementGroups processed it.");

        var copiesBefore = await data.GetUserCopiesByEmailAsync(email);
        var before = Assert.Single(copiesBefore);
        var errorsBefore = Factory.CapturedLogs.AtLevel(LogLevel.Error).Count;

        // Act — the same message id is delivered a second time
        await data.MarkOutboxMessageUncompletedAsync(ModuleDataAccess.Users, stored.Id);

        var redelivered = await Eventually.WaitUntilAsync(async () =>
            (await data.GetOutboxAsync(ModuleDataAccess.Users)).Single(o => o.Id == stored.Id).SentAt is not null);
        Assert.True(redelivered, "The second copy of the sign-up event was never completed.");

        // Assert — the data looks exactly as after the first copy
        var after = Assert.Single(await data.GetUserCopiesByEmailAsync(email));
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.Data, after.Data);
        Assert.Single(await data.GetUserCopiesAsync(), c => c.Id == before.Id);

        // Assert — the effect was applied once: one inbox row, processed by the first copy, no error, not parked
        var inbox = await data.GetInboxAsync(ModuleDataAccess.ManagementGroups);
        var row = Assert.Single(inbox, e => e.Id == stored.Id);
        Assert.Equal(firstInbox!.ProcessedAt, row.ProcessedAt);
        Assert.Null(row.FailedAt);
        Assert.Null(row.LastError);

        Assert.DoesNotContain(Factory.CapturedLogs.AtLevel(LogLevel.Error).Skip(errorsBefore),
            e => e.FullText.Contains(before.Id.ToString(), StringComparison.OrdinalIgnoreCase)
                 || e.FullText.Contains(email, StringComparison.OrdinalIgnoreCase));
    }
}
