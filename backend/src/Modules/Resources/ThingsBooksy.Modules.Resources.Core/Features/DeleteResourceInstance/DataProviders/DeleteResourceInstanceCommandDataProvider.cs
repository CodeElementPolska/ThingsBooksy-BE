using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Modules.Resources.Core.Domain;

namespace ThingsBooksy.Modules.Resources.Core.Features.DeleteResourceInstance;

internal sealed class DeleteResourceInstanceCommandDataProvider : IDeleteResourceInstanceCommandDataProvider
{
    private readonly ResourcesDbContext _dbContext;

    public DeleteResourceInstanceCommandDataProvider(ResourcesDbContext dbContext)
        => _dbContext = dbContext;

    public Task<ResourceInstance?> GetInstanceAsync(Guid instanceId, CancellationToken ct)
        => _dbContext.ResourceInstances.FirstOrDefaultAsync(x => x.Id == instanceId, ct);

    // Owner status comes from the group copy, loaded by its key (story 017, FR-010).
    public async Task<bool> IsOwnerAsync(Guid groupId, Guid userId, CancellationToken ct)
    {
        var group = await _dbContext.GroupCopies.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId, ct);
        return group is not null && group.IsOwner(userId);
    }

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
