using PasteApi.Options;
using PasteApi.Storage;

namespace PasteApi.Services;

public readonly record struct SweepResult(int Claimed, int BlobsDeleted, int BlobDeleteFailures, int OrphansReaped, bool OrphanScanRan);

/// <summary>
/// Removes expired pastes in two ordered steps and sweeps up whatever a failure leaves behind.
/// Kept separate from the BackgroundService so a test can call SweepOnceAsync with a fake clock.
/// </summary>
public sealed class ExpiryJanitor
{
    private readonly MetadataStore _meta;
    private readonly IBlobStore _blobs;
    private readonly PasteOptions _options;
    private readonly TimeProvider _time;
    private readonly PasteStats _stats;
    private long _sweepCount;

    public ExpiryJanitor(MetadataStore meta, IBlobStore blobs, PasteOptions options, TimeProvider time, PasteStats stats)
    {
        _meta = meta;
        _blobs = blobs;
        _options = options;
        _time = time;
        _stats = stats;
    }

    public async Task<SweepResult> SweepOnceAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();

        // STEP 1: remove the metadata. From this instant the paste is gone for every reader.
        // The batch is bounded so one sweep never holds the index for long.
        var claimed = _meta.ClaimExpired(now, _options.SweepBatchSize);

        // STEP 2: delete the bytes. If this fails the blob is unreferenced garbage, which is the
        // one inconsistent state we allow. The orphan reaper below collects it later.
        var deleted = 0;
        var failures = 0;
        foreach (var record in claimed)
        {
            try
            {
                await _blobs.DeleteAsync(record.BlobId, ct);
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures++;
                _stats.BlobDeleteFailure();
            }
        }

        _stats.Swept(claimed.Count);
        _stats.SweepRan();

        var reaped = 0;
        var scanRan = false;
        if (Interlocked.Increment(ref _sweepCount) % _options.OrphanScanEverySweeps == 0)
        {
            scanRan = true;
            reaped = await ReapOrphansAsync(now, ct);
        }

        return new SweepResult(claimed.Count, deleted, failures, reaped, scanRan);
    }

    private async Task<int> ReapOrphansAsync(DateTimeOffset now, CancellationToken ct)
    {
        var grace = TimeSpan.FromSeconds(_options.OrphanGraceSeconds);
        var reaped = 0;

        foreach (var blob in await _blobs.ListAsync(ct))
        {
            if (_meta.ReferencesBlob(blob.BlobId))
            {
                continue;
            }

            // A create writes the blob BEFORE it publishes the metadata, so a young blob
            // without metadata may be a request still in flight. The grace period must be
            // longer than the slowest create, or the reaper deletes live content.
            if (now - blob.WrittenAt < grace)
            {
                continue;
            }

            try
            {
                await _blobs.DeleteAsync(blob.BlobId, ct);
                reaped++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _stats.BlobDeleteFailure();
            }
        }

        _stats.OrphansReaped(reaped);
        return reaped;
    }
}
