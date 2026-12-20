using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Clients;
using ThingsBooksy.Shared.Abstractions.Events.ManagementGroups;
using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-17 (FR-015, DEC-16): a stored event that cannot be read (unknown type, damaged payload)
/// or cannot be delivered for a reason outside the receiver's handler is set aside in the producing
/// module — kept with its last error, not retried, logged once as an error — and holds nothing back.
///
/// The bad event is seeded into the ManagementGroups outbox through EF. An unreadable one is older than
/// anything else there, so the worker always reaches it first.
/// </summary>
public class UndeliverableEventTests : IntegrationTestBase
{
    private const string UnknownType = "unknown type";
    private const string DamagedPayload = "damaged payload";

    // Several worker runs (poll interval 1 s): enough to see a retry or a second log entry.
    private static readonly TimeSpan SeveralRuns = TimeSpan.FromSeconds(4);

    private readonly ManagementGroupsUserFactory _users;
    private readonly ManagementGroupsStoredEvents _events;

    public UndeliverableEventTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ManagementGroupsUserFactory(factory);
        _events = new ManagementGroupsStoredEvents(factory);
    }

    [Theory]
    [InlineData(UnknownType)]
    [InlineData(DamagedPayload)]
    [Trait("AC", "AC-17")]
    public async Task DeliverEvent_WhenStoredEventCannotBeRead_IsSetAsideAtOnceKeptAndLoggedOnce(string defect)
    {
        // Arrange
        var unreadable = UnreadableEvent(defect);

        // Act — the worker reaches the event
        await _events.StoreAsync(unreadable);

        // Assert — set aside, with a reason
        var setAside = await _events.WaitUntilSetAsideAsync(unreadable.Id);
        Assert.True(setAside is { FailedAt: not null },
            $"The event with the defect '{defect}' was not set aside. Outbox row: {ManagementGroupsStoredEvents.Describe(setAside)}");
        Assert.False(string.IsNullOrWhiteSpace(setAside!.LastError), "The reason is not kept with the event.");

        // Assert — at once: a retry cannot help, so none is planned and none happens
        Assert.Null(setAside.NextAttemptAt);
        Assert.True(setAside.Attempts <= 1, $"The event was retried. Outbox row: {ManagementGroupsStoredEvents.Describe(setAside)}");
        await Task.Delay(SeveralRuns);
        await AssertUnchangedAsync(setAside);

        // Assert — logged once as an error
        AssertLoggedOnce(unreadable.Id);

        // Assert — still stored after a cleanup that covers its age
        await CleanUpOutboxesAsync();
        await AssertUnchangedAsync(setAside);
    }

    [Theory]
    [InlineData(UnknownType)]
    [InlineData(DamagedPayload)]
    [Trait("AC", "AC-17")]
    public async Task AddMember_WhenEarlierStoredEventCannotBeRead_IsDeliveredToResources(string defect)
    {
        // Arrange — the unreadable event waits in the outbox before the membership event
        var owner = await _users.CreateUserAsync("a17_later_owner@test.com");
        var member = await _users.CreateUserAsync("a17_later_member@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);
        var group = await SeedGroupWithCopyAsync(owner, "A17 Later Event Group");
        await _events.StoreAsync(UnreadableEvent(defect));

        // Act
        var response = await client.AddMemberAsync(group.GroupId, member.Email);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(
            await Eventually.WaitUntilAsync(() => client.ResourcesGroupCopyHasMemberAsync(group.GroupId, member.UserId)),
            $"An earlier event with the defect '{defect}' held back a later event of the same module.");
    }

    [Fact]
    [Trait("AC", "AC-17")]
    public async Task DeliverEvent_WhenReceiverCannotRecordDelivery_IsSetAsideAfterFiveAttemptsAndHoldsNothingBack()
    {
        // Arrange — Resources cannot write its inbox row for this one event, so every delivery of it
        // fails outside the Resources handler
        var owner = await _users.CreateUserAsync("a17_undeliverable_owner@test.com");
        var member = await _users.CreateUserAsync("a17_undeliverable_member@test.com");
        var client = new ManagementGroupsTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);
        var group = await SeedGroupWithCopyAsync(owner, "A17 Undeliverable Group");
        var otherGroup = await SeedGroupWithCopyAsync(owner, "A17 Other Group");

        var undeliverable = _events.Readable(new GroupMemberAdded(group.GroupId, member.UserId)
        {
            Version = group.Version + 1,
            Data = new GroupState(owner.UserId, new[] { member.UserId }, false),
        });
        await using var fault = await ResourcesInboxFault.FailWritesOfAsync(Factory.ConnectionString, undeliverable.Id);

        // Act
        await _events.StoreAsync(undeliverable);
        Assert.True(await Eventually.WaitUntilAsync(fault.WasHitAsync), "Precondition: the event was never offered to Resources.");
        var add = await client.AddMemberAsync(otherGroup.GroupId, member.Email);

        // Assert — a later event is delivered while this one keeps failing
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        Assert.True(
            await Eventually.WaitUntilAsync(() => client.ResourcesGroupCopyHasMemberAsync(otherGroup.GroupId, member.UserId)),
            "An undeliverable event held back a later event of the same module.");

        // Assert — set aside after the attempts and waits of FR-004 (1 + 2 + 4 + 8 s)
        var setAside = await _events.WaitUntilSetAsideAsync(undeliverable.Id, Eventually.ParkingTimeout);
        Assert.True(setAside is { FailedAt: not null },
            $"The undeliverable event was not set aside. Outbox row: {ManagementGroupsStoredEvents.Describe(setAside)}");
        Assert.Equal(5, setAside!.Attempts);
        Assert.True(setAside.FailedAt - undeliverable.CreatedAt >= TimeSpan.FromSeconds(15),
            $"The attempts did not wait 1, 2, 4 and 8 s. Outbox row: {ManagementGroupsStoredEvents.Describe(setAside)}");
        Assert.Contains(ResourcesInboxFault.FailureMessage, setAside.LastError ?? string.Empty);

        // Assert — never tried again, also when the delivery would now succeed
        await fault.DisposeAsync();
        await Task.Delay(SeveralRuns);
        await AssertUnchangedAsync(setAside);
        Assert.Null(await data.GetInboxEntryAsync(ModuleDataAccess.Resources, undeliverable.Id));
        Assert.Equal(group.Version, (await client.GetResourcesGroupCopyAsync(group.GroupId))!.Version);

        // Assert — logged once as an error, not once per attempt
        AssertLoggedOnce(undeliverable.Id);
    }

    // helpers ------------------------------------------------------------------------------------------

    private static OutboxMessage UnreadableEvent(string defect)
    {
        var createdAt = DateTime.UtcNow.AddMinutes(-1);
        return defect switch
        {
            UnknownType => ManagementGroupsStoredEvents.Row(
                "group_renamed", "ThingsBooksy.Unknown.GroupRenamed, ThingsBooksy.Unknown", "{}", createdAt),
            DamagedPayload => ManagementGroupsStoredEvents.Row(
                "group_member_added", typeof(GroupMemberAdded).AssemblyQualifiedName!, "{ \"groupId\": ", createdAt),
            _ => throw new ArgumentOutOfRangeException(nameof(defect), defect, null),
        };
    }

    private async Task<SeededManagementGroup> SeedGroupWithCopyAsync(AuthenticatedUser owner, string name)
    {
        var data = new ModuleDataAccess(Factory.Services);
        var group = await data.SeedManagementGroupAsync(owner.UserId, name);
        await data.SeedGroupCopyAsync(group.GroupId, group.Version, group.State);
        return group;
    }

    private async Task AssertUnchangedAsync(OutboxMessage setAside)
    {
        var later = await _events.GetFromDbAsync(setAside.Id);
        Assert.True(later is not null, "The event that was set aside is no longer stored.");
        Assert.Equal(setAside.FailedAt, later!.FailedAt);
        Assert.Equal(setAside.Attempts, later.Attempts);
        Assert.Equal(setAside.LastError, later.LastError);
    }

    /// <summary>Exactly one Error entry names the event by its message id, the one identity an unreadable event has.</summary>
    private void AssertLoggedOnce(Guid messageId)
        => Assert.Single(Factory.CapturedLogs.AtLevel(LogLevel.Error),
            e => e.FullText.Contains(messageId.ToString(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Runs the outbox cleanup of every module for everything stored so far.</summary>
    private async Task CleanUpOutboxesAsync()
    {
        using var scope = CreateScope();
        foreach (var outbox in scope.ServiceProvider.GetServices<IOutbox>())
            await outbox.CleanupAsync(DateTime.UtcNow);
    }
}
