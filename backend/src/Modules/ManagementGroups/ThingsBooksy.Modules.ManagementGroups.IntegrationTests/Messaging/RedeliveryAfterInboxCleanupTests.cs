using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-4 (user copy, ASM-7) with the spec edge case "redelivery after the inbox has cleaned up
/// an old processed row" (ASM-17). The inbox no longer recognises the message id, so the sign-up handler
/// runs a second time and meets the copy it created before; the copy must stay as it was.
/// </summary>
public class RedeliveryAfterInboxCleanupTests : IntegrationTestBase
{
    public RedeliveryAfterInboxCleanupTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
    }

    [Fact]
    [Trait("AC", "AC-4")]
    public async Task SignUpUser_WhenSameEventIsRedeliveredAfterInboxCleanup_UserCopyStaysUnchanged()
    {
        // Arrange — the sign-up event is processed once by ManagementGroups and completed
        const string email = "a4_redelivery_after_cleanup@test.com";
        var users = new UsersTestClient(Factory);
        var data = new ModuleDataAccess(Factory.Services);

        var signUp = await users.SignUpAsync(email);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", email);
        var completed = await Eventually.WaitUntilAsync(async () =>
            (await data.GetOutboxAsync(ModuleDataAccess.Users)).Single(o => o.Id == stored.Id).SentAt is not null);
        Assert.True(completed, "The stored sign-up event was not completed after the first delivery.");

        var before = Assert.Single(await data.GetUserCopiesByEmailAsync(email));

        // Arrange — the processed inbox row is gone, as after the periodic inbox cleanup
        var removed = await data.WithContextAsync(ModuleDataAccess.ManagementGroups, db =>
            db.Set<InboxMessage>().Where(x => x.Id == stored.Id && x.ProcessedAt != null).ExecuteDeleteAsync());
        Assert.Equal(1, removed);

        // Act — the same message id is delivered again
        await data.MarkOutboxMessageUncompletedAsync(ModuleDataAccess.Users, stored.Id);

        // Assert — the handler ran again and succeeded on its first attempt
        var inbox = await data.WaitForInboxEntryAsync(
            ModuleDataAccess.ManagementGroups, stored.Id, e => e.ProcessedAt is not null || e.LastError is not null);
        Assert.NotNull(inbox);
        Assert.NotNull(inbox.ProcessedAt);
        Assert.Equal(1, inbox.Attempts);
        Assert.Null(inbox.LastError);
        Assert.Null(inbox.FailedAt);

        // Assert — one copy, exactly as after the first delivery
        var after = Assert.Single(await data.GetUserCopiesAsync());
        Assert.Equal(before, after);
    }
}
