using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Abstractions.Messaging;
using ThingsBooksy.Shared.Infrastructure.ReadModels;

namespace ThingsBooksy.Modules.Resources.Core.DAL.ReadModels;

/// <summary>
/// Local copy of a management group owned by the ManagementGroups module, stored in
/// <c>resources.group_copies</c> with <see cref="GroupState"/> as one jsonb column. It is fed by
/// <see cref="GroupCreated"/>, <see cref="GroupMemberAdded"/>, <see cref="GroupMemberRemoved"/> and
/// <see cref="GroupDeleted"/>. It lives in this namespace while the old <c>Core.ReadModels.GroupReadModel</c>
/// and <c>GroupMemberReadModel</c> still exist (story 017, removed in T034).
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
}
