using ThingsBooksy.Shared.Abstractions.Messaging;

namespace ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

public record GroupDeleted(Guid GroupId) : IEvent, IReadModelEvent<GroupState>
{
    public long Version { get; init; }
    public GroupState Data { get; init; } = null!;

    Guid IReadModelEvent<GroupState>.ReadModelId => GroupId;
}
