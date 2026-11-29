using ConsistentHashingDemo.Experiments;
using Microsoft.AspNetCore.Mvc;

namespace ConsistentHashingDemo.Controllers;

[ApiController]
[Route("api/experiments")]
public sealed class ExperimentsController : ControllerBase
{
    // Each experiment hashes every key a few times. These caps keep one request from pinning a core.
    private const int MaxKeys = 1_000_000;
    private const int MaxNodes = 200;
    private const int MaxVirtualNodes = 2_000;

    /// <summary>Modulo vs ring: what fraction of keys move when one server is added or removed.</summary>
    [HttpGet("remap")]
    public ActionResult<RemapReport> Remap(
        [FromQuery] int nodes = 10,
        [FromQuery] int keys = 100_000,
        [FromQuery] int virtualNodes = 200)
    {
        var problem = Validate(nodes, keys, virtualNodes);
        return problem is not null ? problem : RingExperiments.CompareRemapping(nodes, keys, virtualNodes);
    }

    /// <summary>How the virtual-node count changes balance, the cost of losing a node, and ring size.</summary>
    [HttpGet("sweep")]
    public ActionResult<SweepReport> Sweep(
        [FromQuery] int nodes = 10,
        [FromQuery] int keys = 100_000,
        [FromQuery] int[]? virtualNodes = null)
    {
        var counts = virtualNodes is { Length: > 0 } ? virtualNodes : [1, 10, 50, 100, 200, 500];
        foreach (var count in counts)
        {
            var problem = Validate(nodes, keys, count);
            if (problem is not null)
            {
                return problem;
            }
        }

        return RingExperiments.SweepVirtualNodes(nodes, keys, counts);
    }

    private ActionResult? Validate(int nodes, int keys, int virtualNodes)
    {
        // The experiments remove "cache-02", so at least 3 nodes keeps a meaningful pool after removal.
        if (nodes is < 3 or > MaxNodes)
        {
            return Problem($"nodes must be between 3 and {MaxNodes}.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (keys is < 1_000 or > MaxKeys)
        {
            return Problem($"keys must be between 1000 and {MaxKeys}.", statusCode: StatusCodes.Status400BadRequest);
        }

        if (virtualNodes is < 1 or > MaxVirtualNodes)
        {
            return Problem($"virtualNodes must be between 1 and {MaxVirtualNodes}.", statusCode: StatusCodes.Status400BadRequest);
        }

        return null;
    }
}
