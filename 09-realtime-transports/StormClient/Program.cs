using StormClient.Scenarios;
using StormClient.Strategies;

// Usage:
//   dotnet run --project StormClient -- smoke [--url http://localhost:5080]
//   dotnet run --project StormClient -- shed  [--url http://localhost:5080]
//   dotnet run --project StormClient -- storm [--url ...] [--clients 2000] [--ramp 250]
//                                              [--strategies immediate,fixed,exponential,jitter,hint]
//                                              [--base 1] [--cap 8]   (seconds, for fixed/exponential/jitter)
//                                              [--timeline-dir ./timelines]   (writes one JSON per strategy)

var mode = args.Length > 0 ? args[0] : "smoke";
var url = Option("--url", "http://localhost:5080");
var baseUri = new Uri(url);

using var handler = new SocketsHttpHandler { UseProxy = false };
using var http = new HttpClient(handler) { BaseAddress = baseUri, Timeout = Timeout.InfiniteTimeSpan };
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

switch (mode)
{
    case "smoke":
        return await new SmokeScenario(http, baseUri).RunAsync(cts.Token);

    case "shed":
        return await new ShedScenario(http, baseUri).RunAsync(cts.Token);

    case "storm":
        var clients = int.Parse(Option("--clients", "2000"));
        var ramp = int.Parse(Option("--ramp", "250"));
        var names = Option("--strategies", "immediate,fixed,exponential,jitter,hint").Split(',');
        var baseDelay = TimeSpan.FromSeconds(double.Parse(Option("--base", "1")));
        var cap = TimeSpan.FromSeconds(double.Parse(Option("--cap", "8")));

        Console.WriteLine($"base {baseDelay.TotalSeconds}s, cap {cap.TotalSeconds}s");
        Console.WriteLine($"{"strategy",-12} {"clients",8} {"recovery s",11} {"attempts",9} {"rejected",9} {"peak/s",7}");
        foreach (var name in names)
        {
            var kind = name switch
            {
                "immediate" => StrategyKind.Immediate,
                "fixed" => StrategyKind.Fixed,
                "exponential" => StrategyKind.Exponential,
                "jitter" => StrategyKind.FullJitter,
                "hint" => StrategyKind.ServerHint,
                _ => throw new ArgumentException($"Unknown strategy '{name}'."),
            };

            var strategy = new ReconnectStrategy(kind, baseDelay, cap);
            var result = await new StormScenario(http, clients, ramp, strategy).RunAsync(cts.Token);
            var recovery = result.TimedOut ? "timed out" : result.RecoverySeconds.ToString("F1");
            Console.WriteLine($"{result.Strategy,-12} {result.Clients,8} {recovery,11} {result.Attempts,9} {result.Rejected,9} {result.PeakAttemptsPerSecond,7}");

            if (Option("--timeline-dir", string.Empty) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                await File.WriteAllTextAsync(
                    Path.Combine(directory, $"{result.Strategy}.json"),
                    System.Text.Json.JsonSerializer.Serialize(result.Timeline),
                    cts.Token);
            }
        }

        return 0;

    default:
        Console.Error.WriteLine($"Unknown mode '{mode}'. Use smoke, shed or storm.");
        return 2;
}

string Option(string name, string fallback)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : fallback;
}
