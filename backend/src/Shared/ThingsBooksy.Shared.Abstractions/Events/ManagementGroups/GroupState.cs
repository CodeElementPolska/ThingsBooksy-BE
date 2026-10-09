namespace ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

/// <summary>
/// State of a management group after a change. <see cref="MemberIds"/> holds the non-owner members only;
/// the owner is <see cref="OwnerId"/>.
/// </summary>
public record GroupState(Guid OwnerId, IReadOnlyList<Guid> MemberIds, bool Deleted);
