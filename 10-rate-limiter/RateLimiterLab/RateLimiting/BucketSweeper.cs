using Microsoft.Extensions.Options;

namespace RateLimiterLab.RateLimiting;

/// <summary>Periodically drops fully refilled buckets so memory follows the number of recently active clients.</summary>
public sealed class BucketSweeper(
    BucketStore store,
    IOptions<LimiterSettings> options,
    ILogger<BucketSweeper> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SweepIntervalSeconds));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                int removed = store.Sweep();

                if (removed > 0)
                {
                    logger.LogDebug("Evicted {Removed} idle buckets; {Active} remain", removed, store.ActiveBuckets);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }
}
