using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RateLimiterLab.RateLimiting;

namespace RateLimiterLab.Controllers;

/// <summary>
/// The same idea using the limiter that ships with ASP.NET Core, for comparison.
/// [SkipRateLimit] keeps our own global filter out of the way so only the built-in limiter applies here.
/// </summary>
[ApiController]
[Route("builtin")]
[SkipRateLimit]
[EnableRateLimiting("builtin")]
public sealed class BuiltInController : ControllerBase
{
    [HttpGet("ping")]
    public IActionResult Ping() => Ok(new { ok = true });
}
