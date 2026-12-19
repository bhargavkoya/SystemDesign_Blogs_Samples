namespace PasteApi.Domain;

/// <summary>
/// The metadata row. The public Key is what appears in the URL; BlobId is where the
/// bytes live. They are different values on purpose: the key never touches the
/// file system, so a crafted key cannot become a path.
/// </summary>
public sealed record PasteRecord(
    string Key,
    string BlobId,
    long SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt)
{
    // Expiry is exclusive on the upper edge: at exactly ExpiresAt the paste is gone.
    public bool IsExpiredAt(DateTimeOffset now) => now >= ExpiresAt;
}

public sealed record PasteContent(byte[] Bytes, DateTimeOffset ExpiresAt);

public sealed record CreatedPaste(string Key, DateTimeOffset ExpiresAt);

public sealed class KeyAllocationException : Exception
{
    public KeyAllocationException(int attempts)
        : base($"Could not allocate a unique key after {attempts} attempts.") { }
}
