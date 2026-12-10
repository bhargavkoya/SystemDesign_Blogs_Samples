using System;
using System.Threading;

namespace SnowflakeIds.Ids;

public interface IClock
{
    // Wall-clock milliseconds since the Unix epoch. This CAN go backwards.
    long UtcNowMs { get; }

    // Block for about one millisecond. The manual clock used in tests advances time instead.
    void PauseOneMs();
}

public sealed class SystemClock : IClock
{
    public long UtcNowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // Thread.Sleep(1) can take longer than 1 ms depending on the OS timer resolution.
    public void PauseOneMs() => Thread.Sleep(1);
}

public sealed class ManualClock : IClock
{
    public long Now { get; set; }

    public ManualClock(long startMs) => Now = startMs;

    public long UtcNowMs => Now;

    public void PauseOneMs() => Now++;
}
