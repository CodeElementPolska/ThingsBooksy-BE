using System.Threading;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

namespace ThingsBooksy.Modules.Resources.Core.Events.Handlers;

internal sealed class GroupMemberRemovedHandler : IEventHandler<GroupMemberRemoved>
{
    private readonly ResourcesDbContext _dbContext;

    public GroupMemberRemovedHandler(ResourcesDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    // The removed member's schemas and instances are kept (AC-13); only the group copy changes.
    public async Task HandleAsync(GroupMemberRemoved @event, CancellationToken cancellationToken = default)
    {
        await _dbContext.ApplyGroupEventAsync(@event, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
