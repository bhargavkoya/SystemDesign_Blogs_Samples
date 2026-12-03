using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RealtimeServer.Models;
using RealtimeServer.Options;
using RealtimeServer.Services;

namespace RealtimeServer.Controllers;

[ApiController]
public sealed class LongPollController(
    EventHub hub,
    ConnectionGate gate,
    IOptions<RealtimeOptions> options) : ControllerBase
{
    private const int MaxEventsPerResponse = 100;

    // GET /poll            -> returns the current cursor immediately (no waiting)
    // GET /poll?after=42   -> returns events with id > 42, waiting up to LongPollTimeout for one
    [HttpGet("/poll")]
    public async Task<IActionResult> Poll([FromQuery] long? after, CancellationToken ct)
    {
        if (after is null)
        {
            return Ok(new PollResponse(hub.LastId, [], false));
        }

        // Every poll is a brand-new HTTP request, so every poll passes the gate.
        // fetch() can read the status and Retry-After header, so a 503 works for this transport.
        if (!gate.TryAdmit())
        {
            // Retry-After is whole seconds, so round up rather than tell the client to come back early.
            Response.Headers.RetryAfter = ((int)Math.Ceiling(gate.NextRetryHint().TotalSeconds)).ToString();
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        try
        {
            using var subscription = hub.Subscribe(after.Value, out var replay);

            if (replay.Gap)
            {
                // The cursor is too old (or from another server run). Tell the client to reload state.
                return Ok(new PollResponse(replay.LatestId, [], true));
            }

            if (replay.Events.Count > 0)
            {
                return Ok(new PollResponse(replay.Events[^1].Id, replay.Events, false));
            }

            var events = new List<FeedEvent>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(options.Value.LongPollTimeout);

            try
            {
                if (await subscription.Reader.WaitToReadAsync(timeout.Token))
                {
                    while (events.Count < MaxEventsPerResponse && subscription.Reader.TryRead(out var ev))
                    {
                        events.Add(ev);
                    }
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Our own timeout fired. This is the normal "nothing happened" answer, not an error.
            }

            var cursor = events.Count > 0 ? events[^1].Id : after.Value;
            return Ok(new PollResponse(cursor, events, false));
        }
        finally
        {
            gate.Release();
        }
    }
}
