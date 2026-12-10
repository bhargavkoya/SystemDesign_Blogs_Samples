#!/usr/bin/env bash
# Builds, runs the self-test, then starts the service and calls each endpoint once.
set -euo pipefail

cd "$(dirname "$0")/SnowflakeIds"
PORT=5111
rm -f snowflake.lease

dotnet build -c Release

echo
echo "== self-test =="
dotnet run -c Release --no-build -- --selftest

echo
echo "== service =="
dotnet bin/Release/net10.0/SnowflakeIds.dll --urls "http://127.0.0.1:${PORT}" > service.log 2>&1 &
PID=$!
trap 'kill $PID 2>/dev/null || true; rm -f snowflake.lease service.log' EXIT

for _ in $(seq 1 50); do
  if curl -fs "http://127.0.0.1:${PORT}/ids/status" > /dev/null 2>&1; then break; fi
  sleep 0.2
done

echo "GET /ids";              curl -s "http://127.0.0.1:${PORT}/ids";              echo
echo "GET /ids/batch?count=3"; curl -s "http://127.0.0.1:${PORT}/ids/batch?count=3"; echo
ID=$(curl -s "http://127.0.0.1:${PORT}/ids" | sed -E 's/.*"id":"([0-9]+)".*/\1/')
echo "GET /ids/${ID}/decode";  curl -s "http://127.0.0.1:${PORT}/ids/${ID}/decode";  echo
echo "GET /ids/status";       curl -s "http://127.0.0.1:${PORT}/ids/status";       echo
echo "lease file now contains: $(cat snowflake.lease)"
