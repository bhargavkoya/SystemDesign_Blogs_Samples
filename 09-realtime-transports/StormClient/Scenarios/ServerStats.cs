namespace StormClient.Scenarios;

public sealed record GateSnapshot(
    long Attempts,
    long Admitted,
    long Rejected,
    int Active,
    int MaxActive,
    int PeakAttemptsPerSecond);

public sealed record ServerStats(GateSnapshot Gate, int Subscribers, long LastId);
