namespace ConsistentHashingDemo.Hashing;

/// <summary>
/// A consistent hash ring with virtual nodes.
///
/// Reads (GetNode, GetPreferenceList) take no lock. They read one immutable snapshot.
/// Writes (AddNode, RemoveNode) build a complete new snapshot under a lock and swap it in.
/// A lookup therefore sees the ring either entirely before or entirely after a topology change,
/// never a half-built ring.
/// </summary>
public sealed class HashRing
{
    private sealed class Snapshot
    {
        public static readonly Snapshot Empty = new([], [], []);

        public Snapshot(ulong[] positions, string[] owners, string[] nodes)
        {
            Positions = positions; // sorted ascending, one entry per virtual node
            Owners = owners;       // Owners[i] is the physical node that owns Positions[i]
            Nodes = nodes;         // physical node names, sorted
        }

        public ulong[] Positions { get; }
        public string[] Owners { get; }
        public string[] Nodes { get; }
    }

    private readonly int _virtualNodesPerNode;
    private readonly object _writeGate = new();
    private Snapshot _snapshot = Snapshot.Empty;

    public HashRing(int virtualNodesPerNode)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(virtualNodesPerNode, 1);
        _virtualNodesPerNode = virtualNodesPerNode;
    }

    public int VirtualNodesPerNode => _virtualNodesPerNode;

    public IReadOnlyList<string> Nodes => Volatile.Read(ref _snapshot).Nodes;

    /// <summary>Total points on the ring. This is the memory cost you pay for balance.</summary>
    public int RingEntries => Volatile.Read(ref _snapshot).Positions.Length;

    /// <returns>false if the node was already on the ring.</returns>
    public bool AddNode(string node)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(node);

        lock (_writeGate)
        {
            var current = _snapshot;
            if (Array.IndexOf(current.Nodes, node) >= 0)
            {
                return false;
            }

            var entries = new List<(ulong Position, string Owner)>(current.Positions.Length + _virtualNodesPerNode);
            for (var i = 0; i < current.Positions.Length; i++)
            {
                entries.Add((current.Positions[i], current.Owners[i]));
            }

            for (var replica = 0; replica < _virtualNodesPerNode; replica++)
            {
                // "node#replica" gives every virtual node its own stable position.
                entries.Add((KeyHasher.Hash64($"{node}#{replica}"), node));
            }

            Publish(entries, current.Nodes.Append(node));
            return true;
        }
    }

    /// <returns>false if the node was not on the ring.</returns>
    public bool RemoveNode(string node)
    {
        lock (_writeGate)
        {
            var current = _snapshot;
            if (Array.IndexOf(current.Nodes, node) < 0)
            {
                return false;
            }

            var entries = new List<(ulong Position, string Owner)>(current.Positions.Length);
            for (var i = 0; i < current.Positions.Length; i++)
            {
                if (!string.Equals(current.Owners[i], node, StringComparison.Ordinal))
                {
                    entries.Add((current.Positions[i], current.Owners[i]));
                }
            }

            Publish(entries, current.Nodes.Where(n => n != node));
            return true;
        }
    }

    /// <summary>The node that owns the key: the first virtual node clockwise from the key's position.</summary>
    /// <exception cref="InvalidOperationException">The ring has no nodes.</exception>
    public string GetNode(string key)
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot.Positions.Length == 0)
        {
            throw new InvalidOperationException("The ring has no nodes.");
        }

        return snapshot.Owners[FirstIndexAtOrAfter(snapshot.Positions, KeyHasher.Hash64(key))];
    }

    /// <summary>
    /// The owner plus the next distinct physical nodes clockwise, for replication.
    /// Virtual nodes of a node already chosen are skipped, otherwise "3 replicas"
    /// could land on one machine.
    /// </summary>
    public IReadOnlyList<string> GetPreferenceList(string key, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot.Positions.Length == 0)
        {
            throw new InvalidOperationException("The ring has no nodes.");
        }

        var wanted = Math.Min(count, snapshot.Nodes.Length);
        var chosen = new List<string>(wanted);
        var start = FirstIndexAtOrAfter(snapshot.Positions, KeyHasher.Hash64(key));

        for (var step = 0; step < snapshot.Positions.Length && chosen.Count < wanted; step++)
        {
            var owner = snapshot.Owners[(start + step) % snapshot.Positions.Length];
            if (!chosen.Contains(owner))
            {
                chosen.Add(owner);
            }
        }

        return chosen;
    }

    private void Publish(List<(ulong Position, string Owner)> entries, IEnumerable<string> nodes)
    {
        // Two virtual nodes can, very rarely, hash to the same position. Breaking the tie by name
        // keeps the ordering deterministic, so every process that builds this ring builds the same ring.
        entries.Sort(static (a, b) =>
        {
            var byPosition = a.Position.CompareTo(b.Position);
            return byPosition != 0 ? byPosition : string.CompareOrdinal(a.Owner, b.Owner);
        });

        var positions = new ulong[entries.Count];
        var owners = new string[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            positions[i] = entries[i].Position;
            owners[i] = entries[i].Owner;
        }

        var sortedNodes = nodes.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Volatile.Write(ref _snapshot, new Snapshot(positions, owners, sortedNodes));
    }

    // Binary search for the first position >= target. Past the end means "wrap to the start of the ring".
    private static int FirstIndexAtOrAfter(ulong[] positions, ulong target)
    {
        var low = 0;
        var high = positions.Length;
        while (low < high)
        {
            var mid = low + ((high - low) / 2);
            if (positions[mid] < target)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        return low == positions.Length ? 0 : low;
    }
}
