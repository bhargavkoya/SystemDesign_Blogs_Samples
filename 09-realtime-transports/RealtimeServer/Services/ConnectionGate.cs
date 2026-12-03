using Microsoft.Extensions.Options;
using RealtimeServer.Models;
using RealtimeServer.Options;

namespace RealtimeServer.Services;

// Admission control for new connections.
// Decision: a token bucket sized to what the server can actually set up per second
// (TLS, auth, subscribe). Everything above that is shed cheaply instead of queued.
public sealed class ConnectionGate(IOptions<RealtimeOptions> options, TimeProvider clock)
{
    private const int BucketMs = 100;

    private readonly RealtimeOptions _options = options.Value;
    private readonly object _lock = new();
    private readonly Dictionary<long, int> _attemptsPerBucket = [];
    private readonly Dictionary<long, int> _admittedPerBucket = [];

    private long _epoch = clock.GetTimestamp(); // moved to "now" by ResetStats, so buckets count from the reset
    private double _tokens = options.Value.MaxConnectsPerSecond;
    private long _lastRefill = clock.GetTimestamp();
    private int _active;
    private int _maxActive;
    private long _attempts;
    private long _admitted;
    private long _rejected;

    public bool TryAdmit()
    {
        lock (_lock)
        {
            var now = clock.GetTimestamp();
            var elapsedSeconds = clock.GetElapsedTime(_lastRefill, now).TotalSeconds;
            _lastRefill = now;
            _tokens = Math.Min(
                _options.MaxConnectsPerSecond,
                _tokens + (elapsedSeconds * _options.MaxConnectsPerSecond));

            _attempts++;
            var bucket = (long)(clock.GetElapsedTime(_epoch, now).TotalMilliseconds / BucketMs);
            _attemptsPerBucket[bucket] = _attemptsPerBucket.GetValueOrDefault(bucket) + 1;

            if (_tokens >= 1 && _active < _options.MaxConcurrentConnections)
            {
                _tokens -= 1;
                _active++;
                _maxActive = Math.Max(_maxActive, _active);
                _admitted++;
                _admittedPerBucket[bucket] = _admittedPerBucket.GetValueOrDefault(bucket) + 1;
                return true;
            }

            _rejected++;
            return false;
        }
    }

    public void Release()
    {
        lock (_lock)
        {
            _active--;
        }
    }

    // Decision: the server chooses the wait, and it chooses it at random.
    // A fixed Retry-After would just move the herd by a few seconds.
    // Millisecond resolution: SSE's retry: field and the WebSocket hint both take milliseconds, and whole
    // seconds would make the herd arrive in pulses at each integer second.
    public TimeSpan NextRetryHint() =>
        TimeSpan.FromMilliseconds(Random.Shared.Next(
            _options.RetryHintMinSeconds * 1000,
            (_options.RetryHintMaxSeconds * 1000) + 1));

    public GateStats Snapshot()
    {
        lock (_lock)
        {
            // Busiest one-second window, measured as ten consecutive 100 ms buckets.
            var peak = 0;
            var perSecondBuckets = 1000 / BucketMs;
            foreach (var start in _attemptsPerBucket.Keys)
            {
                var sum = 0;
                for (var i = 0; i < perSecondBuckets; i++)
                {
                    sum += _attemptsPerBucket.GetValueOrDefault(start + i);
                }

                peak = Math.Max(peak, sum);
            }

            return new GateStats(_attempts, _admitted, _rejected, _active, _maxActive, peak);
        }
    }

    public IReadOnlyList<TimelinePoint> Timeline()
    {
        lock (_lock)
        {
            return _attemptsPerBucket
                .OrderBy(pair => pair.Key)
                .Select(pair => new TimelinePoint(
                    (int)(pair.Key * BucketMs),
                    pair.Value,
                    _admittedPerBucket.GetValueOrDefault(pair.Key)))
                .ToList();
        }
    }

    public void ResetStats()
    {
        lock (_lock)
        {
            _epoch = clock.GetTimestamp();
            _attemptsPerBucket.Clear();
            _admittedPerBucket.Clear();
            _attempts = 0;
            _admitted = 0;
            _rejected = 0;
            _maxActive = _active;
            _tokens = _options.MaxConnectsPerSecond;
            _lastRefill = clock.GetTimestamp();
        }
    }
}
