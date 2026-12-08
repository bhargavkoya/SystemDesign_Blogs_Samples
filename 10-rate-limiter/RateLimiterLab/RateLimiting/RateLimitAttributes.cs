namespace RateLimiterLab.RateLimiting;

/// <summary>
/// Declares how many tokens a call to this controller or action costs. Cost is the lever that lets one
/// bucket protect cheap and expensive endpoints fairly: a request that does ten times the work takes ten times the tokens.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RateLimitCostAttribute(double cost) : Attribute
{
    public double Cost { get; } = cost;
}

/// <summary>
/// Opts a controller or action out of the global limiter. Limiting is on by default; leaving it off is a visible decision.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SkipRateLimitAttribute : Attribute
{
}
