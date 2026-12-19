using PasteApi.Domain;
using PasteApi.Keys;
using PasteApi.Options;
using PasteApi.Storage;

namespace PasteApi.Services;

public sealed class PasteService
{
    private readonly IBlobStore _blobs;
    private readonly MetadataStore _meta;
    private readonly IKeySource _keys;
    private readonly PasteOptions _options;
    private readonly TimeProvider _time;
    private readonly PasteStats _stats;

    public PasteService(
        IBlobStore blobs, MetadataStore meta, IKeySource keys,
        PasteOptions options, TimeProvider time, PasteStats stats)
    {
        _blobs = blobs;
        _meta = meta;
        _keys = keys;
        _options = options;
        _time = time;
        _stats = stats;
    }

    public int KeyLength => _keys.KeyLength;

    public async Task<CreatedPaste> CreateAsync(byte[] content, TimeSpan? ttl, CancellationToken ct)
    {
        var lifetime = ttl ?? TimeSpan.FromSeconds(_options.DefaultTtlSeconds);
        if (lifetime < TimeSpan.FromSeconds(_options.MinTtlSeconds) ||
            lifetime > TimeSpan.FromSeconds(_options.MaxTtlSeconds))
        {
            // Reject rather than clamp: a client that asked for 30 days and silently
            // got 7 would find out when the paste disappears.
            throw new ArgumentOutOfRangeException(nameof(ttl),
                $"ttl must be between {_options.MinTtlSeconds} and {_options.MaxTtlSeconds} seconds.");
        }

        // ORDER MATTERS. Write the blob first, publish the metadata second. A crash
        // between the two leaves a blob nobody points at (garbage, harmless, reaped
        // later). The opposite order could publish a key whose content does not exist.
        var blobId = Guid.NewGuid().ToString("N");
        await _blobs.WriteAsync(blobId, content, ct);

        var now = _time.GetUtcNow();
        for (var attempt = 1; attempt <= _options.MaxKeyAttempts; attempt++)
        {
            var key = _keys.NewKey();
            var record = new PasteRecord(key, blobId, content.LongLength, now, now + lifetime);

            // The unique constraint decides. We never "check then insert": two creators
            // could both see the key as free. Insert and look at the answer.
            if (_meta.TryAdd(record))
            {
                _stats.Created();
                return new CreatedPaste(key, record.ExpiresAt);
            }

            _stats.KeyCollision();
        }

        // Out of attempts: with 128-bit keys this means the key source is broken, not
        // that the space is full. Clean up our blob and tell the caller to retry later.
        await _blobs.DeleteAsync(blobId, CancellationToken.None);
        throw new KeyAllocationException(_options.MaxKeyAttempts);
    }

    public async Task<PasteContent?> ReadAsync(string key, CancellationToken ct)
    {
        if (!KeyShape.IsWellFormed(key, _keys.KeyLength))
        {
            _stats.ReadMalformed();
            return null;
        }

        if (!_meta.TryGet(key, out var record) || record is null)
        {
            _stats.ReadUnknown();
            return null;
        }

        // The read path enforces expiry itself. It must not depend on the sweeper
        // having run, or the answer would change depending on when the job last woke.
        if (record.IsExpiredAt(_time.GetUtcNow()))
        {
            _stats.ReadExpiredBeforeSweep();
            return null;
        }

        var bytes = await _blobs.ReadAsync(record.BlobId, ct);
        if (bytes is null)
        {
            // Rare: the sweeper claimed the row and deleted the blob between our
            // metadata lookup and our blob read. To the caller it is simply gone.
            _stats.ReadMissingBlob();
            return null;
        }

        _stats.ReadHit();
        return new PasteContent(bytes, record.ExpiresAt);
    }
}
