using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL.ReadModels;
using ThingsBooksy.Modules.ManagementGroups.Core.Domain;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Features.AddGroupMember.DataProviders;

internal sealed class AddGroupMemberCommandDataProvider : IAddGroupMemberCommandDataProvider
{
    private readonly ManagementGroupsDbContext _dbContext;

    public AddGroupMemberCommandDataProvider(ManagementGroupsDbContext dbContext)
        => _dbContext = dbContext;

    public Task<ManagementGroup?> GetGroupWithMembersAsync(Guid groupId, CancellationToken ct)
        => _dbContext.LockGroupWithMembersAsync(groupId, ct);

    // lower(...) matches the unique expression index on the e-mail inside the jsonb Data column.
    public Task<UserReadModel?> GetUserByEmailAsync(string email, CancellationToken ct)
        => _dbContext.UserCopies.FirstOrDefaultAsync(x => x.Data.Email.ToLower() == email, ct);

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
