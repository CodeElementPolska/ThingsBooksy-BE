using ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

namespace ThingsBooksy.Shared.Tests.Unit.Messaging;

/// <summary>Story 017, AC-5 (DEC-6): 5 attempts with waits of 1, 2, 4 and 8 s, then park.</summary>
public class InboxRetryPolicyTests
{
    [Theory]
    [Trait("AC", "AC-5")]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 8)]
    public void DelayAfter_DefaultPolicy_DoublesFromOneSecond(int failedAttempts, int expectedSeconds)
    {
        var policy = new InboxRetryPolicy();

        var delay = policy.DelayAfter(failedAttempts);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), delay);
    }

    [Theory]
    [Trait("AC", "AC-5")]
    [InlineData(1, false)]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public void ShouldPark_DefaultPolicy_ParksFromTheFifthFailedAttempt(int failedAttempts, bool expected)
    {
        var policy = new InboxRetryPolicy();

        Assert.Equal(5, policy.MaxAttempts);
        Assert.Equal(expected, policy.ShouldPark(failedAttempts));
    }

    [Fact]
    [Trait("AC", "AC-5")]
    public void From_ConfiguredOptions_UsesConfiguredNumbersAndRepeatsTheLastWait()
    {
        var policy = InboxRetryPolicy.From(new OutboxOptions
        {
            MaxAttempts = 3,
            Backoff = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(200)]
        });

        Assert.Equal(3, policy.MaxAttempts);
        Assert.Equal(TimeSpan.FromMilliseconds(100), policy.DelayAfter(1));
        Assert.Equal(TimeSpan.FromMilliseconds(200), policy.DelayAfter(2));
        Assert.Equal(TimeSpan.FromMilliseconds(200), policy.DelayAfter(7));
        Assert.True(policy.ShouldPark(3));
    }

    [Fact]
    [Trait("AC", "AC-5")]
    public void From_OptionsWithoutNumbers_FallsBackToFiveAttemptsAndOneTwoFourEightSeconds()
    {
        var policy = InboxRetryPolicy.From(new OutboxOptions());

        Assert.Equal(5, policy.MaxAttempts);
        Assert.Equal(
            new[] { 1, 2, 4, 8 }.Select(s => TimeSpan.FromSeconds(s)),
            Enumerable.Range(1, 4).Select(policy.DelayAfter));
    }
}
