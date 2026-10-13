using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace ThingsBooksy.Shared.IntegrationTests.Waiting;

/// <summary>
/// The one shared polling helper for effects that happen after background delivery of integration
/// events (story 017, F-9: replaces the per-class <c>WaitUntilAsync</c> copies).
///
/// <see cref="DeliveryWindow"/> is the window fixed by the spec (DEC-6: 10 s for AC-9 and AC-12).
/// <see cref="DefaultTimeout"/> is the window plus polling slack; tests that assert the window itself
/// measure the elapsed time and compare it with <see cref="DeliveryWindow"/>.
/// </summary>
public static class Eventually
{
    /// <summary>Spec DEC-6: the delivery window of AC-9 and the removal bound of AC-12.</summary>
    public static readonly TimeSpan DeliveryWindow = TimeSpan.FromSeconds(10);

    /// <summary>Delivery window plus polling slack (at least 12 s, research.md R6).</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(12);

    /// <summary>
    /// Time an event that fails on every attempt needs to be parked: 5 attempts with waits of
    /// 1, 2, 4 and 8 s (DEC-6, about 15 s) plus poll intervals and slack.
    /// </summary>
    public static readonly TimeSpan ParkingTimeout = TimeSpan.FromSeconds(45);

    private static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Polls <paramref name="condition"/> until it is true or the timeout elapses.</summary>
    public static async Task<bool> WaitUntilAsync(
        Func<Task<bool>> condition,
        TimeSpan? timeout = null,
        TimeSpan? interval = null)
    {
        var deadline = Stopwatch.StartNew();
        var limit = timeout ?? DefaultTimeout;
        var pause = interval ?? DefaultInterval;

        while (true)
        {
            if (await condition())
                return true;

            if (deadline.Elapsed >= limit)
                return false;

            await Task.Delay(pause);
        }
    }

    /// <summary>
    /// Polls <paramref name="probe"/> until it returns a non-null value or the timeout elapses;
    /// returns the last probed value (null on timeout).
    /// </summary>
    public static async Task<T?> WaitForAsync<T>(
        Func<Task<T?>> probe,
        TimeSpan? timeout = null,
        TimeSpan? interval = null)
        where T : class
    {
        T? value = null;
        await WaitUntilAsync(async () =>
        {
            value = await probe();
            return value is not null;
        }, timeout, interval);
        return value;
    }
}
