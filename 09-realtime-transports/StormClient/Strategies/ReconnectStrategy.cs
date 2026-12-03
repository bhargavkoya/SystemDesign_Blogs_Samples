namespace StormClient.Strategies;

public sealed class ReconnectStrategy(StrategyKind kind, TimeSpan baseDelay, TimeSpan cap)
{
    public StrategyKind Kind => kind;

    // attempt is 0 for the first retry after a successful connection ended, then 1, 2, 3 ... while still failing.
    // serverRetryMs is the last retry: value the server sent, if any.
    public TimeSpan NextDelay(int attempt, int? serverRetryMs)
    {
        var ceiling = TimeSpan.FromTicks(Math.Min(cap.Ticks, baseDelay.Ticks * (1L << Math.Min(attempt, 20))));

        return kind switch
        {
            StrategyKind.Immediate => TimeSpan.FromMilliseconds(100),
            StrategyKind.Fixed => baseDelay,
            StrategyKind.Exponential => ceiling,
            StrategyKind.FullJitter => TimeSpan.FromTicks(Random.Shared.NextInt64(ceiling.Ticks + 1)),
            StrategyKind.ServerHint => serverRetryMs is { } ms ? TimeSpan.FromMilliseconds(ms) : baseDelay,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }
}
