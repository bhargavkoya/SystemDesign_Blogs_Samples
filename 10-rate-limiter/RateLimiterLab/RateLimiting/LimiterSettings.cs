namespace RateLimiterLab.RateLimiting;

/// <summary>
/// Bound from the "Limiter" section of appsettings.json. One bucket shape for every key keeps the lab small;
/// per-endpoint differences are expressed as request cost, not as separate bucket sizes.
/// </summary>
public sealed class LimiterSettings
{
    /// <summary>
    /// Master switch. A limiter that is switched off admits everything and looks healthy from the outside,
    /// so Program.cs logs a Critical message at startup when this is false.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Bucket size: the largest burst a key can send after being idle.</summary>
    public double Capacity { get; set; } = 20;

    /// <summary>Sustained rate: tokens added per second.</summary>
    public double RefillPerSecond { get; set; } = 5;

    /// <summary>Cost of an endpoint that has no [RateLimitCost] attribute.</summary>
    public double DefaultCost { get; set; } = 1;

    /// <summary>
    /// Soft cap on distinct keys held in memory. Past it, new keys share one overflow bucket
    /// instead of allocating, so a flood of invented client ids cannot exhaust memory.
    /// </summary>
    public int MaxBuckets { get; set; } = 10_000;

    /// <summary>How often the sweeper drops buckets that have fully refilled.</summary>
    public int SweepIntervalSeconds { get; set; } = 30;

    /// <summary>
    /// What to do when the limiter itself throws: true admits the request (the API stays up),
    /// false lets the exception become a 500 (the protected resource stays safe).
    /// </summary>
    public bool FailOpen { get; set; } = true;

    public bool IsValid(out string error)
    {
        if (Capacity <= 0) { error = "Capacity must be positive."; return false; }
        if (RefillPerSecond <= 0) { error = "RefillPerSecond must be positive."; return false; }
        if (DefaultCost <= 0 || DefaultCost > Capacity) { error = "DefaultCost must be in (0, Capacity]."; return false; }
        if (MaxBuckets <= 0) { error = "MaxBuckets must be positive."; return false; }
        if (SweepIntervalSeconds <= 0) { error = "SweepIntervalSeconds must be positive."; return false; }

        error = string.Empty;
        return true;
    }
}
