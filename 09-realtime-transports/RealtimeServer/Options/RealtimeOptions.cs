using System.ComponentModel.DataAnnotations;

namespace RealtimeServer.Options;

public sealed class RealtimeOptions
{
    public const string Section = "Realtime";

    // How many recent events we keep so a reconnecting client can resume.
    // Memory cost: this many FeedEvent objects, always resident.
    [Range(1, 1_000_000)]
    public int ReplayBufferSize { get; set; } = 1000;

    // Per-connection queue. A client that falls this far behind is closed, not buffered forever.
    [Range(1, 100_000)]
    public int SubscriberQueueSize { get; set; } = 64;

    // New connections the server will accept per second (token bucket, burst = one second's worth).
    [Range(1, 1_000_000)]
    public int MaxConnectsPerSecond { get; set; } = 300;

    [Range(1, 1_000_000)]
    public int MaxConcurrentConnections { get; set; } = 50_000;

    // The server picks a random wait in [Min, Max] seconds and hands it to rejected or dropped clients.
    [Range(1, 600)]
    public int RetryHintMinSeconds { get; set; } = 1;

    [Range(1, 600)]
    public int RetryHintMaxSeconds { get; set; } = 10;

    public TimeSpan LongPollTimeout { get; set; } = TimeSpan.FromSeconds(25);

    public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(15);
}
