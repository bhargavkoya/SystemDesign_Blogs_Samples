using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UrlShortener.Allocation;
using UrlShortener.Codes;
using UrlShortener.Options;
using UrlShortener.Storage;

namespace UrlShortener.Controllers;

public sealed record ShortenRequest(string LongUrl, string? Alias);

[ApiController]
[Route("api/v1/data/shorten")]
public sealed class ShortenController : ControllerBase
{
    private readonly CodeGenerator _codes;
    private readonly IUrlStore _store;
    private readonly ShortenerOptions _options;

    public ShortenController(CodeGenerator codes, IUrlStore store, ShortenerOptions options)
    {
        _codes = codes;
        _store = store;
        _options = options;
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ShortenRequest request, CancellationToken cancellationToken)
    {
        if (!UrlRules.TryNormalizeLongUrl(request.LongUrl, _options.MaxLongUrlLength, out var longUrl, out var error))
            return BadRequest(new { error });

        // Custom alias: the user picks the code, so the only question is whether it is free.
        if (request.Alias is not null)
        {
            if (!UrlRules.IsValidAlias(request.Alias))
                return BadRequest(new { error = $"Alias must be {UrlRules.MinAliasLength}-{UrlRules.MaxAliasLength} characters of 0-9, a-z, A-Z, '-' or '_', and not exactly {CodeSpace.Length} characters." });

            var claim = _store.Add(request.Alias, longUrl, dedupe: false);
            return claim.Outcome == AddOutcome.Created
                ? Created(ShortUrl(claim.Code), Body(claim.Code, longUrl))
                : Conflict(new { error = "That alias is already taken." });
        }

        // Fast path: this long URL already has a code.
        if (_options.DedupeLongUrls && _store.TryGetCode(longUrl, out var known))
            return Ok(Body(known, longUrl));

        string code;
        try
        {
            code = await _codes.NextCodeAsync(cancellationToken);
        }
        catch (AllocatorUnavailableException)
        {
            // Refuse rather than guess. The client can retry; a duplicate code cannot be undone.
            Response.Headers["Retry-After"] = "2";
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Code allocation is temporarily unavailable." });
        }

        // Two requests for the same new long URL can both pass the fast path above.
        // Add is atomic, so exactly one wins and the loser returns the winner's code.
        // The loser's ID is spent and never reused. That costs one of 3.5 trillion codes.
        var result = _store.Add(code, longUrl, _options.DedupeLongUrls);
        return result.Outcome == AddOutcome.Created
            ? Created(ShortUrl(result.Code), Body(result.Code, longUrl))
            : Ok(Body(result.Code, longUrl));
    }

    private string ShortUrl(string code) => $"{_options.PublicBaseUrl.TrimEnd('/')}/{code}";

    private object Body(string code, string longUrl) => new { shortUrl = ShortUrl(code), code, longUrl };
}
