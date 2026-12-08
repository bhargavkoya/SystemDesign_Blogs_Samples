#!/usr/bin/env bash
# Builds with warnings as errors, runs the self-test, then starts the API and sends bursts with curl.
# Usage: ./run-checks.sh   (from the folder that contains RateLimiterLab/)
set -euo pipefail

cd "$(dirname "$0")/RateLimiterLab"

echo "=== build (warnings are errors) ==="
dotnet build -c Release -warnaserror

echo
echo "=== self-test ==="
dotnet run -c Release --no-build -- --selftest

echo
echo "=== HTTP checks ==="
export ASPNETCORE_URLS="http://127.0.0.1:5088"
dotnet run -c Release --no-build > /tmp/ratelimiterlab.log 2>&1 &
SERVER_PID=$!
trap 'kill "$SERVER_PID" 2>/dev/null || true' EXIT

for _ in $(seq 1 50); do
  curl -s -o /dev/null "$ASPNETCORE_URLS/limiter/status" && break
  sleep 0.2
done

burst() {  # burst <path> <count> <client-id>   prints "<count> <status code>" lines
  for _ in $(seq 1 "$2"); do
    curl -s -o /dev/null -w "%{http_code}\n" -H "X-Client-Id: $3" "$ASPNETCORE_URLS$1"
  done | sort | uniq -c
}

echo "--- 30 x GET /api/ping from one client (bucket 20, refill 5/s)"
burst /api/ping 30 alice

echo "--- 6 x GET /api/report/1 from another client (cost 5 each)"
burst /api/report/1 6 bob

echo "--- one more report call from that client: status and Retry-After"
curl -s -i -H "X-Client-Id: bob" "$ASPNETCORE_URLS/api/report/1" | grep -i -E '^(HTTP|retry-after)'

echo "--- 30 x GET /builtin/ping from one client (built-in limiter, 20 tokens, +5 per second)"
burst /builtin/ping 30 carol

echo "--- limiter status"
curl -s "$ASPNETCORE_URLS/limiter/status"
echo
