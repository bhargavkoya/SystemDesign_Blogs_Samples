using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using StormClient.Sse;

namespace StormClient.Scenarios;

// Run the server with Realtime__MaxConnectsPerSecond=1 and Realtime__LongPollTimeout=00:00:02.
// One request takes the only token; the next one per transport must be shed, each in its own way.
public sealed class ShedScenario(HttpClient http, Uri baseUri)
{
    private int _failures;

    public async Task<int> RunAsync(CancellationToken ct)
    {
        // Takes the single token and holds it for the long-poll timeout.
        var holder = http.GetAsync("/poll?after=0", ct);
        await Task.Delay(200, ct);

        using var pollResponse = await http.GetAsync("/poll?after=0", ct);
        var retryAfter = pollResponse.Headers.RetryAfter?.Delta;
        Check("Long poll is shed with 503 and a Retry-After header",
            pollResponse.StatusCode == HttpStatusCode.ServiceUnavailable && retryAfter is not null,
            $"status {(int)pollResponse.StatusCode}, Retry-After {retryAfter?.TotalSeconds}s");

        await using (var session = await SseSession.OpenAsync(http, null, ct))
        {
            var first = await session.ReadAsync(ct);
            Check("SSE is shed with 200, a retry: line and no events",
                first is null && session.RetryMs is not null,
                $"first event {(first is null ? "none" : first.Name)}, retry {session.RetryMs} ms");
        }

        using var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        await socket.ConnectAsync(new UriBuilder(baseUri) { Scheme = "ws", Path = "/ws" }.Uri, ct);
        var buffer = new byte[1024];
        var hint = await socket.ReceiveAsync(buffer, ct);
        using var json = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, hint.Count));
        var closing = await socket.ReceiveAsync(buffer, ct);
        Check("WebSocket is shed with a retry message, then close code 1013",
            json.RootElement.GetProperty("type").GetString() == "retry" && (int?)closing.CloseStatus == 1013,
            $"message {json.RootElement}, close {(int?)closing.CloseStatus}");

        await holder;
        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
        return _failures;
    }

    private void Check(string name, bool ok, string detail)
    {
        if (!ok)
        {
            _failures++;
        }

        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}  [{detail}]");
    }
}
