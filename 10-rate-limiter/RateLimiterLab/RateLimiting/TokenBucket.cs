namespace RateLimiterLab.RateLimiting;

/// <summary>
/// One key's bucket. State is two numbers (tokens, last refill time), updated together under a lock.
/// Refill is computed lazily from elapsed time on each call, so there is no timer per bucket.
/// </summary>
internal sealed class TokenBucket
{
    private readonly object _gate = new();
    private double _tokens;
    private TimeSpan _last;
    private bool _retired;

    public TokenBucket(double initialTokens, TimeSpan now)
    {
        _tokens = initialTokens;
        _last = now;
    }

    /// <summary>
    /// Tries to take <paramref name="cost"/> tokens. Returns false only when this bucket has been retired
    /// by the sweeper; the caller must then fetch a fresh bucket for the key and try again.
    /// </summary>
    public bool TryConsume(
        double cost, TimeSpan now, double capacity, double refillPerSecond, out RateLimitDecision decision)
    {
        lock (_gate)
        {
            if (_retired)
            {
                decision = default;
                return false;
            }

            Refill(now, capacity, refillPerSecond);

            if (_tokens >= cost)
            {
                _tokens -= cost;
                decision = new RateLimitDecision(true, _tokens, TimeSpan.Zero);
            }
            else
            {
                // How long until the missing tokens have been refilled. Telling the client this number
                // (instead of a fixed "try later") is what keeps rejected clients from hammering the limiter.
                double secondsToWait = (cost - _tokens) / refillPerSecond;
                decision = new RateLimitDecision(false, _tokens, TimeSpan.FromSeconds(secondsToWait));
            }

            return true;
        }
    }

    /// <summary>
    /// Retires the bucket if it has fully refilled. A full bucket holds exactly the state a brand-new bucket
    /// would have, so dropping it loses nothing. Returns true when the bucket is retired and may be removed.
    /// </summary>
    public bool TryRetireIfFull(TimeSpan now, double capacity, double refillPerSecond)
    {
        lock (_gate)
        {
            if (_retired)
            {
                return true;
            }

            Refill(now, capacity, refillPerSecond);

            if (_tokens < capacity)
            {
                return false;
            }

            _retired = true;
            return true;
        }
    }

    // Caller holds _gate.
    private void Refill(TimeSpan now, double capacity, double refillPerSecond)
    {
        double elapsedSeconds = (now - _last).TotalSeconds;

        // Guard against a clock that did not advance (or, with a bad IClock, went backwards): never refill negatively.
        if (elapsedSeconds > 0)
        {
            _tokens = Math.Min(capacity, _tokens + elapsedSeconds * refillPerSecond);
            _last = now;
        }
    }
}
