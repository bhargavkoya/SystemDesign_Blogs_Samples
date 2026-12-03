#!/usr/bin/env bash
# Builds both projects (warnings are errors), then runs the three scenarios against fresh servers.
# Usage: ./run-checks.sh            (about two minutes)
set -euo pipefail
cd "$(dirname "$0")"

dotnet build RealtimeServer -warnaserror --nologo -v q
dotnet build StormClient -warnaserror --nologo -v q

SERVER="RealtimeServer/bin/Debug/net10.0/RealtimeServer.dll"
CLIENT="StormClient/bin/Debug/net10.0/StormClient.dll"
URL="http://localhost:5080"

start_server() {
  pkill -f RealtimeServer.dll 2>/dev/null || true
  sleep 1
  env "$@" dotnet "$SERVER" --urls "$URL" >/tmp/realtime-server.log 2>&1 &
  sleep 4
}

echo "== smoke: three transports, resume, reset =="
start_server Realtime__ReplayBufferSize=50
dotnet "$CLIENT" smoke --url "$URL"

echo
echo "== shed: what each transport says when the server is full =="
start_server Realtime__MaxConnectsPerSecond=1 Realtime__LongPollTimeout=00:00:02
dotnet "$CLIENT" shed --url "$URL"

echo
echo "== storm: 2000 clients, server admits 300 connections/s, all connections dropped at once =="
start_server Realtime__MaxConnectsPerSecond=300
dotnet "$CLIENT" storm --url "$URL" --clients 2000 --ramp 250 --timeline-dir ./timelines

pkill -f RealtimeServer.dll 2>/dev/null || true
