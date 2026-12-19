namespace PasteApi.Services;

/// <summary>Counters for the things an operator needs to see when the sweeper falls behind.</summary>
public sealed class PasteStats
{
    private long _created, _readHit, _readMalformed, _readUnknown, _readExpiredBeforeSweep,
        _readMissingBlob, _keyCollisions, _swept, _blobDeleteFailures, _orphansReaped, _sweeps;

    public void Created() => Interlocked.Increment(ref _created);
    public void ReadHit() => Interlocked.Increment(ref _readHit);
    public void ReadMalformed() => Interlocked.Increment(ref _readMalformed);
    public void ReadUnknown() => Interlocked.Increment(ref _readUnknown);
    public void ReadExpiredBeforeSweep() => Interlocked.Increment(ref _readExpiredBeforeSweep);
    public void ReadMissingBlob() => Interlocked.Increment(ref _readMissingBlob);
    public void KeyCollision() => Interlocked.Increment(ref _keyCollisions);
    public void Swept(int count) => Interlocked.Add(ref _swept, count);
    public void BlobDeleteFailure() => Interlocked.Increment(ref _blobDeleteFailures);
    public void OrphansReaped(int count) => Interlocked.Add(ref _orphansReaped, count);
    public void SweepRan() => Interlocked.Increment(ref _sweeps);

    public StatsSnapshot Snapshot() => new(
        Interlocked.Read(ref _created),
        Interlocked.Read(ref _readHit),
        Interlocked.Read(ref _readMalformed),
        Interlocked.Read(ref _readUnknown),
        Interlocked.Read(ref _readExpiredBeforeSweep),
        Interlocked.Read(ref _readMissingBlob),
        Interlocked.Read(ref _keyCollisions),
        Interlocked.Read(ref _swept),
        Interlocked.Read(ref _blobDeleteFailures),
        Interlocked.Read(ref _orphansReaped),
        Interlocked.Read(ref _sweeps));
}

public sealed record StatsSnapshot(
    long Created,
    long ReadHit,
    long ReadMalformed,
    long ReadUnknown,
    long ReadExpiredBeforeSweep,
    long ReadMissingBlob,
    long KeyCollisions,
    long Swept,
    long BlobDeleteFailures,
    long OrphansReaped,
    long Sweeps);
