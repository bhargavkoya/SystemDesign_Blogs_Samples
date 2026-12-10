using System.Collections.Generic;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SnowflakeIds.Ids;

namespace SnowflakeIds.Controllers;

public sealed record IdResponse(string Id);

public sealed record BatchResponse(IReadOnlyList<string> Ids);

[ApiController]
[Route("ids")]
public sealed class IdsController : ControllerBase
{
    private readonly SnowflakeGenerator _generator;

    public IdsController(SnowflakeGenerator generator) => _generator = generator;

    // IDs are returned as strings. A 64-bit ID is above 2^53, and JavaScript numbers lose integer precision there.
    [HttpGet]
    public IActionResult Next()
    {
        try
        {
            long id = _generator.NextId();
            return Ok(new IdResponse(id.ToString(CultureInfo.InvariantCulture)));
        }
        catch (ClockMovedBackwardsException ex)
        {
            return Unavailable(ex);
        }
    }

    [HttpGet("batch")]
    public IActionResult Batch([FromQuery] int count = 10)
    {
        if (count < 1 || count > 1000)
        {
            return BadRequest(new ProblemDetails { Title = "count must be between 1 and 1000", Status = 400 });
        }

        var ids = new List<string>(count);

        try
        {
            for (int i = 0; i < count; i++)
            {
                ids.Add(_generator.NextId().ToString(CultureInfo.InvariantCulture));
            }
        }
        catch (ClockMovedBackwardsException ex)
        {
            // All or nothing for the caller. IDs already generated in this loop are simply never used.
            return Unavailable(ex);
        }

        return Ok(new BatchResponse(ids));
    }

    [HttpGet("{id:long}/decode")]
    public IActionResult Decode(long id)
    {
        if (id < 0)
        {
            return BadRequest(new ProblemDetails { Title = "id must not be negative", Status = 400 });
        }

        return Ok(_generator.Decode(id));
    }

    [HttpGet("status")]
    public IActionResult Status() => Ok(_generator.GetStatus());

    private ObjectResult Unavailable(ClockMovedBackwardsException ex)
    {
        Response.Headers["Retry-After"] = "1";

        return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
        {
            Title = "ID generation paused: the clock moved backwards",
            Detail = ex.Message,
            Status = StatusCodes.Status503ServiceUnavailable
        });
    }
}
