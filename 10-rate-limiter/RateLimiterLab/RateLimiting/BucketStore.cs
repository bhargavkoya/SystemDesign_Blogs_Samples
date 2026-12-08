using System.Collections.Concurrent;

namespace RateLimiterLab.RateLimiting;

/// <summary>
/// Holds one <see cref="TokenBucket"/> per key (client id or IP), bounded in memory.
/// Single-process only: with N instances behind a load balancer the effective limit is N times the configured one.
/// </summary>
public sealed class BucketStore
{
    private readonly ConcurrentDictionary<string, TokenBucket> _buckets = new(StringComparer.Ordinal);
    private readonly LimiterSettings _settings;
    private readonly IClock _clock;
    private readonly LimiterMetrics _metrics;
    private readonly TokenBucket _overflow;
    private int _count;

    public BucketStore(LimiterSettings settings, IClock clock, LimiterMetrics metrics)
    {
        _settings = settings;
        _clock = clock;
        _metrics = metrics;
        _overflow = new TokenBucket(settings.Capacity, clock.Now);
    }

    public int ActiveBuckets => Volatile.Read(ref _count);

    /// <summary>
    /// Takes <paramref name="cost"/> tokens from the key's bucket.
    /// Throws <see cref="ArgumentOutOfRangeException"/> if the cost can never be satisfied.
    /// </summary>
    public RateLimitDecision TryConsume(string key, double cost)
    {
        // A request that costs more than the bucket holds can never be admitted. Answering "429, retry in N s"
        // would send the client into an endless retry loop, so this is a configuration error, not a rejection.
        if (cost <= 0 || cost > _settings.Capacity)
        {
            throw new ArgumentOutOfRangeException(
                nameof(cost), cost, $"Cost must be in (0, {_settings.Capacity}]; a larger request can never be admitted.");
        }

        while (true)
        {
            TokenBucket bucket = Resolve(key);

            if (bucket.TryConsume(cost, _clock.Now, _settings.Capacity, _settings.RefillPerSecond, out RateLimitDecision decision))
            {
                if (decision.Allowed)
                {
                    _metrics.CountAllowed();
                }
                else
                {
                    _metrics.CountRejected();
                }

                return decision;
            }

            // The sweeper retired this bucket between our lookup and our lock. Remove the stale entry
            // (whoever removes it first decrements the count) and loop to get a fresh, full bucket.
            if (_buckets.TryRemove(new KeyValuePair<string, TokenBucket>(key, bucket)))
            {
                Interlocked.Decrement(ref _count);
            }
        }
    }

    /// <summary>Drops every bucket that has fully refilled. Safe to call at any time from any thread.</summary>
    public int Sweep()
    {
        TimeSpan now = _clock.Now;
        int removed = 0;

        foreach (KeyValuePair<string, TokenBucket> entry in _buckets)
        {
            if (!entry.Value.TryRetireIfFull(now, _settings.Capacity, _settings.RefillPerSecond))
            {
                continue;
            }

            if (_buckets.TryRemove(entry))
            {
                Interlocked.Decrement(ref _count);
                removed++;
            }
        }

        _metrics.CountEvicted(removed);
        return removed;
    }

    private TokenBucket Resolve(string key)
    {
        if (_buckets.TryGetValue(key, out TokenBucket? existing))
        {
            return existing;
        }

        // Soft cap: under a key flood, stop allocating and make the excess share one bucket.
        // Honest clients that arrive during the flood are throttled together; memory stays bounded.
        if (Volatile.Read(ref _count) >= _settings.MaxBuckets)
        {
            _metrics.CountOverflowHit();
            return _overflow;
        }

        var created = new TokenBucket(_settings.Capacity, _clock.Now);
        TokenBucket winner = _buckets.GetOrAdd(key, created);

        if (ReferenceEquals(winner, created))
        {
            Interlocked.Increment(ref _count);
        }

        return winner;
    }
}
