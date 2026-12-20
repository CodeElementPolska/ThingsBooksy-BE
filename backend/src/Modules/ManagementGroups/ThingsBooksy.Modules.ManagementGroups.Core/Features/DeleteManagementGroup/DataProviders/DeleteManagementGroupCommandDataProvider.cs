using System;
using System.Threading;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Features.DeleteManagementGroup.DataProviders;

internal sealed class DeleteManagementGroupCommandDataProvider : IDeleteManagementGroupCommandDataProvider
{
    private readonly ManagementGroupsDbContext _dbContext;

    public DeleteManagementGroupCommandDataProvider(ManagementGroupsDbContext dbContext)
        => _dbContext = dbContext;

    // Members are loaded for the GroupDeleted state.
    public Task<ManagementGroup?> GetGroupWithMembersAsync(Guid groupId, CancellationToken ct)
        => _dbContext.LockGroupWithMembersAsync(groupId, ct);

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
