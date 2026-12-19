namespace PasteApi.Storage;

/// <summary>
/// A folder standing in for an object store. A write goes to a .tmp file and is
/// then renamed, so a reader never sees half a blob. The write time is stamped from
/// the injected clock so the orphan reaper and the tests agree on what "old" means.
/// </summary>
public sealed class FileBlobStore : IBlobStore
{
    private readonly string _root;
    private readonly TimeProvider _time;

    public FileBlobStore(string root, TimeProvider time)
    {
        _root = root;
        _time = time;
        Directory.CreateDirectory(_root);
    }

    public async Task WriteAsync(string blobId, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        var finalPath = PathFor(blobId, ".blob");
        var tempPath = PathFor(blobId, ".tmp");

        await File.WriteAllBytesAsync(tempPath, content.ToArray(), ct);
        File.SetLastWriteTimeUtc(tempPath, _time.GetUtcNow().UtcDateTime);
        File.Move(tempPath, finalPath, overwrite: false);
    }

    public async Task<byte[]?> ReadAsync(string blobId, CancellationToken ct)
    {
        try
        {
            return await File.ReadAllBytesAsync(PathFor(blobId, ".blob"), ct);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public Task DeleteAsync(string blobId, CancellationToken ct)
    {
        // File.Delete does not throw when the file is missing, which gives us the
        // idempotent delete the janitor relies on. Both extensions are removed so a
        // crashed write leaves nothing behind once it is reaped.
        File.Delete(PathFor(blobId, ".blob"));
        File.Delete(PathFor(blobId, ".tmp"));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<BlobInfo>> ListAsync(CancellationToken ct)
    {
        var result = new List<BlobInfo>();
        foreach (var path in Directory.EnumerateFiles(_root))
        {
            ct.ThrowIfCancellationRequested();
            var ext = Path.GetExtension(path);
            if (ext != ".blob" && ext != ".tmp")
            {
                continue;
            }

            var written = new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
            result.Add(new BlobInfo(Path.GetFileNameWithoutExtension(path), written));
        }

        return Task.FromResult<IReadOnlyList<BlobInfo>>(result);
    }

    private string PathFor(string blobId, string extension)
    {
        // BlobId is a GUID we generated, never user input. Checked anyway: a cheap
        // guard keeps a future bug from turning into a path traversal.
        if (blobId.Length != 32 || !blobId.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Blob id must be 32 hex characters.", nameof(blobId));
        }

        return Path.Combine(_root, blobId + extension);
    }
}
