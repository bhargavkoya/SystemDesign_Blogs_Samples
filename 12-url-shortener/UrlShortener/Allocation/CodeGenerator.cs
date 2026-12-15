using System;
using System.Threading;
using System.Threading.Tasks;
using UrlShortener.Codes;

namespace UrlShortener.Allocation;

// One per service instance. Serves IDs from a leased block in memory and goes
// back to the allocator only when the block runs out.
//
// Decision: if the allocator is unreachable at a block boundary, the call fails.
// The instance never invents IDs on its own: a local fallback counter is exactly
// how two instances end up issuing the same code.
public sealed class CodeGenerator
{
    private readonly IBlockAllocator _allocator;
    private readonly int _blockSize;
    private readonly object _gate = new();                       // guards _next and _end; never held across an await
    private readonly SemaphoreSlim _refillGate = new(1, 1);      // one refill at a time
    private long _next;
    private long _end;                                           // exclusive

    public CodeGenerator(IBlockAllocator allocator, int blockSize)
    {
        if (blockSize <= 0) throw new ArgumentOutOfRangeException(nameof(blockSize));
        _allocator = allocator;
        _blockSize = blockSize;
    }

    public async ValueTask<long> NextIdAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            lock (_gate)
            {
                if (_next < _end) return _next++;
            }
            await RefillAsync(cancellationToken);
        }
    }

    public async ValueTask<string> NextCodeAsync(CancellationToken cancellationToken) =>
        CodeSpace.ToCode(await NextIdAsync(cancellationToken));

    private async Task RefillAsync(CancellationToken cancellationToken)
    {
        await _refillGate.WaitAsync(cancellationToken);
        try
        {
            lock (_gate)
            {
                if (_next < _end) return; // another caller refilled while this one waited
            }

            var block = await _allocator.LeaseAsync(_blockSize, cancellationToken); // throws if unreachable; state is untouched

            lock (_gate)
            {
                _next = block.Start;
                _end = block.Start + block.Count;
            }
        }
        finally
        {
            _refillGate.Release();
        }
    }
}
