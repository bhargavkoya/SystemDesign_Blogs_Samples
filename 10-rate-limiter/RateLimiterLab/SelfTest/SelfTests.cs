using RateLimiterLab.RateLimiting;

namespace RateLimiterLab.SelfTest;

/// <summary>A clock that only moves when the test says so, which makes every timing assertion exact.</summary>
public sealed class ManualClock : IClock
{
    private long _ticks;

    public TimeSpan Now => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>
/// The same bucket arithmetic with no synchronization, to show what the lock is for.
/// Used only by the concurrency demonstration below; never wired into the API.
/// </summary>
internal sealed class NaiveBucket(double tokens)
{
    private double _tokens = tokens;

    public bool TryConsume()
    {
        if (_tokens >= 1)
        {
            _tokens -= 1;   // read-modify-write with no lock: two threads can both pass the check above
            return true;
        }

        return false;
    }
}

public static class SelfTests
{
    private static int _failures;

    public static int Run()
    {
        Check("burst of 25 at t=0 admits exactly the capacity", BurstAdmitsCapacity);
        Check("after 1 s, exactly 5 tokens have come back", RefillAfterOneSecond);
        Check("a long idle period refills to capacity, not beyond", IdleDoesNotOverfill);
        Check("rejection reports the exact wait for the missing tokens", RetryAfterIsExact);
        Check("cost 4 from a bucket of 10: admit, admit, reject", CostWeighting);
        Check("a request costing more than the bucket throws", CostAboveCapacityThrows);
        Check("sweeping drops a bucket only once it is full, and loses nothing", EvictionIsLossless);
        Check("past MaxBuckets, new keys share one overflow bucket", OverflowSharesOneBucket);
        Check("8 threads on one key admit exactly the capacity", ConcurrentAdmitsExactlyCapacity);

        ShowWhatTheLockIsFor();

        Console.WriteLine(_failures == 0 ? "ALL PASSED" : $"{_failures} FAILED");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(string name, Func<(bool Ok, string Detail)> test)
    {
        bool ok;
        string detail;

        try
        {
            (ok, detail) = test();
        }
        catch (Exception ex)
        {
            ok = false;
            detail = ex.GetType().Name + ": " + ex.Message;
        }

        if (!ok)
        {
            _failures++;
        }

        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name}  [{detail}]");
    }

    private static BucketStore NewStore(
        ManualClock clock, double capacity = 10, double refill = 5, int maxBuckets = 1000, LimiterMetrics? metrics = null)
        => new(
            new LimiterSettings { Capacity = capacity, RefillPerSecond = refill, MaxBuckets = maxBuckets },
            clock,
            metrics ?? new LimiterMetrics());

    private static int CountAllowed(BucketStore store, string key, int attempts, double cost = 1)
    {
        int allowed = 0;

        for (int i = 0; i < attempts; i++)
        {
            if (store.TryConsume(key, cost).Allowed)
            {
                allowed++;
            }
        }

        return allowed;
    }

    private static (bool, string) BurstAdmitsCapacity()
    {
        var store = NewStore(new ManualClock());
        int allowed = CountAllowed(store, "a", 25);
        return (allowed == 10, $"admitted {allowed} of 25");
    }

    private static (bool, string) RefillAfterOneSecond()
    {
        var clock = new ManualClock();
        var store = NewStore(clock);
        CountAllowed(store, "a", 25);               // drain
        clock.Advance(TimeSpan.FromSeconds(1));
        int allowed = CountAllowed(store, "a", 10);
        return (allowed == 5, $"admitted {allowed} of 10");
    }

    private static (bool, string) IdleDoesNotOverfill()
    {
        var clock = new ManualClock();
        var store = NewStore(clock);
        CountAllowed(store, "a", 25);
        clock.Advance(TimeSpan.FromSeconds(60));    // would be 300 tokens if the cap were missing
        int allowed = CountAllowed(store, "a", 25);
        return (allowed == 10, $"admitted {allowed} of 25 after 60 s idle");
    }

    private static (bool, string) RetryAfterIsExact()
    {
        var clock = new ManualClock();
        var store = NewStore(clock);
        store.TryConsume("a", 10);                  // empty the bucket
        RateLimitDecision five = store.TryConsume("a", 5);
        RateLimitDecision one = store.TryConsume("a", 1);

        bool ok = !five.Allowed && !one.Allowed
                  && Math.Abs(five.RetryAfter.TotalSeconds - 1.0) < 1e-6
                  && Math.Abs(one.RetryAfter.TotalSeconds - 0.2) < 1e-6;

        return (ok, $"cost 5 waits {five.RetryAfter.TotalSeconds:0.###} s, cost 1 waits {one.RetryAfter.TotalSeconds:0.###} s");
    }

    private static (bool, string) CostWeighting()
    {
        var store = NewStore(new ManualClock());
        RateLimitDecision a = store.TryConsume("a", 4);
        RateLimitDecision b = store.TryConsume("a", 4);
        RateLimitDecision c = store.TryConsume("a", 4);
        return (a.Allowed && b.Allowed && !c.Allowed, $"remaining after each: {a.Remaining}, {b.Remaining}, {c.Remaining} (third rejected)");
    }

    private static (bool, string) CostAboveCapacityThrows()
    {
        var store = NewStore(new ManualClock());

        try
        {
            store.TryConsume("a", 11);
            return (false, "no exception");
        }
        catch (ArgumentOutOfRangeException)
        {
            return (true, "ArgumentOutOfRangeException for cost 11 on capacity 10");
        }
    }

    private static (bool, string) EvictionIsLossless()
    {
        var clock = new ManualClock();
        var store = NewStore(clock);
        store.TryConsume("a", 10);                  // empty; needs 2 s to refill at 5 per second

        clock.Advance(TimeSpan.FromSeconds(1.5));
        int early = store.Sweep();                  // 7.5 of 10 tokens: not full, must stay

        clock.Advance(TimeSpan.FromSeconds(0.5));
        int late = store.Sweep();                   // exactly full: may go

        int allowed = CountAllowed(store, "a", 25); // a brand-new bucket must behave like the retained one would
        bool ok = early == 0 && late == 1 && allowed == 10 && store.ActiveBuckets == 1;
        return (ok, $"evicted {early} at 1.5 s, {late} at 2.0 s; next burst admitted {allowed} of 25");
    }

    private static (bool, string) OverflowSharesOneBucket()
    {
        var metrics = new LimiterMetrics();
        var store = NewStore(new ManualClock(), maxBuckets: 3, metrics: metrics);

        store.TryConsume("k1", 1);
        store.TryConsume("k2", 1);
        store.TryConsume("k3", 1);

        int k4 = CountAllowed(store, "k4", 10);     // overflow bucket: takes all 10 tokens
        bool k5First = store.TryConsume("k5", 1).Allowed;   // shares that same bucket: already empty

        bool ok = k4 == 10 && !k5First && store.ActiveBuckets == 3 && metrics.OverflowHits == 11;
        return (ok, $"k4 admitted {k4}, k5 first request allowed={k5First}, buckets={store.ActiveBuckets}, overflow hits={metrics.OverflowHits}");
    }

    private static (bool, string) ConcurrentAdmitsExactlyCapacity()
    {
        var store = NewStore(new ManualClock(), capacity: 1000);   // frozen clock: no refill can occur
        int admitted = 0;

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
        {
            for (int i = 0; i < 10_000; i++)
            {
                if (store.TryConsume("hot", 1).Allowed)
                {
                    Interlocked.Increment(ref admitted);
                }
            }
        });

        return (admitted == 1000, $"admitted {admitted} of 80000 attempts");
    }

    // Not an assertion: the unlocked version's result varies from run to run, which is the point.
    private static void ShowWhatTheLockIsFor()
    {
        int min = int.MaxValue;
        int max = 0;

        for (int round = 0; round < 20; round++)
        {
            var naive = new NaiveBucket(1000);
            int admitted = 0;

            Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
            {
                for (int i = 0; i < 10_000; i++)
                {
                    if (naive.TryConsume())
                    {
                        Interlocked.Increment(ref admitted);
                    }
                }
            });

            min = Math.Min(min, admitted);
            max = Math.Max(max, admitted);
        }

        Console.WriteLine($"INFO  without the lock, 20 rounds admitted between {min} and {max} when the capacity is 1000 (varies per run and per machine)");
    }
}
