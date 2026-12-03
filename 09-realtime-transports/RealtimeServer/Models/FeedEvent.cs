namespace RealtimeServer.Models;

public sealed record FeedEvent(long Id, DateTimeOffset At, string Payload);
