namespace StormClient.Scenarios;

public sealed record EventDto(long Id, string Payload);

public sealed record PollDto(long Cursor, List<EventDto> Events, bool Reset);
