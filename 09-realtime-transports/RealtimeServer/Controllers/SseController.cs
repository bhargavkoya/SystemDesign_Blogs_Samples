using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RealtimeServer.Models;
using RealtimeServer.Options;
using RealtimeServer.Services;

namespace RealtimeServer.Controllers;

[ApiController]
public sealed class SseController(
    EventHub hub,
    ConnectionGate gate,
    IOptions<RealtimeOptions> options) : ControllerBase
{
    [HttpGet("/sse")]
    public async Task Stream(CancellationToken ct)
    {
        Response.Headers.ContentType = "text/event-stream";
        Response.Headers.CacheControl = "no-cache";
        Response.Headers["X-Accel-Buffering"] = "no"; // tell nginx-style proxies not to buffer the stream

        if (!gate.TryAdmit())
        {
            // Decision: shed with 200, not 503. A native EventSource treats any non-200 as a permanent
            // failure and never reconnects. A 200 that ends after one retry: line makes the browser
            // wait exactly that long and come back.
            await Response.WriteAsync(SseFormatter.RetryOnly(gate.NextRetryHint()), ct);
            return;
        }

        try
        {
            var lastEventId = long.TryParse(Request.Headers["Last-Event-ID"], out var parsed) ? parsed : 0;
            using var subscription = hub.Subscribe(lastEventId, out var replay);

            // The retry: value is chosen per connection. When the server later dies, these clients
            // already hold different waits, so the herd is spread before it even forms.
            await Write(SseFormatter.Event("ready", new { cursor = replay.LatestId }, retry: gate.NextRetryHint()), ct);

            if (replay.Gap)
            {
                await Write(SseFormatter.Event("reset", new { cursor = replay.LatestId }), ct);
            }

            foreach (var missed in replay.Events)
            {
                await Write(FormatFeed(missed), ct);
            }

            while (true)
            {
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(ct);
                heartbeat.CancelAfter(options.Value.HeartbeatInterval);

                try
                {
                    if (!await subscription.Reader.WaitToReadAsync(heartbeat.Token))
                    {
                        return; // queue completed: dropped by the server or closed as a slow consumer
                    }

                    while (subscription.Reader.TryRead(out var ev))
                    {
                        await Write(FormatFeed(ev), ct);
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    await Write(SseFormatter.Heartbeat, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The client went away. Nothing to clean up beyond the finally block.
        }
        finally
        {
            gate.Release();
        }
    }

    private static string FormatFeed(FeedEvent ev) =>
        SseFormatter.Event("feed", new { ev.Id, ev.At, ev.Payload }, id: ev.Id);

    private async Task Write(string frame, CancellationToken ct)
    {
        await Response.WriteAsync(frame, ct);
        await Response.Body.FlushAsync(ct); // without the flush, small events sit in a buffer
    }
}
