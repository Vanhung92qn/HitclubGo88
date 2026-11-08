#!/usr/bin/env bash
# Live 24/7 token refresh: headless node-based login (through gost) -> reconstruct seed -> promote seed.json ATOMICALLY.
# The monitor hot-reads seed.json, so a normal refresh does NOT restart it (no blip). A failed/invalid relogin leaves the
# running monitor untouched. The monitor is (re)created only if it is not running (self-heal / first run).
set -uo pipefail
cd /opt/live-monitor
set -a; . /opt/live-monitor/relogin.env; set +a
LOG=/opt/live-monitor/refresh.log
ts() { date -u +%Y-%m-%dT%H:%M:%SZ; }

run_relogin() {
  docker run --rm --network platform_backend -v /opt/live-monitor:/work -w /work \
    -e SUNWIN_USERNAME="$SUNWIN_USERNAME" -e SUNWIN_PASSWORD="$SUNWIN_PASSWORD" \
    -e WS_PROXY=socks5://live-gost:1080 -e OUT=/work/seed.new -e HEADLESS=1 \
    mcr.microsoft.com/playwright:v1.59.1-jammy node relogin-full.js >> "$LOG" 2>&1
}

echo "$(ts) refresh: relogin start" >> "$LOG"
rm -rf /opt/live-monitor/seed.new; mkdir -p /opt/live-monitor/seed.new
run_relogin || { echo "$(ts) relogin failed; retry once" >> "$LOG"; sleep 5; run_relogin || { echo "$(ts) relogin failed twice; keep current" >> "$LOG"; exit 1; }; }

if ! grep -qF "\"authFrame\":\"[1," /opt/live-monitor/seed.new/seed.json 2>/dev/null || ! grep -qF "token=" /opt/live-monitor/seed.new/seed.json 2>/dev/null; then
  echo "$(ts) BAD seed.json; keep current monitor" >> "$LOG"; exit 1
fi

mkdir -p /opt/live-monitor/seed
# Atomic promote (rename on the same filesystem): the monitor never reads a half-written seed.json.
mv -f /opt/live-monitor/seed.new/seed.json /opt/live-monitor/seed/seed.json
cp -f /opt/live-monitor/seed.new/* /opt/live-monitor/seed/ 2>/dev/null || true
echo "$(ts) refresh: seed.json promoted (monitor hot-reloads, no restart)" >> "$LOG"

# Self-heal: create the monitor only if it is not already running.
if ! docker ps --filter "name=^/live-monitor$" --filter status=running -q | grep -q .; then
  echo "$(ts) monitor not running; creating with --seed-dir" >> "$LOG"
  docker rm -f live-monitor >/dev/null 2>&1 || true
  docker run -d --name live-monitor --restart unless-stopped \
    --network platform_backend -v /opt/live-monitor:/app -w /app \
    -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
    mcr.microsoft.com/dotnet/sdk:10.0 \
    /app/LiveMonitor --html=/app/index.html --port=8899 \
    --proxy="$LIVE_PROXY" --seed-dir=/app/seed \
    --config-url=https://raw.githubusercontent.com/dev-yon/web_s_config/refs/heads/main/swebv363.json --brand=sun.win \
    >> "$LOG" 2>&1
fi
