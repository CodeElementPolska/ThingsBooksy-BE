using System.Threading;
using System.Threading.Tasks;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

namespace ThingsBooksy.Modules.Resources.Core.Events.Handlers;

internal sealed class GroupMemberAddedHandler : IEventHandler<GroupMemberAdded>
{
    private readonly ResourcesDbContext _dbContext;

    public GroupMemberAddedHandler(ResourcesDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task HandleAsync(GroupMemberAdded @event, CancellationToken cancellationToken = default)
    {
        await _dbContext.ApplyGroupEventAsync(@event, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
