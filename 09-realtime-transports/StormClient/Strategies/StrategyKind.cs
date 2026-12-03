namespace StormClient.Strategies;

public enum StrategyKind
{
    Immediate,   // reconnect after 100 ms, every time
    Fixed,       // reconnect after a constant 1 s
    Exponential, // 1 s, 2 s, 4 s ... capped, no randomness
    FullJitter,  // random wait between 0 and the exponential ceiling
    ServerHint,  // wait whatever the last "retry:" from the server said (native EventSource behaviour)
}
