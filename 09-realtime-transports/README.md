# post-09-realtime-transports

.NET 10, controller-based ASP.NET Core. No NuGet packages.

    ./run-checks.sh          # builds with warnings as errors, then runs smoke, shed and storm (about 2.5 min)

Manual runs:

    dotnet run --project RealtimeServer -- --urls http://localhost:5080
    dotnet run --project StormClient -- smoke --url http://localhost:5080
    dotnet run --project StormClient -- storm --url http://localhost:5080 --clients 2000 --ramp 250

Settings are environment variables, for example Realtime__MaxConnectsPerSecond=300. See RealtimeServer/Options/RealtimeOptions.cs.
