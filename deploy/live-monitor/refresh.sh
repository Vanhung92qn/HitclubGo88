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
    -e SUNWIN_URL=https://web.sunwin.amsterdam/?affId=Sunwin -e LIVE_WEB_ORIGIN=https://web.sunwin.amsterdam \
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

# 789Club backup operator (atpman.net): refresh its own seed from the SAME relogin with 789 env (LIVE_* overrides + the 789
# login-button path). Failure-tolerant — a 789 hiccup never disturbs Sunwin, already promoted above. The monitor hot-reads
# seed-789/seed.json under game ids 1305/1306 (isolated feed, for failover when Sunwin is in maintenance).
if [ -n "${CLUB789_USERNAME:-}" ]; then
  echo "$(ts) refresh: 789 relogin start" >> "$LOG"
  rm -rf /opt/live-monitor/seed-789.new; mkdir -p /opt/live-monitor/seed-789.new
  if docker run --rm --network platform_backend -v /opt/live-monitor:/work -w /work \
      -e SUNWIN_URL=https://play.789club.voting/ \
      -e SUNWIN_USERNAME="$CLUB789_USERNAME" -e SUNWIN_PASSWORD="$CLUB789_PASSWORD" \
      -e LIVE_WEB_ORIGIN=https://play.789club.voting \
      -e LIVE_WS_TX=wss://ws-taixiu-ls.atpman.net/websocket \
      -e LIVE_WS_XD=wss://ws-xocdia-ls.atpman.net/websocket \
      -e LIVE_OPEN_LOGIN=root_footer/btn_login \
      -e WS_PROXY=socks5://live-gost:1080 -e OUT=/work/seed-789.new -e HEADLESS=1 \
      mcr.microsoft.com/playwright:v1.59.1-jammy node relogin-full.js >> "$LOG" 2>&1 \
     && grep -qF "\"authFrame\":\"[1," /opt/live-monitor/seed-789.new/seed.json 2>/dev/null \
     && grep -qF "token=" /opt/live-monitor/seed-789.new/seed.json 2>/dev/null; then
    mkdir -p /opt/live-monitor/seed-789
    mv -f /opt/live-monitor/seed-789.new/seed.json /opt/live-monitor/seed-789/seed.json
    echo "$(ts) refresh: 789 seed promoted" >> "$LOG"
  else
    echo "$(ts) 789 relogin failed/invalid; keeping current 789 seed" >> "$LOG"
  fi
fi

# HITCLUB (v.hitclub.dealer) headless refresh. HITCLUB's login needs a human captcha, so it cannot be driven headlessly —
# but a stored token + isAutoLogin auto-logs-in captcha-free (relogin-hit.js), keeping the account alive and re-injecting a
# fresh token. Runs ONLY once a hit-seed exists (the FIRST token comes from a human captcha login, pushed from the browser
# to /api/live/hit-seed). Failure-tolerant — a HITCLUB hiccup never disturbs Sunwin/789, and a dead session (auth-login
# stops working) just logs a note; the operator re-seeds with the browser bookmarklet.
# A PAUSED file in the seed directory switches the gate off (its keepers are stopped too): no relogin browser every 15 min
# for a session nobody holds. README.md "Pausing and resuming a gate".
if [ -f /opt/live-monitor/seed-hit/hit-seed.json ] && [ ! -f /opt/live-monitor/seed-hit/PAUSED ] \
   && ! docker ps --filter "name=^/hit-keeper$" --filter status=running -q | grep -q .; then
  echo "$(ts) refresh: HITCLUB relogin start (keeper not running)" >> "$LOG"
  if docker run --rm --network platform_backend -v /opt/live-monitor:/work -w /work \
      -e HIT_SEED=/work/seed-hit/hit-seed.json \
      -e WS_PROXY=socks5://live-gost:1080 -e HEADLESS=1 \
      mcr.microsoft.com/playwright:v1.59.1-jammy node relogin-hit.js >> "$LOG" 2>&1; then
    echo "$(ts) refresh: HITCLUB hit-seed refreshed" >> "$LOG"
  else
    echo "$(ts) HITCLUB relogin failed (session may be dead; re-seed via the browser bookmarklet)" >> "$LOG"
  fi
fi

# B52 (play.b52r.club) headless refresh — the SAME captcha-free auto-login as HITCLUB (same Cocos 2.1.3 client), so it reuses
# relogin-hit.js parameterised for B52 (its URL, seed file, inject endpoint and the enviroment key). Runs ONLY once a b52-seed
# exists (the FIRST token comes from a human captcha login, pushed browser → /api/live/b52-seed). Failure-tolerant.
# seed-b52/PAUSED switches it off, as for HITCLUB above.
if [ -f /opt/live-monitor/seed-b52/b52-seed.json ] && [ ! -f /opt/live-monitor/seed-b52/PAUSED ]; then
  echo "$(ts) refresh: B52 relogin start" >> "$LOG"
  if docker run --rm --network platform_backend -v /opt/live-monitor:/work -w /work \
      -e HIT_SEED=/work/seed-b52/b52-seed.json \
      -e HIT_URL=https://play.b52r.club/ \
      -e INJECT_URL=http://live-monitor:8899/api/live/b52-seed \
      -e ENVIROMENT=b52 \
      -e WS_PROXY=socks5://live-gost:1080 -e HEADLESS=1 \
      mcr.microsoft.com/playwright:v1.59.1-jammy node relogin-hit.js >> "$LOG" 2>&1; then
    echo "$(ts) refresh: B52 b52-seed refreshed" >> "$LOG"
  else
    echo "$(ts) B52 relogin failed (session may be dead; re-seed via the browser bookmarklet)" >> "$LOG"
  fi
fi

# --sunwin-from-db (docs/THIET-KE-LIVE.md §4.7 (a)). ONE knob: the mode-600 env file holding the monitor's read-only connection
# string (LIVE_MONITOR_DB, role live_monitor_reader). Present => the monitor reads its 305/306 tiles back from game.live_round and
# opens no Sunwin socket (the worker holds the seed's); absent => the monitor's own socket, as before. The flag only ever comes
# WITH the file, so "the flag without a connection string" (the monitor then refuses to start) cannot come from here, and the
# value reaches neither argv nor a log. Cut over / roll back: README.md, "Sunwin tiles from the database".
MONITOR_DB_ENV=/opt/live-monitor/monitor-db.env
FROM_DB_ENV=()
FROM_DB_FLAG=()
if [ -f "$MONITOR_DB_ENV" ]; then
  FROM_DB_ENV=(--env-file "$MONITOR_DB_ENV")
  FROM_DB_FLAG=(--sunwin-from-db)
  [ "$(stat -c %a "$MONITOR_DB_ENV")" = "600" ] || echo "$(ts) WARNING: $MONITOR_DB_ENV is not mode 600" >> "$LOG"
fi

# Self-heal: create the monitor only if it is not already running.
if ! docker ps --filter "name=^/live-monitor$" --filter status=running -q | grep -q .; then
  echo "$(ts) monitor not running; creating with --seed-dir (Sunwin tiles: ${FROM_DB_FLAG[*]:-own socket})" >> "$LOG"
  docker rm -f live-monitor >/dev/null 2>&1 || true
  docker run -d --name live-monitor --restart unless-stopped \
    --network platform_backend -v /opt/live-monitor:/app -w /app \
    -e DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 "${FROM_DB_ENV[@]}" \
    mcr.microsoft.com/dotnet/sdk:10.0 \
    /app/LiveMonitor --html=/app/index.html --port=8899 \
    --proxy="$LIVE_PROXY" --seed-dir=/app/seed --seed-dir-789=/app/seed-789 \
    --seed-dir-hit=/app/seed-hit --hit-inject-key="$HIT_INJECT_KEY" \
    --seed-dir-b52=/app/seed-b52 "${FROM_DB_FLAG[@]}" \
    --config-url=https://raw.githubusercontent.com/dev-yon/web_s_config/refs/heads/main/swebv363.json --brand=sun.win \
    >> "$LOG" 2>&1
fi
