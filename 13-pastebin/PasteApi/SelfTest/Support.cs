using PasteApi.Keys;
using PasteApi.Storage;

namespace PasteApi.SelfTest;

/// <summary>A clock the test moves by hand. Ticks are read and written atomically.</summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private long _utcTicks;

    public ManualTimeProvider(DateTimeOffset start) => _utcTicks = start.UtcTicks;

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _utcTicks, by.Ticks);
}

/// <summary>Wraps a real store and fails the next N deletes, like a transient object-store error.</summary>
public sealed class FlakyBlobStore : IBlobStore
{
    private readonly IBlobStore _inner;
    private int _deletesToFail;

    public FlakyBlobStore(IBlobStore inner) => _inner = inner;

    public void FailNextDeletes(int count) => Volatile.Write(ref _deletesToFail, count);

    public Task WriteAsync(string blobId, ReadOnlyMemory<byte> content, CancellationToken ct) =>
        _inner.WriteAsync(blobId, content, ct);

    public Task<byte[]?> ReadAsync(string blobId, CancellationToken ct) => _inner.ReadAsync(blobId, ct);

    public Task DeleteAsync(string blobId, CancellationToken ct)
    {
        while (true)
        {
            var remaining = Volatile.Read(ref _deletesToFail);
            if (remaining <= 0)
            {
                return _inner.DeleteAsync(blobId, ct);
            }

            if (Interlocked.CompareExchange(ref _deletesToFail, remaining - 1, remaining) == remaining)
            {
                throw new IOException("injected delete failure");
            }
        }
    }

    public Task<IReadOnlyList<BlobInfo>> ListAsync(CancellationToken ct) => _inner.ListAsync(ct);
}

/// <summary>Hands out a fixed list of keys, then repeats the last one. Used to force collisions.</summary>
public sealed class ScriptedKeySource : IKeySource
{
    private readonly string[] _keys;
    private int _next;

    public ScriptedKeySource(int keyLength, params string[] keys)
    {
        KeyLength = keyLength;
        _keys = keys;
    }

    public int KeyLength { get; }

    public string NewKey()
    {
        var index = Math.Min(Interlocked.Increment(ref _next) - 1, _keys.Length - 1);
        return _keys[index];
    }
}
