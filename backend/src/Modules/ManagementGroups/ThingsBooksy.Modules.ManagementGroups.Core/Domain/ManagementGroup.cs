using System;
using System.Collections.Generic;
using System.Linq;
using ThingsBooksy.Modules.ManagementGroups.Core.Features.CreateManagementGroup;
using ThingsBooksy.Modules.ManagementGroups.Core.Features.UpdateManagementGroup;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;

namespace ThingsBooksy.Modules.ManagementGroups.Core.Domain;

internal class ManagementGroup
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Description { get; private set; }
    public Guid OwnerId { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    /// <summary>
    /// Raised by one on create, member add, member remove, delete and restore; carried by every group event
    /// so receiving copies apply only newer states (story 017, FR-008).
    /// </summary>
    public long Version { get; private set; }

    public bool IsDeleted => DeletedAt.HasValue;

    private ManagementGroup() { }

    public static ManagementGroup Create(CreateManagementGroupCommand command, DateTime now)
        => new()
        {
            Id = Guid.CreateVersion7(),
            Name = command.Name,
            Description = command.Description,
            OwnerId = command.OwnerId,
            CreatedAt = now,
            UpdatedAt = now,
            Version = 1
        };

    public void Update(UpdateManagementGroupCommand command, DateTime now)
    {
        Name = command.Name;
        Description = command.Description;
        UpdatedAt = now;
    }

    public void AddMember(GroupMember member)
    {
        Members.Add(member);
        Version++;
    }

    public void RemoveMember(GroupMember member)
    {
        Members.Remove(member);
        Version++;
    }

    public void Delete(DateTime now)
    {
        DeletedAt = now;
        UpdatedAt = now;
        Version++;
    }

    public void Restore(DateTime now)
    {
        DeletedAt = null;
        UpdatedAt = now;
        Version++;
    }

    /// <summary>The group's state as carried by group events: the owner and the non-owner members.</summary>
    public GroupState ToState()
        => new(OwnerId, Members.Select(x => x.UserId).ToList(), IsDeleted);

    public ICollection<GroupMember> Members { get; private set; } = new List<GroupMember>();
}
