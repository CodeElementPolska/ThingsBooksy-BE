using ThingsBooksy.Shared.Abstractions.Messaging;

namespace ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

public record GroupMemberRemoved(Guid GroupId, Guid UserId) : IEvent, IReadModelEvent<GroupState>
{
    public long Version { get; init; }
    public GroupState Data { get; init; } = null!;

    Guid IReadModelEvent<GroupState>.ReadModelId => GroupId;
}
