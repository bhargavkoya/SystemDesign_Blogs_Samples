using Microsoft.AspNetCore.Mvc;
using RealtimeServer.Services;

namespace RealtimeServer.Controllers;

// Test hooks. In a real service these sit behind authentication, or do not exist.
[ApiController]
public sealed class AdminController(EventHub hub, ConnectionGate gate) : ControllerBase
{
    [HttpPost("/publish")]
    public IActionResult Publish([FromQuery] int count = 1, [FromQuery] string payload = "tick")
    {
        long last = 0;
        for (var i = 0; i < count; i++)
        {
            last = hub.Publish(count == 1 ? payload : $"{payload}-{i + 1}").Id;
        }

        return Ok(new { lastId = last });
    }

    [HttpGet("/stats")]
    public IActionResult Stats() => Ok(new
    {
        gate = gate.Snapshot(),
        subscribers = hub.SubscriberCount,
        lastId = hub.LastId,
    });

    [HttpGet("/stats/timeline")]
    public IActionResult Timeline() => Ok(gate.Timeline());

    // The incident, on demand: every open connection closes at the same instant.
    [HttpPost("/admin/drop")]
    public IActionResult Drop() => Ok(new { dropped = hub.DropAll() });

    [HttpPost("/admin/reset-stats")]
    public IActionResult ResetStats()
    {
        gate.ResetStats();
        return NoContent();
    }
}
