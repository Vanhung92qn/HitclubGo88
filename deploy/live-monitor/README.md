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

## The browser containers (sxx-collector and the HIT/B52 keepers)

| Container | Runs | Gate |
|---|---|---|
| `sxx-collector` | `collect-sxx.js`, headless | SXXBet 1330–1335 |
| `b52-vnc` | `start-b52vnc.sh` → `b52-login-keeper.js`, headful over noVNC | B52 1320/1321 |
| `hit-vnc` | the same script with HIT's env (`B52_URL`, `TOKEN_PREFIX=1-`…) | HITCLUB 1310/1311 |
| `hit-keeper` | `hit-keeper.js`, headless | HITCLUB 1310/1311 |

Nobody watches these pages, but a game page draws 60 frames a second and with no GPU every frame is drawn in software. Measured
2026-11-22: 2.4 + 1.4 + 0.8 cores in the three gpu-processes, ~1.3 MB/s of disk writes per keeper, and 1,286 zombie processes. So
(`chrome-light.js`):

- once the session is up (the collector has entered its tables; a keeper's token is accepted by the monitor) the page draws
  `FRAME_CAP` frames a second (default 4; `0` lifts it) and its CSS / Web animations are paused (the compositor runs those
  with no script). The collector's page is also made invisible (`hide`): its AllBet page puts a modal over the
  still-updating table after ~3 minutes, which kept a core busy with everything else paused. Login, scene loads and a human
  on noVNC run at full pace;
- the page is 960×600 (the VNC screen 1024×720);
- the containers run with `--shm-size=512m`, so Chrome keeps its frames in memory instead of `/tmp` on the disk
  (`--disable-dev-shm-usage` is added back only when `/dev/shm` is under 256 MB);
- the containers run with `--init`: the outer loops restart the browser (the collector every hour), and without an init
  process the dead Chrome children were never reaped.

Create them (a plain `docker restart` keeps the old arguments; the profiles and seeds live on `/opt/live-monitor`, so a
re-create keeps the logged-in session — no new login while the session is still alive):

```
docker run -d --name sxx-collector --init --shm-size=512m --restart unless-stopped --network platform_backend \
  --log-opt max-size=50m --log-opt max-file=5 -v /opt/live-monitor:/work -w /work \
  -e WS_PROXY=socks5://live-gost:1080 mcr.microsoft.com/playwright:v1.59.1-jammy node collect-sxx.js

docker run -d --name b52-vnc --init --shm-size=512m --restart unless-stopped --network platform_backend \
  --log-opt max-size=50m --log-opt max-file=5 -v /opt/live-monitor:/work -w /work \
  -e WS_PROXY=socks5://live-gost:1080 -e VNC_PASS="$(cat /opt/live-monitor/b52-vnc.pass)" \
  ae-sexy-vnc:1 bash /work/start-b52vnc.sh

docker run -d --name hit-vnc --init --shm-size=512m --restart unless-stopped --network platform_backend \
  --log-opt max-size=50m --log-opt max-file=5 -v /opt/live-monitor:/work -w /work \
  -e B52_URL=https://v.hitclub.one/ -e INJECT_URL=http://live-monitor:8899/api/live/hit-seed -e TOKEN_PREFIX=1- \
  -e KEEPER_TAG=HIT-VNC -e PROFILE_DIR=/work/hit-vnc-profile -e WS_PROXY=socks5://live-gost:1080 \
  -e VNC_PASS="$(cat /opt/live-monitor/hit-vnc.pass)" ae-sexy-vnc:1 bash /work/start-b52vnc.sh

docker run -d --name hit-keeper --init --shm-size=512m --restart unless-stopped --network platform_backend \
  --log-opt max-size=50m --log-opt max-file=5 -v /opt/live-monitor:/work -w /work \
  -e HIT_SEED=/work/seed-hit/hit-seed.json -e HEADLESS=1 -e WS_PROXY=socks5://live-gost:1080 \
  mcr.microsoft.com/playwright:v1.59.1-jammy node hit-keeper.js
```

Restart `sxx-collector` after every monitor restart (it re-posts the video URLs within 30 s anyway).

### Pausing and resuming a gate

HITCLUB and B52 are paused since 2026-11-22 (the owner does not use them yet; both tiles were already dark). A paused gate has
its containers stopped (still created with the flags above) and a `PAUSED` file in its seed directory, which makes `refresh.sh`
skip its 15-minute relogin browser.

- Pause B52: `touch /opt/live-monitor/seed-b52/PAUSED && docker stop b52-vnc`
- Pause HITCLUB: `touch /opt/live-monitor/seed-hit/PAUSED && docker stop hit-vnc hit-keeper`
- Resume B52: `rm /opt/live-monitor/seed-b52/PAUSED && docker start b52-vnc`
- Resume HITCLUB: `rm /opt/live-monitor/seed-hit/PAUSED && docker start hit-vnc hit-keeper`

After a pause of more than a few hours the session is dead (B52 ~19 h, HITCLUB the same TTL): log in once over noVNC (captcha)
and the keeper pushes the fresh token itself, as on the first day.

## HITCLUB frame recorder (`--hit-frames-dir`, off by default)

For docs/cong/THIET-KE-LIVE-DOI-B.md §7 measurement 8: what the HITCLUB upstream sends when a Live jackpot pays. With
`--hit-frames-dir=/app/hit-frames` on the monitor's `docker run` (that is `/opt/live-monitor/hit-frames` on the host), the HITCLUB
feed (1310 / 1311 only; never B52) also writes, per game, `hit-frames-<game>.jsonl`, one line a frame
`{at, game, cmd, sid, capture, frame}`:

- a round whose opening frame (15005 / 14005) says `iJp` is captured from that frame to the next opening: its opening, its result
  (15006 / 14006) and the jackpot event (15100 / 14100), `capture` = `jackpot`; plus the game's first ordinary round, `ordinary`, to compare;
- at most 5 jackpot rounds a game and 5 MB a file, then that game stops (said once in `docker logs live-monitor`); no rotation;
- the seed's access token and the feed account's id are masked out of every frame (`***token***`, `***account***`): the frame is parsed,
  every name and value masked as it reads once its JSON escapes are undone (`\/`, `\u002B`…) — the token also URL-encoded, as a URL with
  `?token=` carries it (`%2F`, `%2B`, `%3D`, either case) —, and written anew (compact, so `frame` is the
  upstream's JSON re-serialized, not its bytes; a number that is the account id becomes the string `"***account***"`). The line is then read
  back: a secret still in it, in any form, is never written and ends that game's recording (a Warning). A connection whose token or account
  id cannot be read writes nothing (a Warning, once a game);
- the jackpot event (15100 / 14100) names HITCLUB's own players: every string in it, and every number under a name ending in `id` (but `sid`
  and `gid`), is written as an alias `p1`, `p2`… (one value one alias for a game while the monitor runs; a restart starts again at `p1`),
  its names, amounts and round as they are. The clients never read that frame, so which of its fields name a person is not known: a numeric
  player id under another name (say `u`) would be kept. Whoever turns the flag on decides whether that is acceptable;
- a frame that does not parse, a mask that fails, or a write that fails is logged once and ends that game's recording; the feed goes on
  (the recorder never throws into it);
- when a captured round closes (at the next opening) and when a file reaches its cap, the whole file is read back with the same check,
  against every token and account id seen since the monitor started. The log says `HIT frame recorder (game G): N lines, B bytes of <path>
  read back, none holds a secret`, or a Warning ending in `recording ended, do not take the file`. **Before taking a file**: its newest such
  line must be the clean one, and its N and B must equal `wc -l < <file>` and `stat -c %s <file>`; anything else, do not take it (a
  round still open when the monitor stopped was never read back).

`refresh.sh` does not pass the flag: adding it is a monitor change (lead + owner). Start line in `docker logs live-monitor`:
`== HITCLUB frame recorder on: /app/hit-frames …`. Once the captures are taken, drop the flag again; the files stay until removed by hand.

## Redeploy

- **Dashboard/monitor code**: publish `backend/tools/live-monitor` self-contained linux-x64, gzip, scp to
  `/opt/live-monitor/LiveMonitor`, then `systemctl start live-refresh.service` (or let the timer fire) to pick it up.
- **Dashboard HTML**: scp `index.html` to `/opt/live-monitor/index.html` (picked up on the next recreate).
- **Relogin logic / coordinates**: scp `relogin-full.js`.
- Logs: `/opt/live-monitor/refresh.log`; `docker logs live-monitor`; `systemctl list-timers live-refresh.timer`.
