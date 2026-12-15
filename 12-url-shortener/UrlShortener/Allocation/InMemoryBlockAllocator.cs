using System;
using System.Threading;
using System.Threading.Tasks;

namespace UrlShortener.Allocation;

// Single-process stand-in for the shared counter. Interlocked.Add is the
// "one atomic statement" the real store has to provide.
public sealed class InMemoryBlockAllocator : IBlockAllocator
{
    private long _nextStart = 1; // ID 0 is never issued
    private int _blocksLeased;
    private volatile bool _available = true;

    public int BlocksLeased => Volatile.Read(ref _blocksLeased);

    // Test hook: simulates the shared counter being unreachable.
    public void SetAvailable(bool available) => _available = available;

    public Task<IdBlock> LeaseAsync(int size, CancellationToken cancellationToken)
    {
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));
        if (!_available) throw new AllocatorUnavailableException("The ID allocator is unreachable.");

        var end = Interlocked.Add(ref _nextStart, size);
        Interlocked.Increment(ref _blocksLeased);
        return Task.FromResult(new IdBlock(end - size, size));
    }
}
