#!/usr/bin/env bash
# Run from the folder that contains UrlShortener/. Needs the .NET 10 SDK.
set -euo pipefail
cd UrlShortener
dotnet build -c Release
dotnet run -c Release --no-build -- --selftest
