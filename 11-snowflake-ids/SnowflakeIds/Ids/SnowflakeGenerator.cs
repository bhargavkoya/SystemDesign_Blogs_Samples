using System;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace SnowflakeIds.Ids;

public readonly record struct DecodedId(
    long TimestampMs,
    DateTimeOffset Time,
    int DatacenterId,
    int MachineId,
    int Sequence);

public readonly record struct GeneratorStatus(
    int DatacenterId,
    int MachineId,
    long LastTimestampMs,
    long LeasedUntilMs,
    long WaitsOnBackwardClock,
    long RejectionsOnBackwardClock);

// Layout: 1 sign bit (always 0) | 41 timestamp | 5 datacenter | 5 machine | 12 sequence
public sealed class SnowflakeGenerator
{
    private const int SequenceBits = 12;
    private const int MachineBits = 5;
    private const int DatacenterBits = 5;

    private const int MachineShift = SequenceBits;
    private const int DatacenterShift = SequenceBits + MachineBits;
    private const int TimestampShift = SequenceBits + MachineBits + DatacenterBits;

    private const long SequenceMask = (1L << SequenceBits) - 1;     // 4095
    private const long MachineMask = (1L << MachineBits) - 1;       // 31
    private const long DatacenterMask = (1L << DatacenterBits) - 1; // 31
    private const long MaxTimestampOffset = (1L << 41) - 1;

    private readonly SnowflakeOptions _options;
    private readonly IClock _clock;
    private readonly ILeaseStore _store;
    private readonly ILogger<SnowflakeGenerator> _logger;

    // One lock for all mutable state. Held while waiting out a small clock step, by design.
    private readonly object _gate = new();
    private long _lastTimestamp;
    private long _sequence;
    private long _leasedUntil;
    private long _waits;
    private long _rejections;

    public SnowflakeGenerator(
        IOptions<SnowflakeOptions> options,
        IClock clock,
        ILeaseStore store,
        ILogger<SnowflakeGenerator> logger)
    {
        _options = options.Value;
        _clock = clock;
        _store = store;
        _logger = logger;

        // Startup rule: never issue a timestamp at or below one that a previous run might have used.
        long mark = _store.Read();
        long gap = mark - _clock.UtcNowMs;

        if (gap > _options.MaxStartupWaitMs)
        {
            throw new InvalidOperationException(
                $"Clock is {gap} ms behind the persisted lease (limit {_options.MaxStartupWaitMs} ms). Refusing to start.");
        }

        if (gap >= 0)
        {
            _logger.LogWarning("Clock is {GapMs} ms behind the persisted lease. Waiting before issuing IDs.", gap);
        }

        while (_clock.UtcNowMs <= mark)
        {
            _clock.PauseOneMs();
        }

        _leasedUntil = mark;
        _lastTimestamp = mark;
    }

    public long NextId()
    {
        lock (_gate)
        {
            long ts = _clock.UtcNowMs;

            if (ts < _lastTimestamp)
            {
                long behind = _lastTimestamp - ts;

                if (behind > _options.MaxBackwardWaitMs)
                {
                    // Nothing below this line has run, so state is untouched and the next call can succeed.
                    _rejections++;
                    throw new ClockMovedBackwardsException(behind, _options.MaxBackwardWaitMs);
                }

                _waits++;
                ts = WaitUntilAtLeast(_lastTimestamp);
            }

            // Work on locals. Shared state is committed only after the ID has been composed,
            // so a throw anywhere below leaves the generator exactly as it was.
            long sequence;

            if (ts == _lastTimestamp)
            {
                // Same millisecond as the previous ID, including "the clock just caught back up to it".
                sequence = (_sequence + 1) & SequenceMask;

                if (sequence == 0)
                {
                    // 4096 IDs already issued in this millisecond. Move to the next one.
                    ts = WaitUntilAtLeast(_lastTimestamp + 1);
                }
            }
            else
            {
                sequence = 0;
            }

            if (ts > _leasedUntil)
            {
                // Persist first, publish second. If the write throws, no ID above the old lease is issued.
                long next = ts + _options.LeaseMs;
                _store.Write(next);
                _leasedUntil = next;
            }

            long id = Compose(ts, sequence);

            _sequence = sequence;
            _lastTimestamp = ts;
            return id;
        }
    }

    public DecodedId Decode(long id)
    {
        long offset = id >> TimestampShift;
        long ts = offset + _options.EpochMs;

        return new DecodedId(
            ts,
            DateTimeOffset.FromUnixTimeMilliseconds(ts),
            (int)((id >> DatacenterShift) & DatacenterMask),
            (int)((id >> MachineShift) & MachineMask),
            (int)(id & SequenceMask));
    }

    public GeneratorStatus GetStatus()
    {
        lock (_gate)
        {
            return new GeneratorStatus(
                _options.DatacenterId,
                _options.MachineId,
                _lastTimestamp,
                _leasedUntil,
                _waits,
                _rejections);
        }
    }

    private long Compose(long ts, long sequence)
    {
        long offset = ts - _options.EpochMs;

        if (offset < 0 || offset > MaxTimestampOffset)
        {
            throw new InvalidOperationException("Clock is outside the 41-bit range that starts at the configured epoch.");
        }

        return (offset << TimestampShift)
             | ((long)_options.DatacenterId << DatacenterShift)
             | ((long)_options.MachineId << MachineShift)
             | sequence;
    }

    private long WaitUntilAtLeast(long target)
    {
        // The deadline uses Stopwatch, which does not follow wall-clock steps,
        // so a clock that stays stuck cannot trap this loop forever.
        long start = Stopwatch.GetTimestamp();
        double limitMs = _options.MaxBackwardWaitMs + 10;

        long ts = _clock.UtcNowMs;

        while (ts < target)
        {
            double elapsedMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

            if (elapsedMs > limitMs)
            {
                _rejections++;
                throw new ClockMovedBackwardsException(target - ts, _options.MaxBackwardWaitMs);
            }

            _clock.PauseOneMs();
            ts = _clock.UtcNowMs;
        }

        return ts;
    }
}
