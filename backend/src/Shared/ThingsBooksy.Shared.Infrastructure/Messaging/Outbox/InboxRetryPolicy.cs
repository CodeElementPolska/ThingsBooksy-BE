using System;
using System.Collections.Generic;
using System.Linq;

namespace ThingsBooksy.Shared.Infrastructure.Messaging.Outbox;

/// <summary>
/// Retry-then-park rule of a receiving module's inbox (story 017, DEC-6): an event is attempted up to
/// <see cref="MaxAttempts"/> times; after the n-th failed attempt the next one waits the n-th back-off
/// (1, 2, 4, 8 s by default; the last value repeats when there are more attempts than values). After the
/// last failed attempt the event is parked. The outbox applies the same rule to a delivery that fails
/// outside the receiving module's handler (DEC-16).
/// </summary>
public sealed class InboxRetryPolicy
{
    public const int DefaultMaxAttempts = 5;

    public static readonly IReadOnlyList<TimeSpan> DefaultBackoff =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
    ];

    private readonly IReadOnlyList<TimeSpan> _backoff;

    public InboxRetryPolicy(int? maxAttempts = null, IReadOnlyList<TimeSpan>? backoff = null)
    {
        MaxAttempts = maxAttempts is > 0 ? maxAttempts.Value : DefaultMaxAttempts;
        _backoff = backoff is { Count: > 0 } ? backoff.ToArray() : DefaultBackoff;
    }

    public static InboxRetryPolicy From(OutboxOptions options) => new(options.MaxAttempts, options.Backoff);

    public int MaxAttempts { get; }

    /// <summary>True when an event that failed <paramref name="failedAttempts"/> times must be parked.</summary>
    public bool ShouldPark(int failedAttempts) => failedAttempts >= MaxAttempts;

    /// <summary>Wait before the next attempt of an event that failed <paramref name="failedAttempts"/> times.</summary>
    public TimeSpan DelayAfter(int failedAttempts)
    {
        if (failedAttempts < 1)
        {
            return TimeSpan.Zero;
        }

        return _backoff[Math.Min(failedAttempts, _backoff.Count) - 1];
    }
}
