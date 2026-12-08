using Microsoft.AspNetCore.Mvc;
using RateLimiterLab.RateLimiting;

namespace RateLimiterLab.Controllers;

/// <summary>Endpoints guarded by the hand-written token bucket (the global RateLimitFilter).</summary>
[ApiController]
[Route("api")]
public sealed class ApiController : ControllerBase
{
    // No attribute: costs the DefaultCost from appsettings (1 token).
    [HttpGet("ping")]
    public IActionResult Ping() => Ok(new { ok = true });

    // Does real work per call, so it costs 5 tokens: a client can make 4 of these from a full bucket of 20.
    [HttpGet("report/{id:int}")]
    [RateLimitCost(5)]
    public IActionResult Report(int id) => Ok(new { id, rows = 1000 });

    // Costs the whole bucket: admitted only from a completely full bucket, then the client waits 4 s (20 / 5 per second).
    [HttpPost("export")]
    [RateLimitCost(20)]
    public IActionResult Export() => Accepted();
}
