using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SnowflakeIds.Ids;

namespace SnowflakeIds;

// Run with: dotnet run -c Release -- --selftest
// Every scenario except [1] uses a manual clock, so the output is deterministic.
public static class SelfTest
{
    private const long T0 = 1_800_000_000_000; // a fixed instant, 2027-01-15, far from the epoch

    private static int _failures;

    public static int Run()
    {
        ThreadsAreUnique();
        FrozenClockOverflowsSequence();
        SmallBackwardStepWaits();
        LargeBackwardStepRefuses();
        NaiveVersusGuarded();
        RestartBehindLeaseWaits();
        RestartFarBehindLeaseRefuses();
        DecodeRoundTrips();

        Console.WriteLine(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECK(S) FAILED");
        return _failures == 0 ? 0 : 1;
    }

    private static SnowflakeGenerator Make(IClock clock, ILeaseStore store, int dc = 3, int machine = 17) =>
        new(Options.Create(new SnowflakeOptions { DatacenterId = dc, MachineId = machine }),
            clock, store, NullLogger<SnowflakeGenerator>.Instance);

    private static void Check(string label, bool ok)
    {
        Console.WriteLine($"    {(ok ? "ok  " : "FAIL")} {label}");

        if (!ok)
        {
            _failures++;
        }
    }

    private static bool StrictlyIncreasing(IReadOnlyList<long> ids)
    {
        for (int i = 1; i < ids.Count; i++)
        {
            if (ids[i] <= ids[i - 1])
            {
                return false;
            }
        }

        return true;
    }

    // [1] Real clock, real threads: one generator, eight callers.
    private static void ThreadsAreUnique()
    {
        const int threads = 8;
        const int perThread = 100_000;

        var store = new MemoryLeaseStore();
        var generator = Make(new SystemClock(), store);
        var results = new long[threads][];

        var sw = Stopwatch.StartNew();

        Parallel.For(0, threads, new ParallelOptions { MaxDegreeOfParallelism = threads }, t =>
        {
            var local = new long[perThread];

            for (int i = 0; i < perThread; i++)
            {
                local[i] = generator.NextId();
            }

            results[t] = local;
        });

        sw.Stop();

        var all = new HashSet<long>(threads * perThread);
        foreach (long[] r in results)
        {
            foreach (long id in r)
            {
                all.Add(id);
            }
        }

        bool eachIncreasing = results.All(r => StrictlyIncreasing(r));

        Console.WriteLine($"[1] {threads} threads x {perThread:N0} IDs, real clock");
        Check($"{all.Count:N0} unique of {threads * perThread:N0}", all.Count == threads * perThread);
        Check("IDs seen by each thread are strictly increasing", eachIncreasing);
        Console.WriteLine($"    info {sw.ElapsedMilliseconds} ms, {store.Writes} lease write(s) (varies by machine)");
    }

    // [2] A frozen clock cannot hand out more than 4096 IDs per millisecond.
    private static void FrozenClockOverflowsSequence()
    {
        var clock = new ManualClock(T0);
        var generator = Make(clock, new MemoryLeaseStore());
        var ids = new List<long>();

        for (int i = 0; i < 5000; i++)
        {
            ids.Add(generator.NextId());
        }

        Console.WriteLine("[2] frozen clock, 5000 IDs (4096 fit in one millisecond)");
        Check("5000 unique", ids.Distinct().Count() == 5000);
        Check("strictly increasing", StrictlyIncreasing(ids));
        Check($"clock advanced by exactly 1 ms (now T0+{clock.Now - T0})", clock.Now == T0 + 1);
    }

    // [3] A step back inside the wait limit is absorbed.
    private static void SmallBackwardStepWaits()
    {
        var clock = new ManualClock(T0);
        var generator = Make(clock, new MemoryLeaseStore());
        var ids = new List<long> { generator.NextId(), generator.NextId(), generator.NextId() };

        clock.Now = T0 - 3;
        for (int i = 0; i < 3; i++)
        {
            ids.Add(generator.NextId());
        }

        GeneratorStatus status = generator.GetStatus();

        Console.WriteLine("[3] clock steps back 3 ms (limit 5)");
        Check("6 unique", ids.Distinct().Count() == 6);
        Check("strictly increasing", StrictlyIncreasing(ids));
        Check($"waited once, never refused (waits={status.WaitsOnBackwardClock}, rejections={status.RejectionsOnBackwardClock})",
            status.WaitsOnBackwardClock == 1 && status.RejectionsOnBackwardClock == 0);
    }

    // [4] A step back beyond the limit is refused, and refusing changes nothing.
    private static void LargeBackwardStepRefuses()
    {
        var clock = new ManualClock(T0);
        var generator = Make(clock, new MemoryLeaseStore());
        var ids = new List<long> { generator.NextId(), generator.NextId(), generator.NextId() };

        clock.Now = T0 - 50;

        int refused = 0;
        for (int i = 0; i < 2; i++)
        {
            try
            {
                generator.NextId();
            }
            catch (ClockMovedBackwardsException)
            {
                refused++;
            }
        }

        clock.Now = T0 + 1;
        ids.Add(generator.NextId());

        Console.WriteLine("[4] clock steps back 50 ms (limit 5)");
        Check($"both calls refused (refused={refused})", refused == 2);
        Check("generator recovers once the clock passes the last timestamp, IDs still increasing", StrictlyIncreasing(ids));
    }

    // [5] The same 3 ms step, two implementations.
    private static void NaiveVersusGuarded()
    {
        const int idsPerMs = 2;

        List<long> Drive(Func<long> next, ManualClock clock)
        {
            var ids = new List<long>();

            for (int i = 0; i < 3; i++) // three IDs in the millisecond T0
            {
                ids.Add(next());
            }

            clock.Now = T0 - 3;         // the clock steps back 3 ms

            for (int ms = 0; ms < 6; ms++) // then time passes normally, two IDs per millisecond
            {
                for (int k = 0; k < idsPerMs; k++)
                {
                    ids.Add(next());
                }

                clock.Now++;
            }

            return ids;
        }

        var naiveClock = new ManualClock(T0);
        var naive = new NaiveGenerator(naiveClock, new SnowflakeOptions().EpochMs, 3, 17);
        List<long> naiveIds = Drive(naive.NextId, naiveClock);

        var guardedClock = new ManualClock(T0);
        var guarded = Make(guardedClock, new MemoryLeaseStore());
        List<long> guardedIds = Drive(guarded.NextId, guardedClock);

        int naiveDuplicates = NaiveGenerator.CountDuplicates(naiveIds);
        int guardedDuplicates = NaiveGenerator.CountDuplicates(guardedIds);

        Console.WriteLine("[5] same 3 ms step, naive generator vs this one");
        Console.WriteLine($"    info naive: {naiveIds.Count} IDs, {naiveDuplicates} duplicate(s)");
        Console.WriteLine($"    info guarded: {guardedIds.Count} IDs, {guardedDuplicates} duplicate(s)");
        Check("naive generator produced duplicates", naiveDuplicates > 0);
        Check("guarded generator produced none", guardedDuplicates == 0);
    }

    // [6] Restart while the clock is behind the lease: wait it out.
    private static void RestartBehindLeaseWaits()
    {
        var store = new MemoryLeaseStore();
        var clock = new ManualClock(T0);
        var first = Make(clock, store);
        var before = new List<long> { first.NextId(), first.NextId(), first.NextId() };

        long lease = store.Read();

        clock.Now = T0 - 400;           // clock steps back, then the process restarts
        var second = Make(clock, store); // constructor waits
        long waitedMs = clock.Now - (T0 - 400);

        var after = new List<long> { second.NextId(), second.NextId() };

        Console.WriteLine("[6] restart with the clock 400 ms behind the lease");
        Console.WriteLine($"    info lease was T0+{lease - T0}, restart waited {waitedMs} ms");
        Check("new IDs are all greater than every ID issued before the restart", after.Min() > before.Max());
        Check("lease persisted once per run, 2 writes in total", store.Writes == 2);
    }

    // [7] Restart with the clock far behind the lease: refuse to start.
    private static void RestartFarBehindLeaseRefuses()
    {
        var store = new MemoryLeaseStore();
        var clock = new ManualClock(T0);
        var first = Make(clock, store);
        first.NextId();

        clock.Now = T0 - 5000;
        bool refused = false;

        try
        {
            Make(clock, store);
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }

        Console.WriteLine("[7] restart with the clock 5000 ms behind the lease (limit 2000)");
        Check("constructor refused to start", refused);
    }

    // [8] Field layout.
    private static void DecodeRoundTrips()
    {
        var clock = new ManualClock(T0);
        var generator = Make(clock, new MemoryLeaseStore(), dc: 31, machine: 1);

        generator.NextId();
        long id = generator.NextId();
        DecodedId d = generator.Decode(id);

        Console.WriteLine("[8] decode");
        Check($"timestamp, datacenter, machine, sequence round-trip (ts=T0, dc={d.DatacenterId}, machine={d.MachineId}, seq={d.Sequence})",
            d.TimestampMs == T0 && d.DatacenterId == 31 && d.MachineId == 1 && d.Sequence == 1);
        Check("sign bit is 0 and the value fits in 63 bits", id > 0);
    }
}
