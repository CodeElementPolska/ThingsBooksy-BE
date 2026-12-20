using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using ThingsBooksy.Modules.Resources.Core.DAL;
using ThingsBooksy.Modules.Resources.Core.DAL.ReadModels;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Abstractions.Messaging;

namespace ThingsBooksy.Modules.Resources.Core.Events.Handlers;

/// <summary>
/// The one apply path of the five group events (story 017, FR-009): a missing group copy is created from
/// the event; an existing one takes the event's version and state only when that version is higher, so a
/// late or repeated event changes nothing. The caller saves.
/// </summary>
internal static class GroupCopyUpdates
{
    /// <returns>True when the event was taken, false when the copy already has the same or a newer version.</returns>
    internal static async Task<bool> ApplyGroupEventAsync(
        this ResourcesDbContext dbContext,
        IReadModelEvent<GroupState> @event,
        CancellationToken cancellationToken)
    {
        var copy = await dbContext.GroupCopies.FirstOrDefaultAsync(x => x.Id == @event.ReadModelId, cancellationToken);
        if (copy is null)
        {
            await dbContext.GroupCopies.AddAsync(GroupReadModel.Upsert(@event), cancellationToken);
            return true;
        }

        return copy.Apply(@event);
    }
}
