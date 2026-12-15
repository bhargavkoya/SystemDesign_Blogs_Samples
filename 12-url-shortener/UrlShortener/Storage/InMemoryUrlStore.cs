using System.Collections.Generic;

namespace UrlShortener.Storage;

public sealed class InMemoryUrlStore : IUrlStore
{
    private readonly object _gate = new();
    private readonly Dictionary<string, string> _byCode = new();
    private readonly Dictionary<string, string> _byLongUrl = new();

    public int Count { get { lock (_gate) return _byCode.Count; } }

    public bool TryGetCode(string longUrl, out string code)
    {
        lock (_gate) return _byLongUrl.TryGetValue(longUrl, out code);
    }

    public bool TryGetLongUrl(string code, out string longUrl)
    {
        lock (_gate) return _byCode.TryGetValue(code, out longUrl);
    }

    public AddResult Add(string code, string longUrl, bool dedupe)
    {
        lock (_gate)
        {
            if (_byCode.ContainsKey(code)) return new AddResult(AddOutcome.CodeTaken, code);
            if (dedupe && _byLongUrl.TryGetValue(longUrl, out var existing)) return new AddResult(AddOutcome.Existing, existing);

            _byCode[code] = longUrl;
            if (dedupe) _byLongUrl[longUrl] = code;
            return new AddResult(AddOutcome.Created, code);
        }
    }
}
