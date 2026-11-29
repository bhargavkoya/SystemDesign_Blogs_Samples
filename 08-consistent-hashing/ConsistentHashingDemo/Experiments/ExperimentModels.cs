namespace ConsistentHashingDemo.Experiments;

/// <summary>What happened to the keys when the pool changed by one server.</summary>
/// <param name="KeysMoved">Keys whose owning server name changed.</param>
/// <param name="MovedPercent">KeysMoved as a share of all keys.</param>
/// <param name="UnnecessaryMoves">
/// Keys that did not have to move. When a server is removed, keys on it must move, so they are not counted.
/// When a server is added, keys that move to the new server are the point of adding it, so they are not counted either.
/// What is left is churn that bought nothing.
/// </param>
public sealed record RemapResult(int KeysMoved, double MovedPercent, int UnnecessaryMoves);

public sealed record RemapReport(
    int Nodes,
    int Keys,
    int VirtualNodesPerNode,
    RemapResult ModuloAddOneServer,
    RemapResult RingAddOneServer,
    RemapResult ModuloRemoveOneServer,
    RemapResult RingRemoveOneServer);

/// <summary>One row of the virtual-node sweep.</summary>
/// <param name="StdDevPercentOfMean">Standard deviation of keys per node, as a percentage of the mean.</param>
/// <param name="MaxOverMean">Load of the busiest node divided by the average load.</param>
/// <param name="WorstSurvivorExtraLoadPercentOfMean">
/// After one node is removed, the most extra keys any surviving node absorbs, as a percentage of the
/// mean per-node load before the removal. A perfectly even split over 9 survivors would be about 11.1.
/// </param>
/// <param name="EstimatedRingBytes">Positions (8 bytes) plus owner references (8 bytes) per ring entry.</param>
public sealed record SweepRow(
    int VirtualNodesPerNode,
    int RingEntries,
    long EstimatedRingBytes,
    double StdDevPercentOfMean,
    double MaxOverMean,
    double WorstSurvivorExtraLoadPercentOfMean);

public sealed record SweepReport(int Nodes, int Keys, IReadOnlyList<SweepRow> Rows);
