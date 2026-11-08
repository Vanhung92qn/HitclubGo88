# Live Monitor — deploy & 24/7 (lane Live)

Public dashboard: **https://livestream.varder4.online** — a green/red health view of the two Sunwin live
feeds (Tài Xỉu 305, Xóc Đĩa 306) with the real Dealer video (embedded from the upstream player, zero VPS
bandwidth) and live round results. It runs entirely off the VPS through a VN SOCKS5 proxy; the platform's own
ledger is untouched (this is view-only, docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5).

## What runs on the VPS (`51.79.193.45`, all under `/opt/live-monitor/`)

| Piece | What it is |
|---|---|
| `live-monitor` container | The Kestrel monitor (self-contained `LiveMonitor` linux-x64, in `mcr.microsoft.com/dotnet/sdk:10.0`), on the `platform_backend` network, serving `index.html` + `/api/live/state` on `:8899`. All Sunwin traffic goes through the VN SOCKS5 proxy. |
| `live-gost` container | `ginuerzh/gost` SOCKS5 relay: listens no-auth on `live-gost:1080`, upstreams to the authenticated VN proxy. Chromium can't do SOCKS5 auth, so the relogin browser points at this. |
| `live-refresh.timer` | systemd timer, every 15 min + 2 min after boot → runs `refresh.sh`. |
| Caddy site block | `livestream.varder4.online { reverse_proxy live-monitor:8899 }` in `/opt/platform/deploy/caddy/Caddyfile` (NO CSP — the dashboard embeds the upstream player iframe). |

## The 24/7 token refresh (why it needs a browser)

Sunwin tokens live ~30 min and there is **no refresh shortcut**: the `/auth/token` endpoint only accepts a
PKCE `code` the Cocos client derives from a client-side-encrypted blob (a raw-HTTP `refresh_token` grant → 400),
and reloading with the `_vid_t` session cookie does **not** auto-trigger OAuth. So the only way to mint fresh
tokens is a real login.

`relogin-full.js` does a headless **canvas login** (the login UI is a Cocos WebGL canvas, not a form):
clicks `ĐĂNG NHẬP` → fills the two DOM inputs → clicks submit → captures the `/auth/token` response. From that
one response it reconstructs the **entire** seed, because the token is **account-scoped** (one `wsToken` drives
both game sockets): the WS auth frame `[1,"Livestream",username,password,{info,signature,pid,subi}]`
(`info` + `signature` come verbatim from the response), both `ws-*.url` (`…/websocket?token=<wsToken>`), and
`storage.json` (`user_token` = accessToken for the video auth-stream).

`refresh.sh` runs the relogin into `seed.new`, validates it, promotes it to `seed/`, and recreates the
`live-monitor` container with the fresh WS URLs (a bad relogin leaves the running monitor untouched). The
monitor reads the seed at startup, so each refresh is a ~12 s recreate blip; the dashboard re-settles to green.

🔴 **Calibrated canvas coordinates** (in `relogin-full.js`, `2026-11-08`): login button `755,30`; username
`640,347`; password `640,423`; submit `727,500`. These break if Sunwin changes the client UI — recalibrate with
a headful screenshot (`boot-shot.js` pattern) and update the `LX/LY/UX/UY/PX/PY/SX/SY` defaults.

## Secrets (never in the repo)

`/opt/live-monitor/relogin.env` (chmod 600, VPS only) holds `SUNWIN_USERNAME`, `SUNWIN_PASSWORD` (the dedicated
Sunwin account for the VPS, kept separate from the owner's own testing logins — one live session per account),
and `LIVE_PROXY` (the authenticated VN SOCKS5 URL).

## Redeploy

- **Dashboard/monitor code**: publish `backend/tools/live-monitor` self-contained linux-x64, gzip, scp to
  `/opt/live-monitor/LiveMonitor`, then `systemctl start live-refresh.service` (or let the timer fire) to pick it up.
- **Dashboard HTML**: scp `index.html` to `/opt/live-monitor/index.html` (picked up on the next recreate).
- **Relogin logic / coordinates**: scp `relogin-full.js`.
- Logs: `/opt/live-monitor/refresh.log`; `docker logs live-monitor`; `systemctl list-timers live-refresh.timer`.
