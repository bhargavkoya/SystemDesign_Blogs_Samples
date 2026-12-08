using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RateLimiterLab.RateLimiting;

namespace RateLimiterLab.Controllers;

/// <summary>
/// Operational view of the limiter. Not rate limited itself, so you can still read it while it is rejecting traffic.
/// </summary>
[ApiController]
[Route("limiter")]
[SkipRateLimit]
public sealed class LimiterController(
    BucketStore store,
    LimiterMetrics metrics,
    IOptions<LimiterSettings> options) : ControllerBase
{
    [HttpGet("status")]
    public IActionResult Status() => Ok(metrics.Snapshot(options.Value.Enabled, store.ActiveBuckets));
}
