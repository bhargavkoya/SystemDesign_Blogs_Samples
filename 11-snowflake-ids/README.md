# SnowflakeIds (post 11 sample)

.NET 10, controller-based ASP.NET Core, no extra NuGet packages.

    dotnet new web -n SnowflakeIds -f net10.0
    # replace the generated files with the ones in this folder, then:
    ./run-checks.sh

`./run-checks.sh` builds, runs `--selftest`, starts the service on 127.0.0.1:5111 and calls each endpoint once.
