namespace RealtimeServer.Models;

public sealed record PollResponse(long Cursor, IReadOnlyList<FeedEvent> Events, bool Reset);
