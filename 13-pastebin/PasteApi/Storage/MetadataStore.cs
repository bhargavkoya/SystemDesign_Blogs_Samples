using System.Collections.Concurrent;
using PasteApi.Domain;

namespace PasteApi.Storage;

/// <summary>
/// Stand-in for the metadata database: a unique index on Key and an index on ExpiresAt.
/// In production this is a table with a unique constraint and an index on expires_at.
/// </summary>
public sealed class MetadataStore
{
    private readonly ConcurrentDictionary<string, PasteRecord> _byKey = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _blobIds = new(StringComparer.Ordinal);
    private readonly SortedSet<(DateTimeOffset ExpiresAt, string Key)> _byExpiry = new(new ExpiryOrder());
    private readonly object _expiryGate = new();

    public int Count => _byKey.Count;

    /// <summary>The unique constraint: returns false when the key is already taken.</summary>
    public bool TryAdd(PasteRecord record)
    {
        if (!_byKey.TryAdd(record.Key, record))
        {
            return false;
        }

        _blobIds[record.BlobId] = 0;
        lock (_expiryGate)
        {
            _byExpiry.Add((record.ExpiresAt, record.Key));
        }

        return true;
    }

    public bool TryGet(string key, out PasteRecord? record)
    {
        var found = _byKey.TryGetValue(key, out var value);
        record = value;
        return found;
    }

    public bool ReferencesBlob(string blobId) => _blobIds.ContainsKey(blobId);

    public int CountExpiredAt(DateTimeOffset now)
    {
        lock (_expiryGate)
        {
            return _byExpiry.TakeWhile(e => e.ExpiresAt <= now).Count();
        }
    }

    /// <summary>
    /// Removes up to <paramref name="max"/> expired rows in one step and returns them.
    /// Doing the lookup and the removal under one lock means two sweepers can never
    /// claim the same row. In SQL this is DELETE ... OUTPUT/RETURNING over a bounded batch.
    /// </summary>
    public IReadOnlyList<PasteRecord> ClaimExpired(DateTimeOffset now, int max)
    {
        var claimed = new List<PasteRecord>();
        lock (_expiryGate)
        {
            while (claimed.Count < max && _byExpiry.Count > 0 && _byExpiry.Min.ExpiresAt <= now)
            {
                var head = _byExpiry.Min;
                _byExpiry.Remove(head);
                if (_byKey.TryRemove(head.Key, out var record))
                {
                    _blobIds.TryRemove(record.BlobId, out _);
                    claimed.Add(record);
                }
            }
        }

        return claimed;
    }

    private sealed class ExpiryOrder : IComparer<(DateTimeOffset ExpiresAt, string Key)>
    {
        public int Compare((DateTimeOffset ExpiresAt, string Key) x, (DateTimeOffset ExpiresAt, string Key) y)
        {
            var byTime = x.ExpiresAt.CompareTo(y.ExpiresAt);
            return byTime != 0 ? byTime : string.CompareOrdinal(x.Key, y.Key);
        }
    }
}
