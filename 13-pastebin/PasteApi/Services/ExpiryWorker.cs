using PasteApi.Options;

namespace PasteApi.Services;

public sealed class ExpiryWorker : BackgroundService
{
    private readonly ExpiryJanitor _janitor;
    private readonly PasteOptions _options;
    private readonly ILogger<ExpiryWorker> _logger;

    public ExpiryWorker(ExpiryJanitor janitor, PasteOptions options, ILogger<ExpiryWorker> logger)
    {
        _janitor = janitor;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.SweepIntervalSeconds));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RunOneRoundAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown requested. Nothing to clean up: a half-finished sweep is safe by design.
        }
    }

    private async Task RunOneRoundAsync(CancellationToken ct)
    {
        try
        {
            // Drain: a full batch means more may be waiting, so go again at once instead of
            // sleeping a whole interval. Without this, capacity is batch / interval, and a
            // burst of expiries can outrun it.
            bool moreWaiting;
            do
            {
                var result = await _janitor.SweepOnceAsync(ct);
                moreWaiting = result.Claimed >= _options.SweepBatchSize;

                if (result.Claimed > 0 || result.OrphansReaped > 0 || result.BlobDeleteFailures > 0)
                {
                    _logger.LogInformation(
                        "Sweep: claimed {Claimed}, blobs deleted {Deleted}, delete failures {Failures}, orphans reaped {Orphans}",
                        result.Claimed, result.BlobsDeleted, result.BlobDeleteFailures, result.OrphansReaped);
                }
            }
            while (moreWaiting && !ct.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Never let an exception escape ExecuteAsync. The hosted-services page I read does
            // not say what the host does with one, so the loop handles it and tries again next tick.
            _logger.LogError(ex, "Sweep round failed; the next tick will try again.");
        }
    }
}
