using System;
using System.Linq;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure.ReadModels;

namespace ThingsBooksy.Modules.Resources.Core.DAL.ReadModels;

/// <summary>
/// Local copy of a management group owned by the ManagementGroups module, stored in
/// <c>resources.group_copies</c> with <see cref="GroupState"/> as one jsonb column. It is fed by
/// <see cref="GroupCreated"/>, <see cref="GroupMemberAdded"/>, <see cref="GroupMemberRemoved"/>,
/// <see cref="GroupDeleted"/> and <see cref="GroupRestored"/>; the event with the highest version wins
/// (story 017, FR-009).
/// </summary>
internal sealed class GroupReadModel : ReadModel<GroupState>
{
    private GroupReadModel() { }

    internal static GroupReadModel Upsert(IReadModelEvent<GroupState> @event)
        => new()
        {
            Id = @event.ReadModelId,
            Version = @event.Version,
            Data = @event.Data
        };

    // A copy marked deleted grants nothing, exactly like a missing copy (story 017, FR-010, ASM-13).
    internal bool IsOwner(Guid userId)
        => !Data.Deleted && Data.OwnerId == userId;

    internal bool IsMember(Guid userId)
        => !Data.Deleted && Data.MemberIds.Contains(userId);
}
