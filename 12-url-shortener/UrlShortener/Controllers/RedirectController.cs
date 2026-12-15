using Microsoft.AspNetCore.Mvc;
using UrlShortener.Codes;
using UrlShortener.Options;
using UrlShortener.Storage;

namespace UrlShortener.Controllers;

[ApiController]
public sealed class RedirectController : ControllerBase
{
    private readonly IUrlStore _store;
    private readonly ShortenerOptions _options;

    public RedirectController(IUrlStore store, ShortenerOptions options)
    {
        _store = store;
        _options = options;
    }

    [HttpGet("{code}")]
    public IActionResult Follow(string code)
    {
        if (!UrlRules.LooksLikeCode(code) || !_store.TryGetLongUrl(code, out var longUrl))
            return NotFound();

        var permanent = _options.Redirect == RedirectMode.Permanent;
        if (!permanent && _options.RedirectMaxAgeSeconds > 0)
            Response.Headers["Cache-Control"] = $"private, max-age={_options.RedirectMaxAgeSeconds}";

        // RedirectResult(url, permanent): true is 301, false is 302.
        return new RedirectResult(longUrl, permanent);
    }
}
