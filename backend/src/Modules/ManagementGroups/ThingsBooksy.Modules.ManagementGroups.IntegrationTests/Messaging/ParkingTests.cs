using System;
using System.Linq;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ThingsBooksy.Shared.Abstractions.Auth;
using ThingsBooksy.Shared.IntegrationTests;
using ThingsBooksy.Shared.IntegrationTests.Clients;
using ThingsBooksy.Shared.IntegrationTests.Data;
using ThingsBooksy.Shared.IntegrationTests.Waiting;
using Xunit;

namespace ThingsBooksy.Modules.ManagementGroups.IntegrationTests.Messaging;

/// <summary>
/// Story 017, AC-5 and AC-6 (sign-up event): a UserSignedUp whose handling in ManagementGroups fails on
/// every attempt (its user-copy write fails, DbWriteFault) is attempted 5 times, then parked — kept,
/// never retried — and exactly one Error log entry names the event type, the receiving module, the
/// last failure reason and the user id.
/// </summary>
public class ParkingTests : IntegrationTestBase
{
    public ParkingTests(ThingsBooksyWebAppFactory factory) : base(factory)
    {
    }

    [Fact]
    [Trait("AC", "AC-5")]
    [Trait("AC", "AC-6")]
    public async Task SignUpUser_WhenUserCopyHandlingFailsEveryAttempt_ParksEventAfterFiveAttemptsAndLogsOneError()
    {
        // Arrange
        const string email = "a5_parking_signup@test.com";
        var users = new UsersTestClient(Factory);
        var data = new ModuleDataAccess(Factory.Services);
        await using var fault = await DbWriteFault.FailWritesAsync(Factory.ConnectionString, "management_groups", new[] { email });

        // Act
        var signUp = await users.SignUpAsync(email);
        Assert.True(signUp.IsSuccessStatusCode, $"Sign-up failed with {(int)signUp.StatusCode}.");

        // Assert — AC-5: parked after 5 attempts, kept, not retried
        var stored = await data.WaitForOutboxMessageAsync(ModuleDataAccess.Users, "UserSignedUp", email);
        var parked = await data.WaitForInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id,
            e => e.FailedAt is not null, Eventually.ParkingTimeout);
        Assert.True(parked is { FailedAt: not null }, $"The event was not parked. Inbox row: {parked}");
        Assert.Equal(5, parked!.Attempts);
        Assert.Null(parked.ProcessedAt);
        Assert.False(string.IsNullOrWhiteSpace(parked.LastError));

        await Task.Delay(TimeSpan.FromSeconds(10));
        var later = await data.GetInboxEntryAsync(ModuleDataAccess.ManagementGroups, stored.Id);
        Assert.NotNull(later);
        Assert.Equal(5, later.Attempts);
        Assert.Equal(parked.FailedAt, later.FailedAt);
        Assert.Equal(5, await fault.MatchedWritesAsync());
        Assert.Contains(await data.GetOutboxAsync(ModuleDataAccess.Users), o => o.Id == stored.Id);
        Assert.Empty(await data.GetUserCopiesByEmailAsync(email));

        // Assert — AC-6: exactly one Error entry with type, module, reason and the user id
        var signIn = await users.SignInAsync(email);
        signIn.EnsureSuccessStatusCode();
        var userId = (await signIn.Content.ReadFromJsonAsync<JsonWebToken>())!.UserId;

        var entry = Assert.Single(Factory.CapturedLogs.AtLevel(LogLevel.Error),
            e => e.FullText.Contains(userId, StringComparison.OrdinalIgnoreCase));
        var normalized = ModuleDataAccessText(entry.FullText);
        Assert.Contains("usersignedup", normalized);
        Assert.Contains("managementgroups", normalized);
        Assert.Contains(parked.LastError!, entry.FullText);
    }

    private static string ModuleDataAccessText(string text)
        => text.Replace("_", string.Empty).Replace("-", string.Empty).ToLowerInvariant();
}
