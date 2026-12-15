namespace UrlShortener.Options;

public enum RedirectMode
{
    Temporary, // 302: every click reaches the service, so clicks can be counted
    Permanent  // 301: browsers may cache it, so repeat clicks bypass the service
}

public sealed class ShortenerOptions
{
    public const string SectionName = "Shortener";

    public string PublicBaseUrl { get; set; } = "http://localhost:5080";

    // IDs leased from the allocator per round trip. A crashed instance loses
    // the unused rest of its block, which is cheap: the code space is 62^7.
    public int BlockSize { get; set; } = 1000;

    // true: the same long URL always returns the same code (the book's flow).
    public bool DedupeLongUrls { get; set; } = true;

    public RedirectMode Redirect { get; set; } = RedirectMode.Temporary;

    // Only used with 302. 0 means the browser must ask the service every time.
    public int RedirectMaxAgeSeconds { get; set; } = 0;

    public int MaxLongUrlLength { get; set; } = 2048;
}
