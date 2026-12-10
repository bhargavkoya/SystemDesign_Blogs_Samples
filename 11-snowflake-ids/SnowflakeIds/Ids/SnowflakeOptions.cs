using System.ComponentModel.DataAnnotations;

namespace SnowflakeIds.Ids;

public sealed class SnowflakeOptions
{
    public const string SectionName = "Snowflake";

    // 5 bits each. Two processes that share this pair will eventually collide,
    // and nothing in the generator can detect it. Assign them from deployment, not from code.
    [Range(0, 31)] public int DatacenterId { get; set; }
    [Range(0, 31)] public int MachineId { get; set; }

    // 2026-01-01T00:00:00Z. 41 bits of milliseconds from here lasts about 69.7 years.
    public long EpochMs { get; set; } = 1_767_225_600_000;

    // Decision 1: how far the clock may step back before we refuse instead of wait.
    // Waiting holds the generator lock, so this is also the worst-case added latency.
    [Range(0, 1000)] public int MaxBackwardWaitMs { get; set; } = 5;

    // Decision 2: how far ahead of the clock we persist the "highest timestamp we may have used".
    // Shorter = more disk writes. Longer = a longer wait after a fast restart.
    [Range(100, 60_000)] public int LeaseMs { get; set; } = 1000;

    // If the clock is further behind the persisted lease than this at startup, refuse to start.
    [Range(0, 60_000)] public int MaxStartupWaitMs { get; set; } = 2000;

    // One file per generator. Two generators must never share a lease file.
    [Required] public string LeaseFile { get; set; } = "snowflake.lease";
}
