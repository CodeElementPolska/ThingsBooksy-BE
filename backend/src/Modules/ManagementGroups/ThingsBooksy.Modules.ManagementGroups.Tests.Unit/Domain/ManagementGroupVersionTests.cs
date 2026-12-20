using ThingsBooksy.Modules.ManagementGroups.Core.Domain;
using ThingsBooksy.Modules.ManagementGroups.Core.Features.AddGroupMember;
using ThingsBooksy.Modules.ManagementGroups.Core.Features.CreateManagementGroup;

namespace ThingsBooksy.Modules.ManagementGroups.Tests.Unit.Domain;

/// <summary>
/// Story 017, FR-008: create sets version 1; add member, remove member, delete and restore raise it by one;
/// the group state carries the owner apart from the non-owner members.
/// </summary>
public class ManagementGroupVersionTests
{
    private static readonly DateTime Now = new(2026, 10, 9, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("AC", "AC-14")]
    public void Create_NewGroup_HasVersionOneAndStateWithoutMembers()
    {
        var ownerId = Guid.CreateVersion7();

        var group = CreateGroup(ownerId);

        Assert.Equal(1, group.Version);
        var state = group.ToState();
        Assert.Equal(ownerId, state.OwnerId);
        Assert.Empty(state.MemberIds);
        Assert.False(state.Deleted);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public void AddMember_ToGroup_RaisesVersionAndAddsMemberToState()
    {
        var group = CreateGroup(Guid.CreateVersion7());
        var userId = Guid.CreateVersion7();

        group.AddMember(Member(group, userId));

        Assert.Equal(2, group.Version);
        Assert.Equal(new[] { userId }, group.ToState().MemberIds);
    }

    [Fact]
    [Trait("AC", "AC-15")]
    public void RemoveMember_FromGroup_RaisesVersionAndRemovesMemberFromState()
    {
        var group = CreateGroup(Guid.CreateVersion7());
        var member = Member(group, Guid.CreateVersion7());
        group.AddMember(member);

        group.RemoveMember(member);

        Assert.Equal(3, group.Version);
        Assert.Empty(group.ToState().MemberIds);
    }

    [Fact]
    [Trait("AC", "AC-14")]
    public void Delete_Group_RaisesVersionAndMarksStateDeleted()
    {
        var group = CreateGroup(Guid.CreateVersion7());

        group.Delete(Now);

        Assert.Equal(2, group.Version);
        Assert.True(group.ToState().Deleted);
    }

    [Fact]
    [Trait("AC", "AC-16")]
    public void Restore_DeletedGroup_RaisesVersionAndMarksStateNotDeleted()
    {
        var group = CreateGroup(Guid.CreateVersion7());
        group.Delete(Now);

        group.Restore(Now);

        Assert.Equal(3, group.Version);
        Assert.False(group.ToState().Deleted);
    }

    private static ManagementGroup CreateGroup(Guid ownerId)
        => ManagementGroup.Create(new CreateManagementGroupCommand("Group", null, ownerId), Now);

    private static GroupMember Member(ManagementGroup group, Guid userId)
        => GroupMember.Create(new AddGroupMemberCommand(group.Id, "member@test.com", group.OwnerId), userId, Now);
}
