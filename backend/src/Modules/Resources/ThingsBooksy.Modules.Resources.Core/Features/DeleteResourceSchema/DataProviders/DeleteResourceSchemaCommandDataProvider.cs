using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Modules.Resources.Core.DAL.ReadModels;
using ThingsBooksy.Modules.Resources.Core.Domain;

namespace ThingsBooksy.Modules.Resources.Core.Features.DeleteResourceSchema;

internal sealed class DeleteResourceSchemaCommandDataProvider : IDeleteResourceSchemaCommandDataProvider
{
    private readonly ResourcesDbContext _dbContext;

    public DeleteResourceSchemaCommandDataProvider(ResourcesDbContext dbContext)
        => _dbContext = dbContext;

    public Task<ResourceSchema?> GetResourceSchemaAsync(Guid typeId, CancellationToken ct)
        => _dbContext.ResourceSchemas.FirstOrDefaultAsync(t => t.Id == typeId, ct);

    // The copy is loaded by its key; a copy marked deleted is returned as missing (story 017, ASM-13).
    public async Task<GroupReadModel?> GetGroupAsync(Guid groupId, CancellationToken ct)
    {
        var group = await _dbContext.GroupCopies.AsNoTracking().FirstOrDefaultAsync(g => g.Id == groupId, ct);
        return group is { Data.Deleted: false } ? group : null;
    }

    public Task SoftDeleteInstancesAsync(Guid typeId, DateTime now, CancellationToken ct)
        => _dbContext.ResourceInstances
            .IgnoreQueryFilters()
            .Where(i => i.ResourceSchemaId == typeId && i.DeletedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.DeletedAt, now)
                .SetProperty(x => x.UpdatedAt, now),
                ct);

    public Task SaveChangesAsync(CancellationToken ct)
        => _dbContext.SaveChangesAsync(ct);
}
