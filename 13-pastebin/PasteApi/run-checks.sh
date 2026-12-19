#!/usr/bin/env bash
# Runs the in-process self-test, then starts the service and exercises it with curl.
set -euo pipefail
cd "$(dirname "$0")"

URL="http://127.0.0.1:5080"

# Tiny numbers so expiry is visible in seconds. Production defaults live in appsettings.json.
export Paste__MinTtlSeconds=1
export Paste__SweepIntervalSeconds=1
export Paste__OrphanScanEverySweeps=5
export Paste__OrphanGraceSeconds=2
export Paste__BlobRoot="$(mktemp -d)"

echo "== self-test"
dotnet run -- --selftest

echo
echo "== build + start"
dotnet build --nologo -v quiet
dotnet run --no-build --urls "$URL" > server.log 2>&1 &
SERVER_PID=$!
trap 'kill $SERVER_PID 2>/dev/null || true' EXIT

for _ in $(seq 1 40); do
  curl -s -o /dev/null "$URL/admin/stats" && break
  sleep 0.25
done

TEXT='Content-Type: text/plain'

echo
echo "== create (ttl=3)"
curl -s -i -X POST "$URL/pastes?ttl=3" -H "$TEXT" --data-binary $'hello from curl\n' | tr -d '\r' | grep -Ei '^(HTTP|location|content-type)|^\{' || true
KEY=$(curl -s -X POST "$URL/pastes?ttl=3" -H "$TEXT" --data-binary 'second paste' | sed -E 's/.*"key":"([^"]+)".*/\1/')

echo
echo "== default curl content type (form) -> 415"
curl -s -o /dev/null -w '%{http_code}\n' -X POST "$URL/pastes" --data-binary 'x'

echo
echo "== read while alive"
curl -s -i "$URL/p/$KEY" | tr -d '\r' | grep -Ei '^(HTTP|cache-control|content-type|x-content-type-options)|second paste' || true

echo
echo "== too large (300000 bytes) -> 413"
head -c 300000 /dev/zero | tr '\0' 'a' | curl -s -o /dev/null -w '%{http_code}\n' -X POST "$URL/pastes" -H "$TEXT" --data-binary @-

echo "== empty body -> 400"
curl -s -o /dev/null -w '%{http_code}\n' -X POST "$URL/pastes" -H "$TEXT" --data-binary ''

echo "== ttl=0 -> 400, ttl=99999999 -> 400"
curl -s -o /dev/null -w '%{http_code}\n' -X POST "$URL/pastes?ttl=0" -H "$TEXT" --data-binary 'x'
curl -s -o /dev/null -w '%{http_code}\n' -X POST "$URL/pastes?ttl=99999999" -H "$TEXT" --data-binary 'x'

echo "== malformed key -> 404"
curl -s -o /dev/null -w '%{http_code}\n' "$URL/p/not-a-key"

echo
echo "== wait 5 s, read again -> 404"
sleep 5
curl -s -o /dev/null -w '%{http_code}\n' "$URL/p/$KEY"

echo
echo "== stats after the sweeper has run"
curl -s "$URL/admin/stats"
echo
