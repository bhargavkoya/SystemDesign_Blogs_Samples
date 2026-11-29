using ConsistentHashingDemo.Hashing;

namespace ConsistentHashingDemo.Experiments;

/// <summary>
/// Deterministic experiments. The keys are "user:0" .. "user:{n-1}" and the nodes are
/// "cache-01" .. "cache-NN", and every hash is SHA-256, so the same inputs always
/// give the same numbers on any machine.
/// </summary>
public static class RingExperiments
{
    // The server removed in every experiment: the second one, as in the book's example.
    private const string RemovedNode = "cache-02";

    public static RemapReport CompareRemapping(int nodeCount, int keyCount, int virtualNodes)
    {
        var nodes = NodeNames(nodeCount);
        var grown = nodes.Append(NodeName(nodeCount + 1)).ToArray();
        var shrunk = nodes.Where(n => n != RemovedNode).ToArray();
        var keys = KeyNames(keyCount);

        var moduloBefore = Assign(keys, new ModuloRouter(nodes).GetServer);
        var moduloGrown = Assign(keys, new ModuloRouter(grown).GetServer);
        var moduloShrunk = Assign(keys, new ModuloRouter(shrunk).GetServer);

        var ring = BuildRing(nodes, virtualNodes);
        var ringBefore = Assign(keys, ring.GetNode);
        ring.AddNode(NodeName(nodeCount + 1));
        var ringGrown = Assign(keys, ring.GetNode);
        ring.RemoveNode(NodeName(nodeCount + 1));
        ring.RemoveNode(RemovedNode);
        var ringShrunk = Assign(keys, ring.GetNode);

        return new RemapReport(
            nodeCount,
            keyCount,
            virtualNodes,
            Compare(moduloBefore, moduloGrown, removedNode: null, addedNode: NodeName(nodeCount + 1)),
            Compare(ringBefore, ringGrown, removedNode: null, addedNode: NodeName(nodeCount + 1)),
            Compare(moduloBefore, moduloShrunk, RemovedNode, addedNode: null),
            Compare(ringBefore, ringShrunk, RemovedNode, addedNode: null));
    }

    public static SweepReport SweepVirtualNodes(int nodeCount, int keyCount, IEnumerable<int> virtualNodeCounts)
    {
        var nodes = NodeNames(nodeCount);
        var keys = KeyNames(keyCount);
        var rows = new List<SweepRow>();

        foreach (var virtualNodes in virtualNodeCounts)
        {
            var ring = BuildRing(nodes, virtualNodes);
            var before = Assign(keys, ring.GetNode);
            var loadBefore = CountPerNode(before, nodes);

            ring.RemoveNode(RemovedNode);
            var after = Assign(keys, ring.GetNode);
            var survivors = nodes.Where(n => n != RemovedNode).ToArray();
            var loadAfter = CountPerNode(after, survivors);

            var mean = (double)keyCount / nodeCount;
            var variance = loadBefore.Values.Sum(count => Math.Pow(count - mean, 2)) / nodeCount;

            // Measured against the mean load, not the node's own load: a node that started nearly empty
            // would otherwise show a huge percentage for a small absolute change.
            var worstExtraLoad = survivors.Max(n => (loadAfter[n] - loadBefore[n]) * 100.0 / mean);

            var entries = nodeCount * virtualNodes;
            rows.Add(new SweepRow(
                virtualNodes,
                entries,
                entries * 16L,
                Math.Sqrt(variance) * 100.0 / mean,
                loadBefore.Values.Max() / mean,
                worstExtraLoad));
        }

        return new SweepReport(nodeCount, keyCount, rows);
    }

    private static RemapResult Compare(string[] before, string[] after, string? removedNode, string? addedNode)
    {
        var moved = 0;
        var unnecessary = 0;
        for (var i = 0; i < before.Length; i++)
        {
            if (before[i] == after[i])
            {
                continue;
            }

            moved++;

            var forcedByRemoval = removedNode is not null && before[i] == removedNode;
            var wantedByAddition = addedNode is not null && after[i] == addedNode;
            if (!forcedByRemoval && !wantedByAddition)
            {
                unnecessary++;
            }
        }

        return new RemapResult(moved, moved * 100.0 / before.Length, unnecessary);
    }

    private static Dictionary<string, int> CountPerNode(string[] owners, IEnumerable<string> nodes)
    {
        var counts = nodes.ToDictionary(n => n, _ => 0);
        foreach (var owner in owners)
        {
            counts[owner]++;
        }

        return counts;
    }

    private static string[] Assign(string[] keys, Func<string, string> route)
    {
        var owners = new string[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            owners[i] = route(keys[i]);
        }

        return owners;
    }

    private static HashRing BuildRing(IEnumerable<string> nodes, int virtualNodes)
    {
        var ring = new HashRing(virtualNodes);
        foreach (var node in nodes)
        {
            ring.AddNode(node);
        }

        return ring;
    }

    private static string NodeName(int oneBasedIndex) => $"cache-{oneBasedIndex:D2}";

    private static string[] NodeNames(int count) =>
        Enumerable.Range(1, count).Select(NodeName).ToArray();

    private static string[] KeyNames(int count) =>
        Enumerable.Range(0, count).Select(i => $"user:{i}").ToArray();
}
