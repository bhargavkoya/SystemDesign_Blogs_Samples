using System;

namespace SnowflakeIds.Ids;

public sealed class ClockMovedBackwardsException : Exception
{
    public long BehindMs { get; }

    public ClockMovedBackwardsException(long behindMs, int limitMs)
        : base($"Clock is {behindMs} ms behind the last issued timestamp (wait limit {limitMs} ms). Refusing to issue IDs.")
    {
        BehindMs = behindMs;
    }
}
