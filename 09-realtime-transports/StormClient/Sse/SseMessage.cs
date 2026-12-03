namespace StormClient.Sse;

public sealed record SseMessage(string Name, string? Id, string Data);
