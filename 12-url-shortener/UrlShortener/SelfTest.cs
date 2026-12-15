using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UrlShortener.Allocation;
using UrlShortener.Codes;
using UrlShortener.Storage;

namespace UrlShortener;

public static class SelfTest
{
    public static async Task<int> RunAsync()
    {
        var failures = 0;
        void Report(string name, bool ok, string detail)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name,-40} {detail}");
            if (!ok) failures++;
        }

        // 1. The worked example from Vol 1 ch 8: 11157 is [2, 55, 59], which is "2TX".
        var book = Base62.Encode(11157);
        var bookBack = Base62.Decode("2TX");
        Report("1 base62 book example", book == "2TX" && bookBack == 11157, $"11157 -> {book} -> {bookBack}");

        // 2. The scrambler is a bijection: distinct codes, always 7 characters, reversible.
        const int ids = 200_000;
        var seen = new HashSet<string>();
        var bijective = true;
        for (long i = 1; i <= ids; i++)
        {
            var code = CodeSpace.ToCode(i);
            if (code.Length != CodeSpace.Length || !seen.Add(code) || CodeSpace.ToId(code) != i) { bijective = false; break; }
        }
        Report("2 scrambler bijection", bijective && seen.Count == ids, $"{ids} ids, {seen.Count} distinct codes, roundtrip {bijective}");
        Console.WriteLine("  sample codes   " + string.Join(", ", new long[] { 1, 2, 3, 100, 11157 }.Select(i => $"{i}->{CodeSpace.ToCode(i)}")));

        // 3. Eight instances share one allocator and never issue the same ID.
        var allocator = new InMemoryBlockAllocator();
        var batches = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
        {
            var generator = new CodeGenerator(allocator, 1000);
            var issued = new long[5000];
            for (var i = 0; i < issued.Length; i++) issued[i] = await generator.NextIdAsync(CancellationToken.None);
            return issued;
        })));
        var all = batches.SelectMany(b => b).ToList();
        var unique = new HashSet<long>(all).Count;
        Report("3 8 instances x 5000 ids, block 1000", unique == all.Count, $"{all.Count} ids, {unique} unique, {allocator.BlocksLeased} blocks leased");

        // 4. A crashed instance takes the unused rest of its block with it. Nothing is reused.
        var crashAllocator = new InMemoryBlockAllocator();
        var first = await new CodeGenerator(crashAllocator, 1000).NextIdAsync(CancellationToken.None); // this instance "crashes" here
        var second = await new CodeGenerator(crashAllocator, 1000).NextIdAsync(CancellationToken.None);
        Report("4 crash loses the rest of a block", second > first, $"g1 first={first}, replacement first={second}, ids skipped={second - first - 1}, reused={second <= first}");

        // 5. Allocator down at a block boundary: refuse, then continue without repeating an ID.
        var flaky = new InMemoryBlockAllocator();
        var generator5 = new CodeGenerator(flaky, 10);
        var got = new List<long>();
        for (var i = 0; i < 10; i++) got.Add(await generator5.NextIdAsync(CancellationToken.None));
        flaky.SetAvailable(false);
        var refused = false;
        try { await generator5.NextIdAsync(CancellationToken.None); }
        catch (AllocatorUnavailableException) { refused = true; }
        flaky.SetAvailable(true);
        var after = await generator5.NextIdAsync(CancellationToken.None);
        Report("5 allocator down at block boundary", refused && !got.Contains(after), $"10 ids ok, next call refused={refused}, after recovery id={after} (max before={got.Max()}, repeat={got.Contains(after)})");

        // 6. Fifty requests claim one alias: exactly one wins.
        var aliasStore = new InMemoryUrlStore();
        var claims = await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => aliasStore.Add("promo", $"https://example.com/{i}", dedupe: false))));
        var created = claims.Count(c => c.Outcome == AddOutcome.Created);
        var taken = claims.Count(c => c.Outcome == AddOutcome.CodeTaken);
        Report("6 50 claims on one alias", created == 1 && taken == 49, $"created={created}, taken={taken}");

        // 7. Fifty simultaneous shortens of one new long URL: one code, one row, fifty IDs spent.
        var dedupeStore = new InMemoryUrlStore();
        var dedupeGenerator = new CodeGenerator(new InMemoryBlockAllocator(), 1000);
        var codes = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(async () =>
        {
            var code = await dedupeGenerator.NextCodeAsync(CancellationToken.None);
            return dedupeStore.Add(code, "https://example.com/same", dedupe: true).Code;
        })));
        var distinct = codes.Distinct().Count();
        Report("7 50 shortens of one long URL", distinct == 1 && dedupeStore.Count == 1, $"distinct codes returned={distinct}, rows stored={dedupeStore.Count}, ids spent=50");

        Console.WriteLine(failures == 0 ? "ALL PASS" : $"{failures} FAILED");
        return failures == 0 ? 0 : 1;
    }
}
