using Microsoft.AspNetCore.Mvc;
using PasteApi.Domain;
using PasteApi.Options;
using PasteApi.Services;

namespace PasteApi.Controllers;

[ApiController]
public sealed class PastesController : ControllerBase
{
    private readonly PasteService _pastes;
    private readonly PasteOptions _options;
    private readonly TimeProvider _time;

    public PastesController(PasteService pastes, PasteOptions options, TimeProvider time)
    {
        _pastes = pastes;
        _options = options;
        _time = time;
    }

    /// <summary>
    /// POST /pastes?ttl=3600 with the paste text as the request body.
    /// Only text/plain is accepted. Any other content type gets 415. This is not pedantry: for a
    /// form content type MVC reads the whole body while binding, and the handler then sees an empty stream.
    /// </summary>
    [HttpPost("pastes")]
    [Consumes("text/plain")]
    public async Task<IActionResult> Create([FromQuery] int? ttl, CancellationToken ct)
    {
        // Cheap early exit when the client declares a size we will not accept.
        if (Request.ContentLength is long declared && declared > _options.MaxBodyBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "paste too large" });
        }

        var body = await ReadBodyAsync(ct);
        if (body is null)
        {
            // The declared length can be missing or wrong, so the real limit is enforced while reading.
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new { error = "paste too large" });
        }

        if (body.Length == 0)
        {
            return BadRequest(new { error = "empty paste" });
        }

        try
        {
            TimeSpan? lifetime = ttl is int seconds ? TimeSpan.FromSeconds(seconds) : null;
            var created = await _pastes.CreateAsync(body, lifetime, ct);
            var path = $"/p/{created.Key}";
            return Created(path, new { key = created.Key, path, expiresAt = created.ExpiresAt });
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (KeyAllocationException)
        {
            // Refuse loudly. A retry a moment later draws fresh random keys.
            Response.Headers.RetryAfter = "1";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "try again shortly" });
        }
    }

    /// <summary>GET /p/{key}. Unknown, malformed and expired keys all look the same: 404.</summary>
    [HttpGet("p/{key}")]
    public async Task<IActionResult> Read(string key, CancellationToken ct)
    {
        var paste = await _pastes.ReadAsync(key, ct);
        if (paste is null)
        {
            return NotFound();
        }

        // A shared cache must never keep a paste alive past its expiry, so max-age is the
        // smaller of 60 seconds and the time the paste has left.
        var remaining = (paste.ExpiresAt - _time.GetUtcNow()).TotalSeconds;
        var maxAge = (int)Math.Max(0, Math.Min(60, Math.Floor(remaining)));
        Response.Headers.CacheControl = $"private, max-age={maxAge}";
        Response.Headers.XContentTypeOptions = "nosniff";

        // Always plain text. User content is never served as HTML.
        return File(paste.Bytes, "text/plain; charset=utf-8");
    }

    // Returns null when the body exceeds the limit. Reads at most MaxBodyBytes + 1 bytes.
    private async Task<byte[]?> ReadBodyAsync(CancellationToken ct)
    {
        var limit = _options.MaxBodyBytes;
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];

        while (true)
        {
            var read = await Request.Body.ReadAsync(chunk, ct);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }
    }
}
