using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-14 (FR-009: two writers of the same copy must not overwrite a newer version with an older
/// one; data-model.md: Version is a concurrency token), the Resources group copy. The second writer stands
/// for a second instance of the application on the same database.
/// </summary>
[Collection("IntegrationTestCollection")]
public class StaleGroupCopyWriteTests : IntegrationTestBase
{
    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;

    public StaleGroupCopyWriteTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task SaveGroupCopy_WhenNewerVersionWasSavedMeanwhile_FailsAndKeepsNewerVersion()
    {
        // Arrange — the stale writer reads version 1, then another writer saves version 3
        var ownerId = Guid.CreateVersion7();
        var personId = Guid.CreateVersion7();
        var group = await _groups.CreateGroupReadModelAsync(ownerId);

        using var staleScope = CreateScope();
        var staleDb = staleScope.ServiceProvider.GetRequiredService<ResourcesDbContext>();
        var staleCopy = await staleDb.GroupCopies.SingleAsync(x => x.Id == group.Id);

        using (var newerScope = CreateScope())
        {
            var newerDb = newerScope.ServiceProvider.GetRequiredService<ResourcesDbContext>();
            (await newerDb.GroupCopies.SingleAsync(x => x.Id == group.Id)).Apply(Removed(group.Id, ownerId, personId, version: 3));
            await newerDb.SaveChangesAsync();
        }

        // Act — the stale writer applies version 2 to what it read
        staleCopy.Apply(Added(group.Id, ownerId, personId, version: 2));
        var exception = await Record.ExceptionAsync(() => staleDb.SaveChangesAsync());

        // Assert
        Assert.IsType<DbUpdateConcurrencyException>(exception);
        var copy = await new ModuleDataAccess(Factory.Services).GetGroupCopyAsync(group.Id);
        Assert.NotNull(copy);
        Assert.Equal(3, copy.Version);
        Assert.Empty(copy.Data.MemberIds);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public async Task DeliverMemberAdded_WhileAnotherWriterSavesLaterRemoval_PersonStaysWithoutAccess()
    {
        // Arrange — the copy is at version 1; another writer has saved the removal (version 3) but not
        // committed it yet, so the delivery of "added" (version 2) reads version 1 and waits on the row
        var owner = await _users.CreateUserAsync("a14_race_owner@test.com");
        var person = await _users.CreateUserAsync("a14_race_person@test.com");
        var personClient = new ResourcesTestClient(Factory, person);
        var data = new ModuleDataAccess(Factory.Services);
        var group = await _groups.CreateGroupReadModelAsync(owner.UserId);

        using var otherScope = CreateScope();
        var otherDb = otherScope.ServiceProvider.GetRequiredService<ResourcesDbContext>();
        await using var transaction = await otherDb.Database.BeginTransactionAsync();
        (await otherDb.GroupCopies.SingleAsync(x => x.Id == group.Id)).Apply(Removed(group.Id, owner.UserId, person.UserId, version: 3));
        await otherDb.SaveChangesAsync();

        // Act — the earlier change is delivered, and the other writer commits while it is being applied
        var addedId = await new ResourcesIncomingEvents(Factory).StoreAsync(
            Added(group.Id, owner.UserId, person.UserId, version: 2));
        Assert.True(await BlockedStatements.WaitForAsync(Factory.ConnectionString, 1),
            "Precondition: the delivery never waited for the other writer.");
        await transaction.CommitAsync();

        // Assert — the late event is processed and the newer state stays
        var inbox = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, addedId, e => e.ProcessedAt is not null);
        Assert.True(inbox is { ProcessedAt: not null }, $"The late event was not processed. Inbox row: {inbox}");
        var copy = await data.GetGroupCopyAsync(group.Id);
        Assert.NotNull(copy);
        Assert.True(copy.Version == 3, $"Version {copy.Version} overwrote the newer version 3 of the group copy.");
        Assert.Empty(copy.Data.MemberIds);
        await ErrorResponse.AssertAsync(await personClient.GetResourceSchemasAsync(group.Id),
            HttpStatusCode.Forbidden, "resources_forbidden", "Access to this group is forbidden.");
    }

    private static GroupMemberAdded Added(Guid groupId, Guid ownerId, Guid personId, long version)
        => new(groupId, personId) { Version = version, Data = new GroupState(ownerId, new[] { personId }, false) };

    private static GroupMemberRemoved Removed(Guid groupId, Guid ownerId, Guid personId, long version)
        => new(groupId, personId) { Version = version, Data = new GroupState(ownerId, Array.Empty<Guid>(), false) };
}
