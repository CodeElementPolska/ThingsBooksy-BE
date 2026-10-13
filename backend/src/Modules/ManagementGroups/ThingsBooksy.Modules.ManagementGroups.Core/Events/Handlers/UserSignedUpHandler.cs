using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL;
using ThingsBooksy.Modules.ManagementGroups.Core.DAL.ReadModels;
using ThingsBooksy.Shared.Abstractions.Events;
using ThingsBooksy.Shared.Abstractions.Events.Users;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Events.Handlers;

/// <summary>
/// Keeps the user copy (<see cref="UserReadModel"/>) in step with sign-ups. A missing copy is created
/// from the event; an existing one takes the event only when its version is higher (story 017, FR-007).
/// </summary>
internal sealed class UserSignedUpHandler : IEventHandler<UserSignedUp>
{
    private readonly ManagementGroupsDbContext _dbContext;

    public UserSignedUpHandler(ManagementGroupsDbContext dbContext)
        => _dbContext = dbContext;

    public async Task HandleAsync(UserSignedUp @event, CancellationToken cancellationToken = default)
    {
        var copy = await _dbContext.UserCopies.FirstOrDefaultAsync(x => x.Id == @event.UserId, cancellationToken);
        if (copy is null)
        {
            await _dbContext.UserCopies.AddAsync(UserReadModel.Upsert(@event), cancellationToken);
        }
        else
        {
            copy.Apply(@event);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }
}
