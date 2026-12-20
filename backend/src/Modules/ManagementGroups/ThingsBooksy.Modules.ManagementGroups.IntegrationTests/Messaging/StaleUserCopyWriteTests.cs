using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Shared.Abstractions.Events.Users;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-14 (FR-009, data-model.md "Version is a concurrency token"), the user copy: a writer that
/// read the copy before a newer version was saved fails instead of overwriting it.
/// </summary>
public class StaleUserCopyWriteTests : IntegrationTestBase
{
    public StaleUserCopyWriteTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task SaveUserCopy_WhenNewerVersionWasSavedMeanwhile_FailsAndKeepsNewerVersion()
    {
        // Arrange — the stale writer reads version 1, then another writer saves version 3
        var userId = Guid.CreateVersion7();
        var data = new ModuleDataAccess(Factory.Services);
        await data.SeedUserCopyAsync(userId, "a14_stale_user_v1@test.com");

        using var staleScope = CreateScope();
        var staleDb = staleScope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
        var staleCopy = await staleDb.UserCopies.SingleAsync(x => x.Id == userId);

        using (var newerScope = CreateScope())
        {
            var newerDb = newerScope.ServiceProvider.GetRequiredService<ManagementGroupsDbContext>();
            (await newerDb.UserCopies.SingleAsync(x => x.Id == userId)).Apply(SignedUp(userId, 3));
            await newerDb.SaveChangesAsync();
        }

        // Act — the stale writer applies version 2 to what it read
        staleCopy.Apply(SignedUp(userId, 2));
        var exception = await Record.ExceptionAsync(() => staleDb.SaveChangesAsync());

        // Assert
        Assert.IsType<DbUpdateConcurrencyException>(exception);
        var copy = await data.GetUserCopyAsync(userId);
        Assert.NotNull(copy);
        Assert.Equal(3, copy.Version);
        Assert.Equal("a14_stale_user_v3@test.com", copy.Data.Email);
    }

    private static UserSignedUp SignedUp(Guid userId, long version)
    {
        var email = $"a14_stale_user_v{version}@test.com";
        return new UserSignedUp(userId, email) { Version = version, Data = new UserData(email) };
    }
}
