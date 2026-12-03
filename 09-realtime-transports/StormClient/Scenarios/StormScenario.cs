using System.Diagnostics;
using System.Net.Http.Json;
using StormClient.Sse;
using StormClient.Strategies;

namespace StormClient.Scenarios;

// 1. Connect N clients, ramping below the server's admission rate.
// 2. Drop every connection at once (the incident).
// 3. Measure how long until all N are connected again, and what that cost the server.
public sealed class StormScenario(HttpClient http, int clients, int rampPerSecond, ReconnectStrategy strategy)
{
    private int _connected;
    private int _reconnectedSinceDrop;

    public async Task<StormResult> RunAsync(CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await http.PostAsync("/admin/reset-stats", null, ct);

        var workers = new List<Task>(clients);
        var perTick = Math.Max(1, rampPerSecond / 10);
        for (var i = 0; i < clients; i++)
        {
            workers.Add(RunClientAsync(stop.Token));
            if ((i + 1) % perTick == 0)
            {
                await Task.Delay(100, ct);
            }
        }

        await WaitUntilAsync(() => Volatile.Read(ref _connected) == clients, TimeSpan.FromSeconds(120), ct);
        await Task.Delay(1000, ct);

        // From here on we measure only the storm, not the ramp-up.
        await http.PostAsync("/admin/reset-stats", null, ct);
        Volatile.Write(ref _reconnectedSinceDrop, 0);
        var clock = Stopwatch.StartNew();
        await http.PostAsync("/admin/drop", null, ct);

        var recovered = await WaitUntilAsync(
            () => Volatile.Read(ref _reconnectedSinceDrop) >= clients,
            TimeSpan.FromSeconds(120),
            ct);
        var elapsed = clock.Elapsed.TotalSeconds;

        var stats = await http.GetFromJsonAsync<ServerStats>("/stats", ct)
            ?? throw new InvalidOperationException("Empty /stats response.");

        var timeline = await http.GetFromJsonAsync<List<TimelineDto>>("/stats/timeline", ct) ?? [];

        await stop.CancelAsync();
        try
        {
            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException)
        {
            // Expected: every worker was told to stop.
        }

        // Let the server see the sockets close before the next scenario resets its counters.
        await WaitUntilAsync(async () =>
            (await http.GetFromJsonAsync<ServerStats>("/stats", ct))?.Gate.Active == 0,
            TimeSpan.FromSeconds(20),
            ct);

        return new StormResult(
            strategy.Kind.ToString(),
            clients,
            elapsed,
            !recovered,
            stats.Gate.Attempts,
            stats.Gate.Rejected,
            stats.Gate.PeakAttemptsPerSecond,
            timeline);
    }

    private async Task RunClientAsync(CancellationToken ct)
    {
        var attempt = 0;
        int? serverRetryMs = null; // like EventSource, remember the last retry: value across reconnects

        while (!ct.IsCancellationRequested)
        {
            var admitted = false;
            try
            {
                await using var session = await SseSession.OpenAsync(http, null, ct);
                try
                {
                    while (await session.ReadAsync(ct) is { } message)
                    {
                        if (message.Name == "ready" && !admitted)
                        {
                            admitted = true;
                            attempt = 0;
                            Interlocked.Increment(ref _connected);
                            Interlocked.Increment(ref _reconnectedSinceDrop);
                        }
                    }
                }
                finally
                {
                    serverRetryMs = session.RetryMs ?? serverRetryMs;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                // Connection refused or reset: treated like any other failed attempt.
            }

            if (admitted)
            {
                Interlocked.Decrement(ref _connected);
            }

            // A stream that ended without a "ready" event was a shed response. That counts as a failure.
            var delay = strategy.NextDelay(admitted ? 0 : attempt++, serverRetryMs);
            await Task.Delay(delay, ct);
        }
    }

    private static Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken ct) =>
        WaitUntilAsync(() => Task.FromResult(condition()), timeout, ct);

    private static async Task<bool> WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < timeout)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(50, ct);
        }

        return false;
    }
}
