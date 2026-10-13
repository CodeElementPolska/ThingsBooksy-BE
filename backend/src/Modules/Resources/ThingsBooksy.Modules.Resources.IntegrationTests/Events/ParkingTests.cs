using System;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Modules.Resources.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.Resources.IntegrationTests.Events;

/// <summary>
/// Story 017, AC-5 and AC-6 (membership event): a GroupMemberRemoved whose handling in Resources fails
/// on every attempt (its write in the resources schema fails, <see cref="DbWriteFault"/>) is attempted
/// 5 times (waits 1, 2, 4, 8 s), then marked as failed — kept, neither deleted nor retried — and exactly
/// one Error log entry names the event type, the receiving module, the reason of the last failure, the
/// group id and the user id.
/// </summary>
[Collection("IntegrationTestCollection")]
public class ParkingTests : IntegrationTestBase
{
    private const int MaxAttempts = 5;

    private readonly ResourcesUserFactory _users;
    private readonly ResourcesGroupReadModelFactory _groups;

    public ParkingTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
        _users = new ResourcesUserFactory(factory);
        _groups = new ResourcesGroupReadModelFactory(factory);
    }

    [Fact]
    [Trait("AC", "AC-5")]
    [Trait("AC", "AC-6")]
    public async Task RemoveMember_WhenResourcesHandlingFailsEveryAttempt_ParksEventAfterFiveAttemptsAndLogsOneError()
    {
        // Arrange — a group with one member in ManagementGroups and its Resources copy at the same version
        var owner = await _users.CreateUserAsync("a5_parking_owner@test.com");
        var member = await _users.CreateUserAsync("a5_parking_member@test.com");
        var group = await _groups.CreateGroupWithCopyAsync(owner, "A5 Parking Group", member);
        var client = new ResourcesTestClient(Factory, owner);
        var data = new ModuleDataAccess(Factory.Services);

        // Every Resources write that concerns this group fails
        await using var fault = await DbWriteFault.FailWritesAsync(
            Factory.ConnectionString, "resources", new[] { group.GroupId.ToString() });

        // Act
        var remove = await client.RemoveMemberAsync(group.GroupId, member.UserId);
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        // Assert — AC-5: marked as failed after 5 attempts, with the reason of the last failure
        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.ManagementGroups, "GroupMemberRemoved",
            group.GroupId.ToString(), member.UserId.ToString());
        var parked = await data.WaitForInboxEntryAsync(ModuleDataAccess.Resources, stored.Id,
            e => e.FailedAt is not null, Eventually.ParkingTimeout);
        Assert.True(parked is { FailedAt: not null }, $"The event was not marked as failed. Inbox row: {parked}");
        Assert.Equal(MaxAttempts, parked!.Attempts);
        Assert.Null(parked.ProcessedAt);
        Assert.False(string.IsNullOrWhiteSpace(parked.LastError), "The reason of the last failure is not kept.");
        Assert.Contains(DbWriteFault.FailureMessage, parked.LastError!, StringComparison.OrdinalIgnoreCase);

        // Assert — AC-5: neither retried nor deleted afterwards
        await Task.Delay(TimeSpan.FromSeconds(10));
        var later = await data.GetInboxEntryAsync(ModuleDataAccess.Resources, stored.Id);
        Assert.NotNull(later);
        Assert.Equal(MaxAttempts, later.Attempts);
        Assert.Equal(parked.FailedAt, later.FailedAt);
        Assert.Null(later.ProcessedAt);
        Assert.Equal(MaxAttempts, await fault.MatchedWritesAsync());
        Assert.Contains(await data.GetOutboxAsync(ModuleDataAccess.ManagementGroups), o => o.Id == stored.Id);

        // The change never landed: the copy is as before the removal (the accepted residual risk, AC-11)
        var copy = await client.GetGroupCopyFromDbAsync(group.GroupId);
        Assert.NotNull(copy);
        Assert.Equal(group.Version, copy.Version);
        Assert.Contains(member.UserId, copy.Data.MemberIds);

        // Assert — AC-6: exactly one Error entry with event type, receiving module, reason, group id and user id
        var entry = Assert.Single(Factory.CapturedLogs.AtLevel(LogLevel.Error),
            e => e.FullText.Contains(group.GroupId.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(member.UserId.ToString(), entry.FullText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(parked.LastError!, entry.FullText);

        // Event type and receiving module are named by the entry itself (message or structured
        // properties), not only inside the failure reason, the exception or the logger category.
        var named = Normalize(NamedText(entry, parked.LastError!));
        Assert.Contains("groupmemberremoved", named);
        Assert.Contains("resources", named);
    }

    private static string NamedText(ThingsBooksy.Shared.IntegrationTests.Logging.CapturedLogEntry entry, string lastError)
        => string.Join(" | ", new[] { entry.Message }
                .Concat(entry.Properties.Select(p => $"{p.Key}={p.Value}")))
            .Replace(lastError, string.Empty);

    private static string Normalize(string text)
        => text.Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
}
