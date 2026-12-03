using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using RealtimeServer.Models;
using RealtimeServer.Services;

namespace RealtimeServer.Controllers;

[ApiController]
public sealed class WebSocketController(EventHub hub, ConnectionGate gate) : ControllerBase
{
    private const WebSocketCloseStatus TryAgainLater = (WebSocketCloseStatus)1013; // IANA registry

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [HttpGet("/ws")]
    public async Task Connect([FromQuery] long after, CancellationToken ct)
    {
        if (!HttpContext.WebSockets.IsWebSocketRequest)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        // Decision: accept the upgrade even when we are shedding. A browser cannot see the status or
        // headers of a failed handshake, only "closed, code 1006". Accepting lets us send a reason
        // and a wait time. The price is one short-lived socket per rejected attempt.
        using var socket = await HttpContext.WebSockets.AcceptWebSocketAsync();

        if (!gate.TryAdmit())
        {
            await ShedAsync(socket, ct);
            return;
        }

        try
        {
            await ServeAsync(socket, after, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task ShedAsync(WebSocket socket, CancellationToken ct)
    {
        try
        {
            var hint = new { type = "retry", afterMs = (long)gate.NextRetryHint().TotalMilliseconds };
            await SendAsync(socket, hint, ct);
            await socket.CloseOutputAsync(TryAgainLater, "server busy", ct);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // The client already left; there is nobody to tell.
        }
    }

    private async Task ServeAsync(WebSocket socket, long after, CancellationToken ct)
    {
        using var subscription = hub.Subscribe(after, out var replay);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var receiving = DrainIncomingAsync(socket, linked.Token);
        var sending = PumpAsync(socket, subscription, replay, linked.Token);

        await Task.WhenAny(receiving, sending);
        await linked.CancelAsync();

        try
        {
            await Task.WhenAll(receiving, sending);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
        {
            // One side ended; the other was cancelled or hit a broken pipe.
        }

        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var closing = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var status = subscription.EndReason == SubscriptionEnd.SlowConsumer
                ? WebSocketCloseStatus.PolicyViolation
                : WebSocketCloseStatus.EndpointUnavailable;

            try
            {
                await socket.CloseOutputAsync(status, "closing", closing.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException)
            {
                // Peer is gone; the abort below the using handles the rest.
            }
        }
    }

    // A WebSocket must be read continuously, or close frames and pongs are never processed.
    private static async Task DrainIncomingAsync(WebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[256];
        while (!ct.IsCancellationRequested)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }
        }
    }

    private static async Task PumpAsync(WebSocket socket, Subscription subscription, Replay replay, CancellationToken ct)
    {
        await SendAsync(socket, new { type = "ready", cursor = replay.LatestId }, ct);

        if (replay.Gap)
        {
            await SendAsync(socket, new { type = "reset", cursor = replay.LatestId }, ct);
        }

        foreach (var missed in replay.Events)
        {
            await SendAsync(socket, Frame(missed), ct);
        }

        await foreach (var ev in subscription.Reader.ReadAllAsync(ct))
        {
            await SendAsync(socket, Frame(ev), ct);
        }
    }

    private static object Frame(FeedEvent ev) => new { type = "feed", ev.Id, ev.At, ev.Payload };

    private static Task SendAsync(WebSocket socket, object message, CancellationToken ct) =>
        socket.SendAsync(
            JsonSerializer.SerializeToUtf8Bytes(message, Json),
            WebSocketMessageType.Text,
            endOfMessage: true,
            ct);
}
