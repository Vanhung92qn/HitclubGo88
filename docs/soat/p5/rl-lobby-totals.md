# Adversarial review — `p5/lobby-live-totals` (anonymous `fetch-tai-xiu-totals`, client patch #5)

Read only. Server `C:\SourceCode-g` at `56f543a` (the branch merged main `1809d1c` while I was reading; `git diff ee87fca
HEAD` leaves the branch's own files untouched). Client `C:\SourceCode-Client-g` at `c9ea9800`. Nothing was built or run:
every statement is from code, and where framework behaviour decides, I say so.

No CRITICAL and no HIGH found: no field or timing gives the result away, no immutable client name changed, sign-ins
cannot be starved through this endpoint, and the release order holds. Three MEDIUM, the rest LOW.

## Findings

### L-1 [MEDIUM] The client never lets go of a number: any failure freezes the last totals on the icon for as long as it lasts
- **Where.** Client `assets/lobby/_restored_scripts/r001/TaiXiuGameItemView.ts:166-172` (`text == null` or
  `status !== 0` → return, amounts untouched), `:131-151`. Server `backend/src/Platform.Api/Lobby/TaiXiuLiveTotals.cs:20-21,
  61-64`: the server refuses to serve a read older than 5 s because "a number older than this is no longer the round's".
- **Scenarios** (what a logged-out visitor sees is always the same: the last pair, shown as live, across rounds):
  1. Database out for 10 minutes: 503 from second 5 on; the icon shows second 0's totals for 10 minutes (~9 rounds).
  2. Server rollback (the documented order: server first). Pages booted on the new server keep `LobbyDomainURL` — get-bid
     is read only when the lobby scene loads (`BEConfigLoaderView.ts:187-198, 213-224`) — and poll a route the old api
     does not have: 404 every 3 s, frozen totals until the tab is reloaded.
  3. A refusal by the limiter (L-9), an api restart (502 from Caddy), a dead network.
- **Why the tests miss it.** "Keeps what it shows" is the harness's pass condition (`e2e/self-test.mjs` `totals-status`
  proves the icon stays 0). No case answers a non-zero pair and then stops answering.
- **Refutation tried.** Looked for any expiry: `liveTotalsAskedAt` is only the in-flight guard; the three event
  listeners (`:71-100`) are fed by the minigame socket, which a logged-out page does not have. None.
- **Fix direction.** Remember when the last status-0 answer arrived; past ~10 s without one (server's 5 s + a tick) put
  both sides back to 0 through `forceUpdateAmount(0, 0, true)`, plus a stub case "answers, then stops". It is a change the
  player sees, so the owner chooses between 0 and hiding the amounts (CLAUDE.md §7).
- **Confidence.** 0.9 on the behaviour. Severity rests on reading "published numbers are real numbers" as "current".

### L-2 [MEDIUM] Every poll writes two Information log lines: the api's log window shrinks from days to minutes
- **Where.** `backend/src/Platform.Infrastructure/Hosting/PlatformHostingExtensions.cs:25-33`: providers cleared, JSON
  console added, ONE filter (`Microsoft.AspNetCore.Hosting.Diagnostics` → Warning). No `appsettings*.json` is tracked
  (`git ls-files | grep -i appsettings` is empty), no `Logging__*` in `deploy/`. So the minimum level is Information for
  every other category, including `Microsoft.AspNetCore.Routing.EndpointMiddleware`, which logs "Executing endpoint …"
  and "Executed endpoint …" at Information for each request that reaches an endpoint.
- **Scenario.** 3,400 logged-out lobbies = 1,133 requests/s = ~2,270 lines/s, roughly 1 MB/s once Docker wraps them
  (~0.3 KB/s per lobby). Container logs are capped at 5 × 50 MB (`deploy/scripts/bootstrap-vps.sh:29-32`): the whole
  window turns over in about 4 minutes. The lines an operator needs — "An /id command failed", the throttled
  `TaiXiuLiveTotals` warnings (`TaiXiuLiveTotals.cs:95-112`, one per 10 s precisely to stay readable), the sign-up /
  sign-in lines (`PostgresIdentityService.cs:963-966`) — are gone minutes after they are written. Even 100 lobbies cut
  retention to about two hours.
- **Why the tests miss it.** No test or harness counts log lines per request; before this branch the api saw a handful
  of REST calls per page load, so the lines were noise, not volume. Requests the limiter refuses never reach the endpoint
  middleware and are not logged.
- **Not verified by running.** The level of those two lines is from my knowledge of ASP.NET Core's source, not from a
  log. One command on staging settles it: `docker logs --since 60s <api> | grep -c EndpointMiddleware` after a
  boot-to-login run.
- **Fix direction.** A second filter (`Microsoft.AspNetCore.Routing.EndpointMiddleware`, or all of
  `Microsoft.AspNetCore`, → Warning) in `AddPlatformLogging`, and a test that a served poll writes no line.
- **Confidence.** 0.8.

### L-3 [MEDIUM] On staging the icon check compares 0 with 0, and nothing tests the logged-in / logged-out transitions
- **Where.** `e2e/boot-to-login.mjs:933-938` (any pair the command returned passes, 0 / 0 included);
  `deploy/scripts/stage.sh:129` runs `boot-to-login` first, on a stack nobody has bet on.
- **Scenario.** A client build whose apply path is broken — wrong field path, inverted status test, `forceUpdateAmount`
  not reached — asks at the right pace and shows 0 / 0. The server says 0 / 0. `totals`, `taixiu-icon` and
  `idle-totals-poll` are green, the pair gets its PASS and reaches production, where the icon stays 0 / 0 against real
  totals. Only a production run with bets in the round goes red.
- **Why it matters here.** CLAUDE.md §4: a check that finds nothing must prove it saw data. The self-test proves that
  for the stub's stand-in page (`e2e/self-test.mjs:68-74`: 1,940,000 / 2,500,000), never for the real client; the
  summary does not even say that only zeros were compared.
- **Also untested anywhere.** "Logged in ⇒ nothing asked" and "logged out again ⇒ asking resumes" (VA-CLIENT rows 2-3):
  `login-flow.mjs` and `taixiu-flow.mjs` do not know the request (`git grep gw/lobby e2e` → `boot-to-login.mjs` and the
  stub only). I verified both by reading (see the claims table); no check would notice a regression, and the regression's
  cost is every logged-in page polling.
- **Fix direction.** Report "compared zeros only" in the check's facts and refuse it where a round with bets can be
  arranged (a `taixiu-flow` step that reads the icon of a logged-out page while its two players have bet); in
  `login-flow`, count totals requests while logged in (0) and after logout (> 0).
- **Confidence.** 0.9.

### L-4 [LOW] The "kill switch" is a code change and a release, and does not reach pages already open
- `docs/HOP-DONG-CLIENT-TONG-QUAN.md` §2.1 and `docs/VA-CLIENT.md` row 4: removing the key from get-bid turns the asking
  off without a client release. But `ClientConfigEndpoints.cs:139` hard-codes it (no configuration flag), so it takes an
  api build, CI, stage and deploy; and a logged-out page re-reads get-bid only on reload, so the pages producing the load
  keep polling. If the route goes with the key, they get 404 every 3 s and freeze (L-1).
- Fix: a configuration flag for the key, keep the route answering, and say in VAN-HANH what stops open pages (nothing
  short of a reload). Confidence 0.9.

### L-5 [LOW] "One rule for both" is two copies, and the reason for leaving it so is gone
- `ShownRound.cs:16-21` says one rule; `TaiXiuNarrator.cs:425-481` keeps its own. `TaiXiuShownRoundTests.cs:91-124` pins
  them equal over 180 cases, and it is a sound tripwire: any change to `Describe`'s phase or totals goes red at the merge.
  It cannot see a change in WHICH totals are fed: the same `live` goes into both.
- That gap is already open: since `1809d1c` the narrator's totals at the close come from the positions
  (`TaiXiuNarrator.cs:681, 715-726`), not from `game.round_side`, so `TaiXiuLiveRoundTests`' "what the narrator's two
  reads give" no longer describes the close. Equal today by the bet batch's invariant (`TaiXiuRoundStore.cs:740-744`).
- `74b0aa2` left the narrator alone because "it is being worked on elsewhere"; that work is merged (`56f543a`). Make
  `Describe` call `ShownRound.Of` now. Confidence 0.9.

### L-6 [LOW] Every change to `Platform.Protocol` now retags and restarts the api
- `Platform.Api.csproj:5-6` references `Platform.Protocol` for one three-value enum. `tools/service_tags.py:80-95`
  follows project references, so the tooling is correct without edits — and any wire-frame change (each new game) now
  rebuilds the api image and recreates the single api container: seconds of 502 on `/id`, get-bid and this endpoint, on
  deploys that used to leave the api alone. Neither the commit nor a test states this as intended
  (`tools/test_service_tags.py` still models the api without the reference).
- Fix: accept it in writing (THIET-KE-P4 §4.7.3), or spell the three codes in the api and pin them to `TaiXiuPhase` in
  a test. Confidence 0.9.

### L-7 [LOW] The answer carries four fields no client reads, and the harness pins them
- The client reads `data.B.tB` and `data.S.tB` only (`TaiXiuGameItemView.ts:173-174`). `sid`, `gS`, `rmT` and both `tU`
  (`LobbyTotalsEndpoint.cs:123-133`) are for nobody; `tU` gives anyone without an account the exact number of bettors per
  side per round, second by second. Nothing a logged-in player lacks — but beyond the request (CLAUDE.md §2), and the
  harness's "exactly five keys" now makes removing them a contract change. Owner's call. Confidence 0.9.

### L-8 [LOW] Freshness and staleness are measured on the wall clock
- `TaiXiuLiveTotals.cs:60-61, 72`. A step back of the host clock by N seconds makes the last read "fresh" and "not
  stale" for N seconds: no read, old totals served with status 0. Use `time.GetTimestamp()` / `GetElapsedTime` for the
  two ages and keep `GetUtcNow()` for the phase. Confidence 0.8; a clock step on the VPS is rare.

### L-9 [LOW] Fixed window: one device behind a shared address can take the address's minute in its first second
- `LobbyTotalsEndpoint.cs:43, 57-59`: 10,000 permits a minute, all available at once, and 20,000 across a window flip.
  One phone behind a carrier NAT sends 10,000 GETs at the start of each minute; every other logged-out lobby behind that
  address is refused for the other 59 s, every minute, and freezes (L-1). Scope: that address only; sign-ins are in
  another bucket. By the brief's wording this is "one address makes the icon fail for others"; I rate it LOW because the
  others are only that address's co-tenants and any per-address budget can be drained by a neighbour.
- The code's own comment says an answer costs no read; the limit buys little. A token bucket with a small burst removes
  the 59-second starve for the price of one burst; L-1's fix makes a refusal honest. Confidence 0.85.

### L-10 [LOW] `1e999` in the answer freezes the page
- `TaiXiuGameItemView.ts:175` accepts any number `>= 0`; `JSON.parse` turns `1e999` into `Infinity`;
  `StringUtils.formatNumber` (`StringUtils.ts:92-101`) loops while `r >= 1e3` and never ends. The server emits a `long`,
  so this needs a wrong or hostile same-origin answer. `Number.isFinite` in the same condition closes it. Confidence 0.9.

### L-11 [LOW] Documentation and process
- `docs/NHAT-KY.md` is untouched by the branch (CLAUDE.md §6.3); the mutations are in the commit messages, which §4
  allows.
- "A logged-in page never sends this command" (VA-CLIENT): true except during a re-login. `GamePlayManager.ts:666` sets
  `UNLOGGED_IN` on every LogOut answer, including the one a tab-return re-login sends first (`:288-298`); a tick in the
  gap before the LogIn answer sends one request. Harmless, but not "never".
- `saw-data` counts the ~24 idle polls toward its floor of 51 (`boot-to-login.mjs:983-984`): the real floor on boot
  requests is now about 27.

## Suspicions (unproven)
- **The 2 s patience is longer in practice.** When `patience` fires, Npgsql sends a cancel request on a new connection,
  synchronously inside the token's callback on a pool timer thread, then waits up to its Cancellation Timeout (default
  2 s). Against a frozen PostgreSQL the read may hold the semaphore 4 s or more and every request of those seconds waits
  with it. The scripted store in `TaiXiuLiveTotalsTests` honours the token at once. Needs a `docker pause postgres` drill.
- **Console-log back-pressure.** The console logger queues 2,500 lines and by default blocks the writer when full. With
  two lines per request (L-2), a stalled stdout would block request threads, `/id` included.
- **B6-3 is inherited.** `/gw/sa/` has no address limit and each call takes a pool connection
  (`docs/THIET-KE-P4.md:1244-1250`, owner to decide at P7). One address exhausting the api's 40 connections now also takes the totals to 503 for everybody
  after 5 s. Not introduced here; a new victim of it.
- **Hung requests on a dead connection.** `sendRequest` sets no timeout; after 10 s the icon sends another. On a
  black-holed HTTP/2 connection a page queues one request per 12 s until the browser gives up. Bounded, not measured.

## Claims of the branch I verified

| Claim | Evidence | Verdict |
|---|---|---|
| One read a second per api process, one in flight | `TaiXiuLiveTotals.cs:39-58, 72`; one api container, `deploy/compose.yml:120-141` | holds |
| A failed read is the read of its second | `TaiXiuLiveTotals.cs:92-118` (`TriedAt = now`) | holds |
| No request's cancellation ends the shared read | `:44, 50, 75-82` | holds |
| Deadline cancellation obeys THIET-KE-P4 §4.5.4 | no callback of ours on the timed token; Npgsql's own, as `MiniGameRanking.cs:127` and `DatabaseWork.cs:31` | holds |
| Stale ≤ 5 s, then HTTP 503 with status 1 | `:61-64`; `LobbyTotalsEndpoint.cs:91-93` | holds |
| Never a result | DTO `LobbyTotalsEndpoint.cs:123-133`; exact golden text, `LobbyTotalsEndpointTests.cs:36-43, 103-108` | holds |
| Nothing earlier than a logged-in player has it | `matched = Math.Min(tai, xiu)` (`RoundRules.cs:116`); phase and time from status and timestamps; Closed and Settled indistinguishable (`ShownRound.cs:39-48`); the api reads ≤ 1 s behind, the narrator 250 ms | holds |
| Same rule as 1005 in every phase | code compared line by line at `56f543a`; 180-case test | holds today (L-5) |
| The address limited is the client's | `PlatformHostingExtensions.cs:41-54` (last X-Forwarded-For entry); Caddy has no `trusted_proxies`, so a client's header is replaced; IPv4 only, as THIET-KE-P4:1233-1238 already records | holds |
| Its own bucket, apart from `/id` | policy name is part of the partition key; `LobbyTotalsEndpointTests.cs:221-246` | holds |
| Refusal is HTTP 200, status 1, no-store | `IdentityEndpoints.cs:40-41, 234-240` | holds |
| Read cost | `(game_id, sid)` unique index backwards, LIMIT 1, join on `round_side`'s key (`TaiXiuRoundStore.cs:1024-1052`); at most one pool connection; the api has no database gate to bypass (the gate is the game host's) | holds (plan read, not EXPLAINed) |
| Nothing in the client's HTTP layer loops on this command | `GameHTTPNetwork.ts:32-42`: no refresh path, no overlay, no notice; 503 / 400 / network failure → `null`; limiter → status 1 → ignored | holds |
| Asks only a server that names the base; an old client ignores the key | `TaiXiuGameItemView.ts:133-135`; `BEConfigLoaderView.ts:394-403` | holds |
| A wrong base cannot send pages off-origin | only get-bid (same origin) sets it; CSP `connect-src 'self'` (`Caddyfile:43`) blocks the rest | holds |
| Stops when logged in, resumes on logout without reload | `socketState` set only at `GamePlayManager.ts:533, 666` (and through `:429`); a socket drop does not change it, so a blue/green switch starts no poll storm | holds (one exception, L-11) |
| One request at a time; a late answer is dropped; the guard cannot stick | `:137-142, 162-165, 148-150` | holds |
| One icon, one schedule | `GameListView.instanceIcons` once per lobby; the harness demands exactly one (`boot-to-login.mjs:923`) | holds |
| No immutable name changed | 3 `.ts` files in the commit; `ico_taixiu.prefab` binds `button`, `text_node`, `tai_bet_amount`, `xiu_bet_amount`, all untouched; no `.meta` | holds |
| `randomFakeMoney` has no caller left | grep: its definition and one comment | holds |
| New client + old server passes the OLD harness | no key → no request; main's `idle-rest` exempts only `bundle_config` | holds (by reading) |
| Old client + new server fails the NEW harness | `taixiu-icon` (invented numbers) and `idle-totals-poll` (0 < 11) | holds |
| Rollback is server first; no unstaged pair is reachable | `stage-gate` records per (commit, client); (old commit, new client) is staged by the client-first step | holds |
| The exemption is exactly this request | `boot-to-login.mjs:69-70, 345, 961-975`: GET, command, one key, and at most 25 | holds (path suffix is not origin-anchored; other checks cover it) |
| Kill switch | L-4 | partly |
| Architecture rule and image tooling | `DependencyRulesTests.cs:16`; `service_tags.py` follows the reference | holds (consequence: L-6) |
| 38 new tests | 19 + 8 + 8 + 1 + 2 counted | holds |

## Checked and found sound
- **Other shapes of the request.** Another command, a repeated `command`, no command: the pre-built 400, no read
  (`LobbyTotalsEndpoint.cs:80-87`). HEAD and POST match no endpoint: 405 with no limiter and no work, by ASP.NET
  Core's routing (not run).
- **No round, void, host down.** Session 0 waiting; zeros for voiding and voided; a round left open past its close time
  shows its real escrowed totals with `gS` 1 until the host comes back. All equal to the narrator's snapshot.
- **After the close a logged-in icon shows the same.** `TaiXiuGameView.ts:667-683` re-emits the matched total to the
  icon, so anonymous and logged-in icons agree.
- **Client lifecycle.** The schedule dies with the component and pauses with the node or the engine; `isValid` is
  checked before any node is touched; negative, non-numeric and non-JSON answers are dropped; amounts use the socket
  path's own methods with duration 0, so `forceUpdateAmount`'s tween branch is never entered.
- **Limiter memory.** The framework evicts an idle partition about 70 s after an address's last request (its
  behaviour as I know it, not run); the exposure under an address flood is the one `/id`'s policy already has.
- **Tests sampled.** The limit is pinned on both sides (10,000 pass, the next is refused, another address and `/id`
  pass); it runs on the limiter's real 60 s window with a wide margin. "Ten thousand lobbies … within the second" runs
  under a frozen clock, so it pins single-read-while-time-stands-still, which with the cache's own tests is enough.

## Verdict per commit
- **`74b0aa2` (server).** Sound and carefully bounded. Check L-2 on staging before production; L-5 to L-9 are
  follow-ups.
- **`d150a72`, `381d84c` (harness).** Does what it says, self-tested; the gap is L-3.
- **`450369f` (test over a database).** Sound.
- **`0a702ec` (docs).** Accurate except the kill-switch wording (L-4), the "never" in L-11, and the missing NHAT-KY entry.
- **Merges `ee87fca`, `56f543a`.** The branch's own files are untouched; the second removes the reason behind L-5.
- **Client `c9ea9800`.** Sound on names, lifecycle, guard and error paths. Open: the staleness bound (L-1, owner's
  decision) and `isFinite` (L-10).
