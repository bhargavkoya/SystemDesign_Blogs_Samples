namespace RealtimeServer.Models;

public sealed record GateStats(
    long Attempts,
    long Admitted,
    long Rejected,
    int Active,
    int MaxActive,
    int PeakAttemptsPerSecond);
