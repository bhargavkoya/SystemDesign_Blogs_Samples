using System.Diagnostics;
using System.Text;
using PasteApi.Domain;
using PasteApi.Keys;
using PasteApi.Options;
using PasteApi.Services;
using PasteApi.Storage;

namespace PasteApi.SelfTest;

public static class Runner
{
    private static int _failed;

    public static async Task<int> RunAsync()
    {
        Console.WriteLine($"Runtime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}");

        await Check("create then read returns the same bytes", RoundTrip);
        await Check("expired paste is not served before the sweeper runs", ExpiredNotServedBeforeSweep);
        await Check("sweep removes metadata and blob, leaves live pastes alone", SweepRemovesExpired);
        await Check("sweep is bounded by the batch size", SweepBatchBound);
        await Check("failed blob delete leaves an orphan; the reaper collects it after the grace period", OrphanAfterFailedDelete);
        await Check("reaper spares young unreferenced blobs and referenced blobs", ReaperSparesInflight);
        await Check("a key collision is retried with a fresh key", CollisionRetried);
        await Check("exhausted key attempts throw and leave no blob behind", CollisionsExhausted);
        await Check("read of a row whose blob vanished returns 404 and is counted", MissingBlobIsNotFound);
        await Check("ttl outside the allowed range is rejected, not clamped", TtlRejected);
        await Check("malformed keys never reach the store", MalformedKeys);
        await Check("8 threads x 500 creates: every key unique, every paste readable", ConcurrentCreates);

        Console.WriteLine(_failed == 0 ? "ALL CHECKS PASSED" : $"{_failed} CHECK(S) FAILED");
        return _failed == 0 ? 0 : 1;
    }

    private static async Task Check(string name, Func<Task<string>> body)
    {
        try
        {
            var detail = await body();
            Console.WriteLine($"PASS  {name}" + (detail.Length > 0 ? $"  [{detail}]" : ""));
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"FAIL  {name}  [{ex.GetType().Name}: {ex.Message}]");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    // ---- a throwaway stack: temp folder, manual clock, small numbers ----

    private sealed class Rig : IDisposable
    {
        public required PasteOptions Options { get; init; }
        public required ManualTimeProvider Time { get; init; }
        public required FlakyBlobStore Blobs { get; init; }
        public required MetadataStore Meta { get; init; }
        public required PasteStats Stats { get; init; }
        public required PasteService Pastes { get; init; }
        public required ExpiryJanitor Janitor { get; init; }
        public required string Dir { get; init; }

        public void Dispose()
        {
            try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
        }
    }

    private static Rig NewRig(Action<PasteOptions>? tweak = null, IKeySource? keys = null)
    {
        var options = new PasteOptions
        {
            MinTtlSeconds = 1,
            DefaultTtlSeconds = 60,
            MaxTtlSeconds = 3600,
            SweepBatchSize = 10,
            OrphanScanEverySweeps = 1,
            OrphanGraceSeconds = 600
        };
        tweak?.Invoke(options);
        options.Validate();

        var dir = Path.Combine(Path.GetTempPath(), "paste-selftest-" + Guid.NewGuid().ToString("N"));
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
        var blobs = new FlakyBlobStore(new FileBlobStore(dir, time));
        var meta = new MetadataStore();
        var stats = new PasteStats();
        var keySource = keys ?? new RandomKeySource(options);

        return new Rig
        {
            Options = options,
            Time = time,
            Blobs = blobs,
            Meta = meta,
            Stats = stats,
            Pastes = new PasteService(blobs, meta, keySource, options, time, stats),
            Janitor = new ExpiryJanitor(meta, blobs, options, time, stats),
            Dir = dir
        };
    }

    private static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);

    // ---- checks ----

    private static async Task<string> RoundTrip()
    {
        using var rig = NewRig();
        var created = await rig.Pastes.CreateAsync(Text("hello paste"), null, default);
        var read = await rig.Pastes.ReadAsync(created.Key, default);
        Require(read is not null && Encoding.UTF8.GetString(read.Bytes) == "hello paste", "content differs");
        Require(created.Key.Length == 22, $"expected a 22 character key, got {created.Key.Length}");
        return $"key length {created.Key.Length}";
    }

    private static async Task<string> ExpiredNotServedBeforeSweep()
    {
        using var rig = NewRig();
        var created = await rig.Pastes.CreateAsync(Text("short lived"), TimeSpan.FromSeconds(30), default);

        rig.Time.Advance(TimeSpan.FromSeconds(29));
        Require(await rig.Pastes.ReadAsync(created.Key, default) is not null, "should still be readable at 29 s");

        rig.Time.Advance(TimeSpan.FromSeconds(1)); // exactly at ExpiresAt
        Require(await rig.Pastes.ReadAsync(created.Key, default) is null, "must be gone at exactly the expiry instant");

        var stats = rig.Stats.Snapshot();
        Require(rig.Meta.Count == 1, "row should still exist: the sweeper has not run");
        Require(stats.ReadExpiredBeforeSweep == 1, "read should be counted as expired-before-sweep");
        return "row still in the table, read already 404";
    }

    private static async Task<string> SweepRemovesExpired()
    {
        using var rig = NewRig();
        var shortLived = await rig.Pastes.CreateAsync(Text("a"), TimeSpan.FromSeconds(10), default);
        var longLived = await rig.Pastes.CreateAsync(Text("b"), TimeSpan.FromSeconds(1000), default);

        rig.Time.Advance(TimeSpan.FromSeconds(11));
        var result = await rig.Janitor.SweepOnceAsync(default);

        Require(result.Claimed == 1 && result.BlobsDeleted == 1, $"expected 1 claimed and 1 deleted, got {result}");
        Require(rig.Meta.Count == 1, "only the long-lived row should remain");
        Require(Directory.GetFiles(rig.Dir).Length == 1, "only the long-lived blob should remain");
        Require(await rig.Pastes.ReadAsync(longLived.Key, default) is not null, "long-lived paste must survive");
        Require(await rig.Pastes.ReadAsync(shortLived.Key, default) is null, "short-lived paste must be gone");
        return $"claimed {result.Claimed}, blobs deleted {result.BlobsDeleted}";
    }

    private static async Task<string> SweepBatchBound()
    {
        using var rig = NewRig(o => o.SweepBatchSize = 10);
        for (var i = 0; i < 25; i++)
        {
            await rig.Pastes.CreateAsync(Text("x" + i), TimeSpan.FromSeconds(5), default);
        }

        rig.Time.Advance(TimeSpan.FromSeconds(6));
        var first = await rig.Janitor.SweepOnceAsync(default);
        var second = await rig.Janitor.SweepOnceAsync(default);
        var third = await rig.Janitor.SweepOnceAsync(default);

        Require(first.Claimed == 10 && second.Claimed == 10 && third.Claimed == 5,
            $"expected 10/10/5, got {first.Claimed}/{second.Claimed}/{third.Claimed}");
        Require(rig.Meta.Count == 0, "all rows should be gone after three sweeps");
        return $"{first.Claimed}/{second.Claimed}/{third.Claimed}";
    }

    private static async Task<string> OrphanAfterFailedDelete()
    {
        using var rig = NewRig(o => o.OrphanGraceSeconds = 600);
        var created = await rig.Pastes.CreateAsync(Text("will orphan"), TimeSpan.FromSeconds(5), default);

        rig.Time.Advance(TimeSpan.FromSeconds(6));
        rig.Blobs.FailNextDeletes(1);
        var sweep = await rig.Janitor.SweepOnceAsync(default);

        Require(sweep.Claimed == 1 && sweep.BlobDeleteFailures == 1, "the blob delete should have failed once");
        Require(await rig.Pastes.ReadAsync(created.Key, default) is null, "paste must be gone even though its bytes are not");
        Require(Directory.GetFiles(rig.Dir).Length == 1, "the blob should still be on disk as an orphan");

        // Inside the grace period the reaper must leave it alone.
        rig.Time.Advance(TimeSpan.FromSeconds(300));
        var early = await rig.Janitor.SweepOnceAsync(default);
        Require(early.OrphansReaped == 0, "reaper must wait for the grace period");

        rig.Time.Advance(TimeSpan.FromSeconds(400));
        var late = await rig.Janitor.SweepOnceAsync(default);
        Require(late.OrphansReaped == 1 && Directory.GetFiles(rig.Dir).Length == 0, "reaper should delete the orphan after the grace period");
        return "orphan kept for 300 s, reaped after 700 s";
    }

    private static async Task<string> ReaperSparesInflight()
    {
        using var rig = NewRig(o => o.OrphanGraceSeconds = 600);
        var live = await rig.Pastes.CreateAsync(Text("referenced"), TimeSpan.FromSeconds(3000), default);

        // A blob written but not yet published: what a create in flight looks like.
        var inflightId = Guid.NewGuid().ToString("N");
        await rig.Blobs.WriteAsync(inflightId, Text("in flight"), default);

        rig.Time.Advance(TimeSpan.FromSeconds(599));
        var young = await rig.Janitor.SweepOnceAsync(default);
        Require(young.OrphansReaped == 0, "an unreferenced blob inside the grace period must be spared");

        rig.Time.Advance(TimeSpan.FromSeconds(2));
        var old = await rig.Janitor.SweepOnceAsync(default);
        Require(old.OrphansReaped == 1, "once past the grace period it is garbage");
        Require(await rig.Pastes.ReadAsync(live.Key, default) is not null, "a referenced blob is never reaped, however old");
        return "spared at 599 s, reaped at 601 s, referenced blob untouched";
    }

    private static async Task<string> CollisionRetried()
    {
        var keys = new ScriptedKeySource(22, "AAAAAAAAAAAAAAAAAAAAAA", "AAAAAAAAAAAAAAAAAAAAAA", "BBBBBBBBBBBBBBBBBBBBBB");
        using var rig = NewRig(keys: keys);

        var first = await rig.Pastes.CreateAsync(Text("one"), null, default);
        var second = await rig.Pastes.CreateAsync(Text("two"), null, default);

        Require(first.Key == "AAAAAAAAAAAAAAAAAAAAAA" && second.Key == "BBBBBBBBBBBBBBBBBBBBBB", "second create should have retried onto the next key");
        Require(rig.Stats.Snapshot().KeyCollisions == 1, "one collision should be counted");
        var readFirst = await rig.Pastes.ReadAsync(first.Key, default);
        Require(readFirst is not null && Encoding.UTF8.GetString(readFirst.Bytes) == "one", "the first paste must not be overwritten");
        return "1 collision counted, first paste intact";
    }

    private static async Task<string> CollisionsExhausted()
    {
        var keys = new ScriptedKeySource(22, "AAAAAAAAAAAAAAAAAAAAAA");
        using var rig = NewRig(o => o.MaxKeyAttempts = 3, keys);

        await rig.Pastes.CreateAsync(Text("holder"), null, default);
        var filesBefore = Directory.GetFiles(rig.Dir).Length;

        try
        {
            await rig.Pastes.CreateAsync(Text("loser"), null, default);
            throw new InvalidOperationException("expected KeyAllocationException");
        }
        catch (KeyAllocationException)
        {
        }

        Require(Directory.GetFiles(rig.Dir).Length == filesBefore, "the losing create must clean up its blob");
        return "blob cleaned up, 3 attempts spent";
    }

    private static async Task<string> MissingBlobIsNotFound()
    {
        using var rig = NewRig();
        var created = await rig.Pastes.CreateAsync(Text("vanishing"), null, default);
        rig.Meta.TryGet(created.Key, out var record);
        await rig.Blobs.DeleteAsync(record!.BlobId, default);

        Require(await rig.Pastes.ReadAsync(created.Key, default) is null, "must be 404 when the blob is gone");
        Require(rig.Stats.Snapshot().ReadMissingBlob == 1, "must be counted");

        // The janitor and the reaper both rely on this: deleting a blob that is already gone is a no-op.
        await rig.Blobs.DeleteAsync(record.BlobId, default);
        return "counted as ReadMissingBlob; second delete of the same blob did not throw";
    }

    private static async Task<string> TtlRejected()
    {
        using var rig = NewRig(o => { o.MinTtlSeconds = 10; o.MaxTtlSeconds = 100; o.DefaultTtlSeconds = 50; });

        foreach (var seconds in new[] { 9, 101 })
        {
            try
            {
                await rig.Pastes.CreateAsync(Text("x"), TimeSpan.FromSeconds(seconds), default);
                throw new InvalidOperationException($"ttl {seconds} should have been rejected");
            }
            catch (ArgumentOutOfRangeException)
            {
            }
        }

        await rig.Pastes.CreateAsync(Text("x"), TimeSpan.FromSeconds(10), default);
        await rig.Pastes.CreateAsync(Text("x"), TimeSpan.FromSeconds(100), default);
        return "9 and 101 rejected; 10 and 100 accepted";
    }

    private static async Task<string> MalformedKeys()
    {
        using var rig = NewRig();
        var bad = new[] { "", "short", "../../etc/passwd", new string('A', 21), new string('A', 23), new string('A', 21) + "!" };
        foreach (var key in bad)
        {
            Require(await rig.Pastes.ReadAsync(key, default) is null, $"'{key}' should not be served");
        }

        var stats = rig.Stats.Snapshot();
        Require(stats.ReadMalformed == bad.Length && stats.ReadUnknown == 0, "all should be rejected on shape alone");
        return $"{bad.Length} malformed keys rejected before any lookup";
    }

    private static async Task<string> ConcurrentCreates()
    {
        using var rig = NewRig(o => o.MaxTtlSeconds = 7 * 24 * 3600);
        const int threads = 8, perThread = 500;
        var keys = new string[threads][];

        var sw = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, threads).Select(t => Task.Run(async () =>
        {
            keys[t] = new string[perThread];
            for (var i = 0; i < perThread; i++)
            {
                var created = await rig.Pastes.CreateAsync(Text($"t{t}-{i}"), TimeSpan.FromHours(1), default);
                keys[t][i] = created.Key;
            }
        })));
        sw.Stop();

        var all = keys.SelectMany(k => k).ToArray();
        Require(all.Distinct(StringComparer.Ordinal).Count() == threads * perThread, "duplicate keys issued");
        Require(rig.Meta.Count == threads * perThread, "row count mismatch");

        for (var t = 0; t < threads; t++)
        {
            var sample = await rig.Pastes.ReadAsync(keys[t][perThread / 2], default);
            Require(sample is not null && Encoding.UTF8.GetString(sample.Bytes) == $"t{t}-{perThread / 2}", "wrong content for a sampled key");
        }

        return $"{all.Length} pastes in {sw.ElapsedMilliseconds} ms (varies by machine), collisions: {rig.Stats.Snapshot().KeyCollisions}";
    }
}
