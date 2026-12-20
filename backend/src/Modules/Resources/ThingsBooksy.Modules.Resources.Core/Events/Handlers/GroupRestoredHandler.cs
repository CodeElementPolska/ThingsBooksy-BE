using System.Threading;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

namespace ThingsBooksy.Modules.Resources.Core.Events.Handlers;

internal sealed class GroupRestoredHandler : IEventHandler<GroupRestored>
{
    private readonly ResourcesDbContext _dbContext;

    public GroupRestoredHandler(ResourcesDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    // Unlocks the group copy; schemas and instances removed by the deletion stay removed (AC-16).
    public async Task HandleAsync(GroupRestored @event, CancellationToken cancellationToken = default)
    {
        await _dbContext.ApplyGroupEventAsync(@event, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
