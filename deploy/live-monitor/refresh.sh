#!/usr/bin/env bash
# Live 24/7 token refresh: headless canvas login (through gost) -> reconstruct seed -> recreate the monitor.
# A failed/!bad relogin leaves the running monitor untouched (stages into seed.new, promotes only when valid).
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

if ! head -c 20 /opt/live-monitor/seed.new/auth-tx.json 2>/dev/null | grep -q "^\[1,\"Livestream\""; then
  echo "$(ts) BAD auth frame; keep current monitor" >> "$LOG"; exit 1
fi
if ! grep -q "token=" /opt/live-monitor/seed.new/ws-tx.url 2>/dev/null; then
  echo "$(ts) BAD ws url; keep current monitor" >> "$LOG"; exit 1
fi

cp -f /opt/live-monitor/seed.new/* /opt/live-monitor/seed/
TX=$(cat /opt/live-monitor/seed/ws-tx.url); XD=$(cat /opt/live-monitor/seed/ws-xd.url)

docker rm -f live-monitor >/dev/null 2>&1 || true
docker run -d --name live-monitor --restart unless-stopped \
  --network platform_backend -v /opt/live-monitor:/app -w /app \
  -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  /app/LiveMonitor --html=/app/index.html --port=8899 \
  --proxy="$LIVE_PROXY" \
  --storage=/app/seed/storage.json \
  --auth-tx=/app/seed/auth-tx.json --ws-tx="$TX" \
  --auth-xd=/app/seed/auth-xd.json --ws-xd="$XD" \
  --config-url=https://raw.githubusercontent.com/dev-yon/web_s_config/refs/heads/main/swebv363.json --brand=sun.win \
  >> "$LOG" 2>&1
echo "$(ts) refresh: monitor recreated with fresh seed" >> "$LOG"
