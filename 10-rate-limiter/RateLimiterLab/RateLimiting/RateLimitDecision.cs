namespace RateLimiterLab.RateLimiting;

/// <summary>Result of one attempt to take tokens from a bucket.</summary>
/// <param name="Allowed">True when the tokens were taken and the request may proceed.</param>
/// <param name="Remaining">Tokens left after the attempt (unchanged when rejected).</param>
/// <param name="RetryAfter">When rejected: how long until the bucket holds enough tokens for this cost.</param>
public readonly record struct RateLimitDecision(bool Allowed, double Remaining, TimeSpan RetryAfter);
