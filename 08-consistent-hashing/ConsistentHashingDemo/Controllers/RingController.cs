using ConsistentHashingDemo.Hashing;
using Microsoft.AspNetCore.Mvc;

namespace ConsistentHashingDemo.Controllers;

[ApiController]
[Route("api/ring")]
public sealed class RingController(HashRing ring) : ControllerBase
{
    [HttpGet("nodes")]
    public IActionResult ListNodes() => Ok(new
    {
        nodes = ring.Nodes,
        virtualNodesPerNode = ring.VirtualNodesPerNode,
        ringEntries = ring.RingEntries
    });

    [HttpPut("nodes/{name}")]
    public IActionResult AddNode(string name) =>
        ring.AddNode(name)
            ? Ok(new { added = name, ringEntries = ring.RingEntries })
            : Conflict(new ProblemDetails { Title = $"'{name}' is already on the ring." });

    [HttpDelete("nodes/{name}")]
    public IActionResult RemoveNode(string name) =>
        ring.RemoveNode(name)
            ? Ok(new { removed = name, ringEntries = ring.RingEntries })
            : NotFound(new ProblemDetails { Title = $"'{name}' is not on the ring." });

    [HttpGet("lookup")]
    public IActionResult Lookup([FromQuery] string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return Problem("key is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        // An empty ring is a state the caller can fix (add a node), so it is a 409, not a 500.
        return ring.Nodes.Count == 0 ? EmptyRing() : Ok(new { key, node = ring.GetNode(key) });
    }

    [HttpGet("preference-list")]
    public IActionResult PreferenceList([FromQuery] string key, [FromQuery] int replicas = 3)
    {
        if (string.IsNullOrWhiteSpace(key) || replicas < 1)
        {
            return Problem("key is required and replicas must be at least 1.", statusCode: StatusCodes.Status400BadRequest);
        }

        return ring.Nodes.Count == 0
            ? EmptyRing()
            : Ok(new { key, replicas, nodes = ring.GetPreferenceList(key, replicas) });
    }

    private ObjectResult EmptyRing() =>
        Problem("The ring has no nodes. Add one with PUT /api/ring/nodes/{name}.", statusCode: StatusCodes.Status409Conflict);
}
