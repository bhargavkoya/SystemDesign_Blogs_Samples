namespace StormClient.Scenarios;

public sealed record StormResult(
    string Strategy,
    int Clients,
    double RecoverySeconds,
    bool TimedOut,
    long Attempts,
    long Rejected,
    int PeakAttemptsPerSecond,
    IReadOnlyList<TimelineDto> Timeline);
