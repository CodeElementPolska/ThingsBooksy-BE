using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

namespace ThingsBooksy.Modules.Resources.Core.Events.Handlers;

internal sealed class GroupDeletedHandler : IEventHandler<GroupDeleted>
{
    private readonly ResourcesDbContext _dbContext;

    public GroupDeletedHandler(ResourcesDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task HandleAsync(GroupDeleted @event, CancellationToken cancellationToken = default)
    {
        // The group copy is kept and marked deleted (Data.Deleted = true, higher version), so a late
        // "group created" or membership event never makes the group usable again (story 017, AC-14).
        // A deletion that is not newer than the copy removes nothing (AC-16).
        if (!await _dbContext.ApplyGroupEventAsync(@event, cancellationToken))
        {
            return;
        }

        // Saved before the cascade, so a lost race on the copy fails before anything is removed.
        await _dbContext.SaveChangesAsync(cancellationToken);

        var now = DateTime.UtcNow;

        // Soft-delete all resource instances for the group (idempotent — zero rows matched is a no-op)
        await _dbContext.ResourceInstances
            .IgnoreQueryFilters()
            .Where(x => x.GroupId == @event.GroupId && x.DeletedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.DeletedAt, now)
                .SetProperty(x => x.UpdatedAt, now),
                cancellationToken);

        // Hard-delete all resource schemas for the group — DB cascade removes ResourcePropertyDefinitions
        await _dbContext.ResourceSchemas
            .IgnoreQueryFilters()
            .Where(x => x.GroupId == @event.GroupId)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
