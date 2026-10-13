using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Modules.Resources.Core.DAL.ReadModels;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Clients;

/// <summary>
/// Inserts the Resources group copy directly into the resources schema.
///
/// Story 017 (FR-007, DEC-5, ASM-19): the copy is one <c>ReadModel&lt;GroupState&gt;</c> per group —
/// Id = group id, Version = the group's version in ManagementGroups, Data = { OwnerId, MemberIds, Deleted }
/// — created through its <c>Upsert(IReadModelEvent&lt;GroupState&gt;)</c> factory. Membership lives in
/// <c>MemberIds</c>; there is no separate membership copy any more.
///
/// Use this factory as test precondition for /resources tests. Bypasses the ManagementGroups event
/// pipeline so tests do not depend on asynchronous delivery.
/// </summary>
public sealed class ResourcesGroupReadModelFactory
{
    private readonly ThingsBooksyWebAppFactory _factory;

    public ResourcesGroupReadModelFactory(ThingsBooksyWebAppFactory factory)
    {
        _factory = factory;
    }

    /// <summary>A copy of a new group owned by <paramref name="ownerId"/>, with no members, version 1.</summary>
    internal Task<GroupReadModel> CreateGroupReadModelAsync(Guid ownerId)
        => CreateGroupCopyAsync(Guid.CreateVersion7(), ownerId, Array.Empty<Guid>(), version: 1);

    /// <summary>A copy of group <paramref name="groupId"/> with exactly this state and version.</summary>
    internal async Task<GroupReadModel> CreateGroupCopyAsync(
        Guid groupId,
        Guid ownerId,
        IReadOnlyList<Guid> memberIds,
        long version,
        bool deleted = false)
    {
        var state = new GroupState(ownerId, memberIds.ToList(), deleted);
        var copy = GroupReadModel.Upsert(new GroupCreated(groupId, ownerId) { Version = version, Data = state });

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResourcesDbContext>();
        db.GroupCopies.Add(copy);
        await db.SaveChangesAsync();

        return copy;
    }

    /// <summary>
    /// Story 017 arrange for event-driven tests: the group in ManagementGroups (group + member rows,
    /// through that module's own DbContext and domain factories, <see cref="ModuleDataAccess"/>) and its
    /// Resources copy with the same version and state — as if every earlier event had been delivered.
    /// </summary>
    internal async Task<SeededManagementGroup> CreateGroupWithCopyAsync(
        AuthenticatedUser owner, string name, params AuthenticatedUser[] members)
    {
        var data = new ModuleDataAccess(_factory.Services);
        var group = await data.SeedManagementGroupAsync(
            owner.UserId, name, members.Select(m => (m.UserId, m.Email)).ToArray());
        await CreateGroupCopyAsync(group.GroupId, owner.UserId, group.MemberIds, group.Version);
        return group;
    }

    /// <summary>
    /// Adds <paramref name="userId"/> to the members of an existing copy, as a GroupMemberAdded with the
    /// next version would (the copy is replaced by one carrying the new state).
    /// </summary>
    internal async Task AddGroupMemberAsync(Guid groupId, Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ResourcesDbContext>();

        var current = await db.GroupCopies.AsNoTracking().SingleAsync(x => x.Id == groupId);
        var members = current.Data.MemberIds.Append(userId).Distinct().ToList();
        var next = GroupReadModel.Upsert(new GroupMemberAdded(groupId, userId)
        {
            Version = current.Version + 1,
            Data = new GroupState(current.Data.OwnerId, members, current.Data.Deleted),
        });

        await db.GroupCopies.Where(x => x.Id == groupId).ExecuteDeleteAsync();
        db.GroupCopies.Add(next);
        await db.SaveChangesAsync();
    }
}
