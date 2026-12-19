namespace PasteApi.Storage;

public readonly record struct BlobInfo(string BlobId, DateTimeOffset WrittenAt);

/// <summary>
/// The slice of an object store this service needs. Delete must be safe to call
/// for a blob that is already gone.
/// </summary>
public interface IBlobStore
{
    Task WriteAsync(string blobId, ReadOnlyMemory<byte> content, CancellationToken ct);

    /// <summary>Returns null when the blob does not exist.</summary>
    Task<byte[]?> ReadAsync(string blobId, CancellationToken ct);

    Task DeleteAsync(string blobId, CancellationToken ct);

    /// <summary>
    /// Lists every blob. Fine for a folder; against a real object store this is a
    /// paged, billed listing, which is why the caller runs it rarely.
    /// </summary>
    Task<IReadOnlyList<BlobInfo>> ListAsync(CancellationToken ct);
}
