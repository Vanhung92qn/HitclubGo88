# Live Monitor — deploy & 24/7 (lane Live)

Public dashboard: **https://livestream.varder4.online** — a green/red health view of the two Sunwin live
feeds (Tài Xỉu 305, Xóc Đĩa 306) with the real Dealer video (embedded from the upstream player, zero VPS
bandwidth) and live round results. It runs entirely off the VPS through a VN SOCKS5 proxy; the platform's own
ledger is untouched (this is view-only, docs/NHIEM-VU-GAME-LIVESTREAM.md §4.5).

## What runs on the VPS (`51.79.193.45`, all under `/opt/live-monitor/`)

| Piece | What it is |
|---|---|
| `live-monitor` container | The Kestrel monitor (self-contained `LiveMonitor` linux-x64, in `mcr.microsoft.com/dotnet/sdk:10.0`), on the `platform_backend` network, serving `index.html` + `/api/live/state` on `:8899`. All Sunwin traffic goes through the VN SOCKS5 proxy. It reads `--seed-dir=/app/seed` and **hot-reads `seed.json` in place** (every 8 s): a token refresh bumps a generation and the feed reconnects on the fresh token, with **no restart and no blip**. |
| `live-gost` container | `ginuerzh/gost` SOCKS5 relay: listens no-auth on `live-gost:1080`, upstreams to the authenticated VN proxy. Chromium can't do SOCKS5 auth, so the relogin browser points at this. |
| `live-refresh.timer` | systemd timer, every 15 min + 2 min after boot → runs `refresh.sh`. |
| Caddy site block | `livestream.varder4.online { reverse_proxy live-monitor:8899 }` in `/opt/platform/deploy/caddy/Caddyfile` (NO CSP — the dashboard embeds the upstream player iframe). |

## The 24/7 token refresh (why it needs a browser)

Sunwin tokens live ~30 min and there is **no refresh shortcut**: the `/auth/token` endpoint only accepts a
PKCE `code` the Cocos client derives from a client-side-encrypted blob (a raw-HTTP `refresh_token` grant → 400),
and reloading with the `_vid_t` session cookie does **not** auto-trigger OAuth. So the only way to mint fresh
tokens is a real login.

`relogin-full.js` does a headless **login driving the client's own components** (see below). It captures the
`/auth/token` response and reconstructs the **entire** seed from that one response, because the token is
**account-scoped** (one `wsToken` drives both game sockets): the WS auth frame
`[1,"Livestream",username,password,{info,signature,pid,subi}]` (`info` + `signature` come verbatim from the
response), both game WS URLs (`…/websocket?token=<wsToken>`), and the access token for the video auth-stream. It
writes them as one `seed.json` (plus the separate files for the probe).

`refresh.sh` runs the relogin into `seed.new`, validates `seed.json`, and **promotes it atomically** (a rename)
into `seed/`. The monitor hot-reads `seed.json`, so a normal refresh does **not** restart the container — **no
blip**: the feed just reconnects on the fresh token (~2 s, the video iframe keeps playing). A bad/invalid relogin
leaves the running monitor untouched, and the container is (re)created only if it is not running (self-heal / first
run). The feed also reconnects on a connection age cap (18 min) as a backstop, and the video ticket is re-fetched
only when the token changes or nears expiry — so the dashboard iframe reloads rarely.

**Node-based login — NOT pixel coordinates.** The client is a Cocos build with `window.cc` exposed, so
`relogin-full.js` drives the client's own components: it finds the login-entry button by its stable node path
(`unlogged_in_node/btn_login`) and the popup submit by `layout/Node/btn_login`, computes each node's screen
position from the scene graph through the UI camera, and dispatches a real click there. The click follows the
node wherever the layout puts it, so visual re-positioning/resizing does NOT break it — only a prefab node
**rename** would, and then you just update the path suffix (inspect the live scene with the `inspect-cc.js`
pattern: `cc.director.getScene().getComponentsInChildren(cc.Button)` → node paths). The two credential fields are
the popup's DOM inputs, filled directly.

## Secrets (never in the repo)

`/opt/live-monitor/relogin.env` (chmod 600, VPS only) holds `SUNWIN_USERNAME`, `SUNWIN_PASSWORD` (the dedicated
Sunwin account for the VPS, kept separate from the owner's own testing logins — one live session per account),
and `LIVE_PROXY` (the authenticated VN SOCKS5 URL). `/opt/live-monitor/monitor-db.env` (chmod 600, VPS only, only once
the cut-over below is done) holds the monitor's read-only connection string.

## Sunwin tiles from the database (`--sunwin-from-db`, docs/THIET-KE-LIVE.md §4.7 (a))

Sunwin feeds game frames only to the NEWEST socket of a token. Once the worker holds the seed's Sunwin socket
(`LIVE_SUNWIN_ENABLED`), the monitor must open none: its 305/306 tiles are read back from `game.live_round`, logged in as its
own read-only role `live_monitor_reader` (V355: SELECT on that table only), every 1.5 s (`SunwinDatabaseProvider` →
`LiveRoundSnapshotReader`). A tile's freshness is the mirror's newest `updated_at` — not the time of the read — judged over
180 s (the mirror only moves when a round opens and when its result lands). The 305/306 video is unchanged (auth-stream is
HTTP, not the feed socket). Every other tile keeps its own feed.

The ONE knob is the env file `/opt/live-monitor/monitor-db.env` (root, mode 600):

```
LIVE_MONITOR_DB=Host=postgres;Database=platform;Username=live_monitor_reader;Password=<LIVE_MONITOR_DB_PASSWORD>;GSS Encryption Mode=Disable
```

Present ⇒ `refresh.sh` creates the monitor with `--env-file` + `--sunwin-from-db`; absent ⇒ the monitor's own socket, as
before. The monitor refuses to start (exit 2) on the flag without a valid `LIVE_MONITOR_DB` rather than fall back to a
socket of its own (that would mute the worker). The value never goes on a command line nor into a log.

Cut-over — never both sides on the socket (§4.7 (c)), monitor FIRST:
1. Lead sets `LIVE_MONITOR_DB_PASSWORD` in `/opt/platform-env/.env` and runs the migrator (a deploy): the role can log in
   only after that.
2. Write `monitor-db.env` with the same value (`umask 077`; never echo it).
3. `docker rm -f live-monitor && systemctl start live-refresh.service` (a plain `docker restart` keeps the old arguments),
   then restart `sxx-collector`, as after every monitor restart. Check: `docker logs live-monitor` has
   `Sunwin DB reader: tiles 305,306 read from game.live_round` and no Sunwin feed connect for 305/306.
4. Only then `LIVE_SUNWIN_ENABLED=true` for the worker. The 305/306 tiles stand still until its first round lands.

Roll back: worker's `LIVE_SUNWIN_ENABLED` off FIRST, then remove `monitor-db.env` and repeat step 3.

## Redeploy

- **Dashboard/monitor code**: publish `backend/tools/live-monitor` self-contained linux-x64, gzip, scp to
  `/opt/live-monitor/LiveMonitor`, then `systemctl start live-refresh.service` (or let the timer fire) to pick it up.
- **Dashboard HTML**: scp `index.html` to `/opt/live-monitor/index.html` (picked up on the next recreate).
- **Relogin logic / coordinates**: scp `relogin-full.js`.
- Logs: `/opt/live-monitor/refresh.log`; `docker logs live-monitor`; `systemctl list-timers live-refresh.timer`.
