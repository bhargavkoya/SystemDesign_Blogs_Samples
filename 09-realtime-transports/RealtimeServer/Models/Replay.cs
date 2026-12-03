namespace RealtimeServer.Models;

// What a (re)connecting client missed.
// Gap = true means the client's cursor is outside what we kept (or from a previous server run):
// it must reload full state instead of trusting a partial replay.
public sealed record Replay(IReadOnlyList<FeedEvent> Events, bool Gap, long LatestId);
