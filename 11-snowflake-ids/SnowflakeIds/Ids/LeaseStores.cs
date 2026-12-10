using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SnowflakeIds.Ids;

// Persists "no ID was ever issued with a timestamp above this value".
public interface ILeaseStore
{
    // 0 when nothing has been persisted yet.
    long Read();
    void Write(long leasedUntilMs);
}

public sealed class FileLeaseStore : ILeaseStore
{
    private readonly string _path;

    public FileLeaseStore(string path) => _path = path;

    public long Read()
    {
        if (!File.Exists(_path))
        {
            return 0;
        }

        string text = File.ReadAllText(_path).Trim();

        // A corrupt lease must stop the process. Treating it as "no lease" would silently turn the protection off.
        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value))
        {
            throw new InvalidDataException($"Lease file '{_path}' does not contain a millisecond timestamp.");
        }

        return value;
    }

    public void Write(long leasedUntilMs)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(leasedUntilMs.ToString(CultureInfo.InvariantCulture));

        using var stream = new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.None);
        stream.Write(bytes, 0, bytes.Length);

        // Flush(true) asks the OS to push the bytes to the device. Without it, a power loss can lose the lease.
        stream.Flush(true);
    }
}

public sealed class MemoryLeaseStore : ILeaseStore
{
    private long _value;

    public int Writes { get; private set; }

    public long Read() => _value;

    public void Write(long leasedUntilMs)
    {
        _value = leasedUntilMs;
        Writes++;
    }
}
