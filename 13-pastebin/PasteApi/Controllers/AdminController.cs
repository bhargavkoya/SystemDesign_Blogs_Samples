using Microsoft.AspNetCore.Mvc;
using PasteApi.Services;
using PasteApi.Storage;

namespace PasteApi.Controllers;

/// <summary>
/// Operator view of the expiry backlog. Bind this to an internal listener in production; it is
/// here so the sweeper falling behind shows up as a number instead of a surprise.
/// </summary>
[ApiController]
public sealed class AdminController : ControllerBase
{
    private readonly PasteStats _stats;
    private readonly MetadataStore _meta;
    private readonly IBlobStore _blobs;
    private readonly TimeProvider _time;

    public AdminController(PasteStats stats, MetadataStore meta, IBlobStore blobs, TimeProvider time)
    {
        _stats = stats;
        _meta = meta;
        _blobs = blobs;
        _time = time;
    }

    [HttpGet("admin/stats")]
    public async Task<IActionResult> Stats(CancellationToken ct)
    {
        var blobs = await _blobs.ListAsync(ct);
        return Ok(new
        {
            counters = _stats.Snapshot(),
            rowsLive = _meta.Count,
            rowsExpiredNotYetSwept = _meta.CountExpiredAt(_time.GetUtcNow()),
            blobFiles = blobs.Count
        });
    }
}
