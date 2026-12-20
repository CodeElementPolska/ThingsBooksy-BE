using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;

namespace ThingsBooksy.Modules.ManagementGroups.Core.DAL;

internal static class GroupLock
{
    /// <summary>
    /// Loads a group with its members under a row lock held until the command's unit of work commits. The
    /// lock serialises the changes of one group, so each gets its own version and a complete member list
    /// (story 017, FR-008, ASM-14).
    /// </summary>
    internal static async Task<ManagementGroup?> LockGroupWithMembersAsync(
        this ManagementGroupsDbContext dbContext, Guid groupId, CancellationToken ct, bool includeDeleted = false)
    {
        var groups = dbContext.ManagementGroups
            .FromSql($"""SELECT * FROM management_groups."ManagementGroups" WHERE "Id" = {groupId} FOR UPDATE""");
        if (includeDeleted)
        {
            groups = groups.IgnoreQueryFilters();
        }

        var group = await groups.FirstOrDefaultAsync(ct);
        if (group is not null)
        {
            // A separate statement on purpose, not an Include: a statement that waited for the lock still
            // sees the member rows from before the wait.
            await dbContext.Entry(group).Collection(x => x.Members).LoadAsync(ct);
        }

        return group;
    }
}
