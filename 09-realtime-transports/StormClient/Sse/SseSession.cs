using System.Text;

namespace StormClient.Sse;

// A minimal EventSource-style reader: one HTTP response, parsed line by line.
public sealed class SseSession : IAsyncDisposable
{
    private readonly HttpResponseMessage _response;
    private readonly StreamReader _reader;

    private SseSession(HttpResponseMessage response, StreamReader reader)
    {
        _response = response;
        _reader = reader;
    }

    // The last "retry:" value the server sent, in milliseconds.
    public int? RetryMs { get; private set; }

    public static async Task<SseSession> OpenAsync(HttpClient http, long? lastEventId, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/sse");
        if (lastEventId is { } id)
        {
            request.Headers.Add("Last-Event-ID", id.ToString());
        }

        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return new SseSession(response, new StreamReader(stream, Encoding.UTF8));
    }

    // Returns the next dispatched event, or null when the server ends the stream.
    public async Task<SseMessage?> ReadAsync(CancellationToken ct)
    {
        string? name = null;
        string? id = null;
        var data = new StringBuilder();

        while (true)
        {
            var line = await _reader.ReadLineAsync(ct);
            if (line is null)
            {
                return null;
            }

            if (line.Length == 0)
            {
                if (data.Length == 0)
                {
                    // A block with no data (for example only "retry:") dispatches nothing.
                    name = null;
                    id = null;
                    continue;
                }

                return new SseMessage(name ?? "message", id, data.ToString());
            }

            if (line[0] == ':')
            {
                continue; // comment, used as keepalive
            }

            var colon = line.IndexOf(':');
            var field = colon < 0 ? line : line[..colon];
            var value = colon < 0 ? string.Empty : line[(colon + 1)..];
            if (value.StartsWith(' '))
            {
                value = value[1..]; // the format strips exactly one leading space
            }

            switch (field)
            {
                case "event":
                    name = value;
                    break;
                case "id":
                    id = value;
                    break;
                case "data":
                    data.Append(value);
                    break;
                case "retry" when int.TryParse(value, out var milliseconds):
                    RetryMs = milliseconds;
                    break;
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        _reader.Dispose();
        _response.Dispose();
        return ValueTask.CompletedTask;
    }
}
