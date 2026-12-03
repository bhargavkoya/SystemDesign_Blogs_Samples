using System.Text;
using System.Text.Json;

namespace RealtimeServer.Services;

// The SSE wire format is plain text: "field: value" lines, and a blank line ends one event.
public static class SseFormatter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Event(string name, object data, long? id = null, TimeSpan? retry = null)
    {
        var text = new StringBuilder();

        if (retry is { } wait)
        {
            // Tells EventSource how long to wait before it reconnects. Milliseconds.
            text.Append("retry: ").Append((long)wait.TotalMilliseconds).Append('\n');
        }

        if (id is { } eventId)
        {
            // EventSource remembers this and sends it back as the Last-Event-ID header on reconnect.
            text.Append("id: ").Append(eventId).Append('\n');
        }

        text.Append("event: ").Append(name).Append('\n');
        text.Append("data: ").Append(JsonSerializer.Serialize(data, Json)).Append("\n\n");
        return text.ToString();
    }

    // Shed response: no event at all, only the reconnect delay, then the stream ends.
    public static string RetryOnly(TimeSpan retry) =>
        $"retry: {(long)retry.TotalMilliseconds}\n\n";

    // A comment line keeps idle proxies from closing the connection. Clients ignore it.
    public const string Heartbeat = ": keepalive\n\n";
}
