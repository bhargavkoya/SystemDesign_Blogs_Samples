using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using StormClient.Sse;

namespace StormClient.Scenarios;

// Run the server with Realtime__ReplayBufferSize=50 so the "cursor too old" case is reachable.
public sealed class SmokeScenario(HttpClient http, Uri baseUri)
{
    private int _failures;

    public async Task<int> RunAsync(CancellationToken ct)
    {
        await http.PostAsync("/publish?count=5&payload=seed", null, ct);
        var cursor = (await http.GetFromJsonAsync<PollDto>("/poll", ct))!.Cursor;
        long[] expected = [cursor + 1, cursor + 2, cursor + 3];

        // All three transports connected first, then three events published.
        var sseReady = new TaskCompletionSource();
        var wsReady = new TaskCompletionSource();
        var sse = ReadSseFeedsAsync(null, 3, sseReady, ct);
        var ws = ReadWebSocketFeedsAsync(0, 3, wsReady, ct);
        var poll = LongPollUntilAsync(cursor, 3, ct);
        await Task.WhenAll(sseReady.Task, wsReady.Task);
        await http.PostAsync("/publish?count=3&payload=live", null, ct);

        Check("SSE delivers ids in order", (await sse).SequenceEqual(expected), (await sse));
        Check("WebSocket delivers ids in order", (await ws).SequenceEqual(expected), (await ws));
        Check("Long poll delivers ids in order", (await poll).SequenceEqual(expected), (await poll));

        // Resume: pretend the connection dropped after the first event.
        var resumed = await ReadSseFeedsAsync(cursor + 1, 2, null, ct);
        Check("SSE resume with Last-Event-ID replays only the missed events",
            resumed.SequenceEqual([cursor + 2, cursor + 3]), resumed);

        // Gap: a cursor from a previous server run (ahead of anything we have).
        Check("SSE cursor from another run -> reset", await SseSeesResetAsync(999_999, ct), []);
        Check("Long poll cursor from another run -> reset", (await GetPollAsync(999_999, ct)).Reset, []);

        // Gap: a cursor older than the replay buffer (needs ReplayBufferSize=50).
        await http.PostAsync("/publish?count=60&payload=flood", null, ct);
        Check("SSE cursor older than the buffer -> reset", await SseSeesResetAsync(cursor + 3, ct), []);

        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
        return _failures;
    }

    private void Check(string name, bool ok, IEnumerable<long> detail)
    {
        if (!ok)
        {
            _failures++;
        }

        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}  {(ok ? string.Empty : "got [" + string.Join(", ", detail) + "]")}");
    }

    private async Task<PollDto> GetPollAsync(long after, CancellationToken ct) =>
        (await http.GetFromJsonAsync<PollDto>($"/poll?after={after}", ct))!;

    private async Task<List<long>> LongPollUntilAsync(long cursor, int count, CancellationToken ct)
    {
        var ids = new List<long>();
        while (ids.Count < count)
        {
            var response = await GetPollAsync(cursor, ct); // each call is a fresh request: that is long polling
            ids.AddRange(response.Events.Select(e => e.Id));
            cursor = response.Cursor;
        }

        return ids;
    }

    private async Task<List<long>> ReadSseFeedsAsync(long? lastEventId, int count, TaskCompletionSource? ready, CancellationToken ct)
    {
        var ids = new List<long>();
        await using var session = await SseSession.OpenAsync(http, lastEventId, ct);
        while (ids.Count < count && await session.ReadAsync(ct) is { } message)
        {
            if (message.Name == "ready")
            {
                ready?.TrySetResult();
            }
            else if (message.Name == "feed")
            {
                ids.Add(long.Parse(message.Id!));
            }
        }

        return ids;
    }

    private async Task<bool> SseSeesResetAsync(long lastEventId, CancellationToken ct)
    {
        await using var session = await SseSession.OpenAsync(http, lastEventId, ct);
        while (await session.ReadAsync(ct) is { } message)
        {
            if (message.Name == "reset")
            {
                return true;
            }

            if (message.Name == "feed")
            {
                return false;
            }
        }

        return false;
    }

    private async Task<List<long>> ReadWebSocketFeedsAsync(long after, int count, TaskCompletionSource ready, CancellationToken ct)
    {
        var ids = new List<long>();
        using var socket = new ClientWebSocket();
        socket.Options.Proxy = null;
        var uri = new UriBuilder(baseUri) { Scheme = "ws", Path = "/ws", Query = $"after={after}" }.Uri;
        await socket.ConnectAsync(uri, ct);

        var buffer = new byte[4096];
        while (ids.Count < count)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            using var json = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, result.Count));
            var type = json.RootElement.GetProperty("type").GetString();
            if (type == "ready")
            {
                ready.TrySetResult();
            }
            else if (type == "feed")
            {
                ids.Add(json.RootElement.GetProperty("id").GetInt64());
            }
        }

        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", ct);
        return ids;
    }
}
