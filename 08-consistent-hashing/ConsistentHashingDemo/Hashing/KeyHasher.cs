using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ConsistentHashingDemo.Hashing;

/// <summary>
/// Maps a string to a 64-bit position. The result must be identical on every machine,
/// every process and every restart, so string.GetHashCode() and HashCode are out:
/// both are randomized per process in .NET.
/// SHA-256 is slower than a non-cryptographic hash, but it ships with the runtime
/// and spreads positions evenly, which is what the ring needs.
/// </summary>
public static class KeyHasher
{
    public static ulong Hash64(string value)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(value), digest);

        // The first 8 bytes of a SHA-256 digest are uniformly distributed enough for a ring.
        return BinaryPrimitives.ReadUInt64BigEndian(digest);
    }
}
