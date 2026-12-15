using System;
using System.Threading;
using System.Threading.Tasks;

namespace UrlShortener.Allocation;

public readonly record struct IdBlock(long Start, int Count);

public sealed class AllocatorUnavailableException : Exception
{
    public AllocatorUnavailableException(string message) : base(message) { }
}

// Hands out disjoint ranges of IDs. In production this is one atomic statement
// against shared state, for example a counter row in the database
// (UPDATE ... SET next = next + @size RETURNING next - @size) or Redis INCRBY.
public interface IBlockAllocator
{
    Task<IdBlock> LeaseAsync(int size, CancellationToken cancellationToken);
}
