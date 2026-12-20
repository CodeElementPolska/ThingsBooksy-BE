using System;
using System.Threading;
using System.Threading.Tasks;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Features.RestoreManagementGroup.DataProviders;

internal sealed class RestoreManagementGroupCommandDataProvider : IRestoreManagementGroupCommandDataProvider
{
    private readonly ManagementGroupsDbContext _dbContext;

    public RestoreManagementGroupCommandDataProvider(ManagementGroupsDbContext dbContext)
        => _dbContext = dbContext;

    // Members are loaded for the GroupRestored state.
    public Task<ManagementGroup?> GetGroupWithMembersIgnoringFiltersAsync(Guid groupId, CancellationToken ct)
        => _dbContext.LockGroupWithMembersAsync(groupId, ct, includeDeleted: true);

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
