using System.Diagnostics;

namespace RateLimiterLab.RateLimiting;

/// <summary>
/// Time source for the limiter. Production uses a monotonic clock; tests use a manual one.
/// </summary>
public interface IClock
{
    /// <summary>Elapsed time since an arbitrary origin. Must never move backwards.</summary>
    TimeSpan Now { get; }
}

/// <summary>
/// Backed by Stopwatch, not DateTime.UtcNow. Wall clocks jump (NTP steps, VM pauses, manual changes);
/// a jump backwards would make "elapsed" negative and a jump forwards would mint a bucket full of tokens.
/// </summary>
public sealed class MonotonicClock : IClock
{
    private readonly long _origin = Stopwatch.GetTimestamp();

    public TimeSpan Now => Stopwatch.GetElapsedTime(_origin);
}
