using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Features.RemoveGroupMember.DataProviders;

internal sealed class RemoveGroupMemberCommandDataProvider : IRemoveGroupMemberCommandDataProvider
{
    private readonly ManagementGroupsDbContext _dbContext;

    public RemoveGroupMemberCommandDataProvider(ManagementGroupsDbContext dbContext)
        => _dbContext = dbContext;

    // The row lock serialises membership changes of one group, so each change gets its own version
    // (story 017, ASM-14). It is held until the command's unit of work commits.
    public Task<ManagementGroup?> GetGroupWithMembersAsync(Guid groupId, CancellationToken ct)
        => _dbContext.ManagementGroups
            .FromSql($"""SELECT * FROM management_groups."ManagementGroups" WHERE "Id" = {groupId} FOR UPDATE""")
            .Include(x => x.Members)
            .FirstOrDefaultAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
