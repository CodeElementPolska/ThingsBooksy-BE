using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Features.DeleteManagementGroup.DataProviders;

internal sealed class DeleteManagementGroupCommandDataProvider : IDeleteManagementGroupCommandDataProvider
{
    private readonly ManagementGroupsDbContext _dbContext;

    public DeleteManagementGroupCommandDataProvider(ManagementGroupsDbContext dbContext)
        => _dbContext = dbContext;

    // The row lock serialises the delete with membership changes of the same group, so each change gets
    // its own version (story 017, ASM-14). Members are loaded for the GroupDeleted state.
    public Task<ManagementGroup?> GetGroupWithMembersAsync(Guid groupId, CancellationToken ct)
        => _dbContext.ManagementGroups
            .FromSql($"""SELECT * FROM management_groups."ManagementGroups" WHERE "Id" = {groupId} FOR UPDATE""")
            .Include(x => x.Members)
            .FirstOrDefaultAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
