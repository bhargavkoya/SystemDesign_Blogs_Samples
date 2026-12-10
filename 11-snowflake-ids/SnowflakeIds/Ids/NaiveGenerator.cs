using System.Collections.Generic;

namespace SnowflakeIds.Ids;

// Deliberately wrong. It is the textbook version with no clock check at all,
// kept in the project only so the self-test can show what the real one prevents.
public sealed class NaiveGenerator
{
    private readonly IClock _clock;
    private readonly long _epochMs;
    private readonly long _datacenterId;
    private readonly long _machineId;
    private long _last = -1;
    private long _sequence;

    public NaiveGenerator(IClock clock, long epochMs, int datacenterId, int machineId)
    {
        _clock = clock;
        _epochMs = epochMs;
        _datacenterId = datacenterId;
        _machineId = machineId;
    }

    public long NextId()
    {
        long ts = _clock.UtcNowMs;

        if (ts == _last)
        {
            _sequence = (_sequence + 1) & 4095;
        }
        else
        {
            _sequence = 0;
        }

        _last = ts;
        return ((ts - _epochMs) << 22) | (_datacenterId << 17) | (_machineId << 12) | _sequence;
    }

    public static int CountDuplicates(IEnumerable<long> ids)
    {
        var seen = new HashSet<long>();
        int duplicates = 0;

        foreach (long id in ids)
        {
            if (!seen.Add(id))
            {
                duplicates++;
            }
        }

        return duplicates;
    }
}
