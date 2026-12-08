namespace RateLimiterLab.RateLimiting;

/// <summary>
/// Counters for the limiter itself. If these are not exported somewhere you alert on, you cannot tell
/// "the limiter is protecting us" from "the limiter is off" or "the limiter is rejecting good traffic".
/// </summary>
public sealed class LimiterMetrics
{
    private long _allowed;
    private long _rejected;
    private long _failedOpen;
    private long _evicted;
    private long _overflowHits;

    public void CountAllowed() => Interlocked.Increment(ref _allowed);

    public void CountRejected() => Interlocked.Increment(ref _rejected);

    public void CountFailedOpen() => Interlocked.Increment(ref _failedOpen);

    public void CountEvicted(int count) => Interlocked.Add(ref _evicted, count);

    public void CountOverflowHit() => Interlocked.Increment(ref _overflowHits);

    public long OverflowHits => Interlocked.Read(ref _overflowHits);

    public object Snapshot(bool enabled, int activeBuckets) => new
    {
        enabled,
        activeBuckets,
        allowed = Interlocked.Read(ref _allowed),
        rejected = Interlocked.Read(ref _rejected),
        failedOpen = Interlocked.Read(ref _failedOpen),
        evicted = Interlocked.Read(ref _evicted),
        overflowHits = Interlocked.Read(ref _overflowHits),
    };
}
