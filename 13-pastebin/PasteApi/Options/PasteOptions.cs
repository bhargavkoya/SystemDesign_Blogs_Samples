namespace PasteApi.Options;

/// <summary>
/// Every number that trades one risk for another lives here, so the trade-off
/// is visible in one file and changeable without a rebuild.
/// </summary>
public sealed class PasteOptions
{
    // Random bytes in a paste key. 16 bytes = 128 bits = a 22 character URL-safe string.
    public int KeyBytes { get; set; } = 16;

    // How many fresh keys to try when the insert reports a collision before giving up.
    public int MaxKeyAttempts { get; set; } = 5;

    // Hard cap on one paste body. Enforced while reading, not after.
    public int MaxBodyBytes { get; set; } = 262_144;

    // Every paste expires. There is no "never" option, so storage stays bounded.
    public int DefaultTtlSeconds { get; set; } = 86_400;
    public int MinTtlSeconds { get; set; } = 60;
    public int MaxTtlSeconds { get; set; } = 604_800;

    // Expiry sweeper: how often it wakes and how many pastes it removes per batch.
    public int SweepIntervalSeconds { get; set; } = 30;
    public int SweepBatchSize { get; set; } = 500;

    // Orphan reaper: how often (in sweeps) to list blobs, and how old an
    // unreferenced blob must be before it is treated as garbage.
    public int OrphanScanEverySweeps { get; set; } = 20;
    public int OrphanGraceSeconds { get; set; } = 600;

    // Directory that stands in for the object store. Empty = a folder under the temp path.
    public string BlobRoot { get; set; } = "";

    public void Validate()
    {
        if (KeyBytes < 10)
            throw new InvalidOperationException("Paste:KeyBytes must be at least 10 (80 bits); shorter keys can be scanned.");
        if (MaxKeyAttempts < 1)
            throw new InvalidOperationException("Paste:MaxKeyAttempts must be at least 1.");
        if (MaxBodyBytes < 1)
            throw new InvalidOperationException("Paste:MaxBodyBytes must be positive.");
        if (MinTtlSeconds < 1 || MinTtlSeconds > DefaultTtlSeconds || DefaultTtlSeconds > MaxTtlSeconds)
            throw new InvalidOperationException("Paste TTLs must satisfy 1 <= Min <= Default <= Max.");
        if (SweepIntervalSeconds < 1 || SweepBatchSize < 1 || OrphanScanEverySweeps < 1)
            throw new InvalidOperationException("Sweep interval, batch size and orphan scan cadence must be positive.");
        if (OrphanGraceSeconds < 1)
            throw new InvalidOperationException("Paste:OrphanGraceSeconds must be positive.");
    }
}
