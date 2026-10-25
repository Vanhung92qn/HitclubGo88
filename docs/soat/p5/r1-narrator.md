# R1 — Tài Xỉu narration and protocol review (P5.6)

Read-only review. Nothing was built, run, edited or connected to. Every server file in the scope was read whole; the
client handlers were read whole (`TaiXiuMessageHandler.ts`, `TaiXiuGameView.ts`, chat / history / analytics / rank views,
`MiniGameNodeController.ts:829-921`, `MiniGameNetworkHandler.ts`, `GameHTTPNetwork.ts:159-207`, `CCMiniGameRoot.ts:51-66`)
and four prefabs were parsed to settle what the scripts leave open (`mini_game_node.prefab`, `taixiu/*/bet_history_node`,
`session_analytics`, `rank_node`).

Abbreviations: TXMH = `Client/assets/minigame/_restored_scripts/r002/TaiXiuMessageHandler.ts`, TXGV = `r001/TaiXiuGameView.ts`,
TXCV = `r001/TaiXiuChatView.ts`, TXSAV = `r001/TaiXiuSessionAnalyticsView.ts`, TXBHV = `r001/TaiXiuBetHistoryView.ts`,
TXRV = `r001/TaiXiuBetRankView.ts`, MGNC = `r002/MiniGameNodeController.ts`, MGR = `r000/CCMiniGameRoot.ts`,
GHN = `Client/assets/base/_restored_scripts/r001/GameHTTPNetwork.ts`. Server paths are under `backend/src/`.

Result in one paragraph: no frame was found that the client mishandles, no result or win reaches a client before the bets
close, and the snapshot/frames ordering holds in every path but one narrow race (N-9). The defects are at the edges: chat
is fanned out with no cap that matters (N-1), the dice of a closed round are readable before the client's own reveal by
two stock-client actions (N-2), a transition seen late is told as if it were on time (N-3), and several costs are
bounded per socket where they need a bound per player or per game (N-4 to N-7).

## Findings

### N-1 [HIGH] Chat: one inbound line becomes one frame for every watching zone; the only cap is 60 lines/s per zone, and the budget is per socket

**Where**
- Server: `Platform.GameHost/Games/TaiXiu/TaiXiuNarrator.cs:37` (`ChatLength = 15`, "the most told from one read"),
  `:520-539` (`ChatAsync`: every unseen line of the newest 15 is told to every watcher, at every read),
  `TaiXiuRoundView.cs:23` (a read every 250 ms), `TaiXiuNarrator.cs:545-563` (one `Offer` and one work item per zone per
  narration), `TaiXiuCommands.cs:33,41` (chat budget "2 at once, then one every 3 s"),
  `Realtime/SocketSession.cs:128,654-662` (budgets live in the socket), `Realtime/SocketRegistry.cs:34` (16 sockets per login).
- Client: MGNC:839 (every logged-in client sends 1005 after its minigame LogIn, window open or not — so every online
  player is a chat recipient), TXMH:142-145 (one line per frame: lines cannot be batched into a frame),
  `mini_game_node.prefab` (TaiXiuChatView has 15 line items).
- `docs/NHAT-KY.md:281-282` names the amplification and stops at "15 per read".

**Scenario** One player logs in and opens 16 minigame sockets (allowed), logs each into zone MiniGame and sends
`[6,"MiniGame","taixiuPlugin",{"cmd":1011,"mgs":"x"}]` on each every 3 s: 5.3 lines/s, inside every budget. Every line is
one frame for each zone that sent 1005: frames out = lines/s × zones = 53,000/s at 10,000 zones, 107,000/s at 20,000 —
from one account. Twelve accounts (30 sign-ups an hour per address) reach the cap: 15 lines per read = 60 lines/s =
600,000 to 1,200,000 frames a second, plus one work-loop turn per zone per read. An honest busy room is already large:
1 % of 10,000 players writing once every 10 s is 10 lines/s = 100,000 frames/s. For scale, the P4.5 hold at 20,000
sockets was about 4,000 pongs a second out, at about one core across gamehost and Caddy (`docs/THIET-KE-P4.md:1180-1184`).
1002/1004/1003 travel on the same per-socket work loop and send queue as these frames, so their lateness (N-3) and the
"too slow" closes (N-5) are what saturation produces. The player sees a chat nobody can read (15 lines visible) at any
rate above a few lines a second.

**Why the tests miss it** Chat tests are functional (`TaiXiuNarratorTests.cs:238-304`,
`SocketGatewayTests.TaiXiu.cs:225-249`). The load generator subscribes and bets, it never chats
(`Platform.LoadGen/LoadRun.cs:363`, `TaiXiuLoad.cs`; no 1011 anywhere in it), and V16 (`THIET-KE-P5.md:664`) has no chat.

**What I checked to refute it** No other cap in `ChatAsync`; no per-player or per-game budget anywhere (`_budgets` is a
field of `SocketSession`); no trigger or constraint in `V007_taixiu_chat.sql`; frames are encoded once per codec
(`TaiXiuNarrator.cs:613-623`), so the cost is dispatch and socket writes, not encoding.

**Proof sketch** Staging load run: 20,000 watching sockets plus K sockets chatting at their budget (K = 16, 48, 180);
record frames sent per second, `taixiu.narrator.lag{close}`, pong p99, closes by reason. Unit level: harness with a
`ScriptedChat` that writes 15 lines before each read for 2 s; a zone receives about 120 frames; assert a ceiling per
second (red today).

**Suggested fix direction** Cap what the narrator tells per second for the whole game (the newest 3–5 lines a second;
more cannot be read in a 15-line box) and budget chat per player, not per socket.

**Confidence** High on the arithmetic and on the absence of any other cap. The breaking point of the host is not measured.

---

### N-2 [HIGH by the brief's rubric; no money or betting consequence] The dice of a closed round can be read before the client's reveal, with the stock client

**Where**
- Server: `Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs:790` (`ReadSessionDetailAsync`: `status IN (2, 3)` — a
  closed, not settled round is answered), `Platform.GameHost/Games/TaiXiu/TaiXiuQueries.cs:38-49` (dice, and every bet's
  refund); `TaiXiuNarrator.cs:196-197, 216-226` (`Describe`: closed ⇒ `gS` 3 from the instant the close is told),
  `TaiXiuRoundStore.cs:772` and `TaiXiuNarrator.cs:589-598` (the round is the last of `htr`).
- Client: TXSAV:149-160 (the ">" arrow asks `sid + 1` of the session shown; the "Thống kê" button opens `sid − 1`,
  TXGV:317-326, so ">" asks the round in progress); TXGV:408-419 with TXGV:609-623 (`gS` 3 calls
  `showResult(d1,d2,d3,false,false)`: the dice are shown at once, no 6 s shake); MGR:60-63 and MGNC:839 (every return to
  the tab sends LogIn, and every `[1,true]` sends 1005).

**Scenario** t = 0 close; t = 0.2 s the client gets 1004 + 1003 and starts its 6 s shake.
(a) t = 1 s: the player presses "Thống kê", then ">" : `1007 {sid: current}` is answered `ended:true` with `d1,d2,d3`
and each bet's `rf`; the popup shows the result about 5 s before the bowl opens.
(b) t = 1 s: the player switches tab and comes back: LogIn (answered from memory) → 1005 → snapshot `gS:3` with the
dice last in `htr`; the client stops the shake and shows the result at once. The same snapshot goes to any zone
resynchronised in those 6 s (N-6, N-9).
No bet can follow (the round is closed), and the balance does not move before settlement; 1009 (`:842`, settled only)
and the ranking (`TaiXiuRankingStore.cs:20`, settled only) do not show the round until closed_at + 6.5 s.

**Why the tests miss it** V12 as written (`THIET-KE-P5.md:660`) checks only the settlement time and the lobby balance.
`TaiXiuNarratorTests.cs:68-75` and `TaiXiuNarrationTests.cs:49-52` pin the `gS:3` snapshot right after a close as correct;
`SocketGatewayTests.TaiXiu.cs:176` asks 1007 only while the round is open and after it is settled.

**What I checked to refute it** Both are what the design says (§4.9 table; contract §3.5). I report it because the brief
names exactly these two answers; whether a self-inflicted spoiler matters is the owner's call.

**Proof sketch** Socket test: close a round without settling it; `1007 {sid}` must answer `ended:false` and a new 1005
must not carry the round's dice until closed_at + 6 s (both red today).

**Suggested fix direction** 1007: answer `ended:false` until `closed_at + ClientRevealDelay` (or until settled). 1005 in
those 6 s: owner decision — either accept, or send the pre-result picture (`gS` 1, round not in `htr`) followed by
1004/1003 so that the client shakes like everyone else.

**Confidence** High that both paths exist. Severity is the rubric's wording, not the damage.

---

### N-3 [MEDIUM] A transition seen late is told as if it were on time: "late" is judged by round identity, never by the clock, and nothing bounds the lag

**Where**
- Server: `TaiXiuNarrator.cs:331-337` (`(Open → Closed or Settled)` is always told as 1004 + 1003), `:392-422`
  (`CloseAsync`: two more reads on the background lane, `:396-397`, before anything is told; the lag is only measured,
  `:418-421`), `:372-385` (1002 for any open round whose sid follows, however long ago it opened; lag only measured, `:384`),
  `:251-266` with `TaiXiuRoundView.cs:38,105` (the narrator awaits the *next* read's signal: a read that completed while
  a step ran is not stepped on until the read after it), `Realtime/DatabaseGate.cs:16,42-55` and
  `DatabaseWork.cs:16,40-45` (2 permits shared with `LoginSweep.cs:167-169,217-219` and `LobbyPush.cs:107-109`; each read
  may take 5 s, the wait for a permit included), `TaiXiuWatcher.cs:22,182-193` (a zone's waiting 1004/1003 or 1002 is
  sent whatever its age; only the count, 32, makes a zone stale), `RoundDriver.cs:40,359-366` (settlement at
  closed_at + 6.5 s), `Realtime/LobbyPush.cs:53-56` (the balance push follows the settlement).
- Client: TXGV:572-623 (reveal 6 s after the 1003 arrives, then a countdown of `tFP/1000 − 6`), TXGV:438-480 (a 1002
  always counts the full `tFB` and stops every running action, `:443`), TXGV:585-594 (the round enters the client's
  history only at the reveal).
- Design sentence that is not what the code does: `THIET-KE-P5.md:473` "≤ 250 ms cộng một lần đọc" — the close needs the
  view's read, then the positions, then the totals, then the fan-out and each socket's turn.

**Scenario** (each with one stall of the host's view/narrator; the driver keeps its schedule)
- A, 1 s (a pause of 1,071 ms was measured on this host shape, `THIET-KE-P4.md:1205-1206`): 1003 is told at
  closed_at + ~1.3 s; the reveal is at +7.3 s; the settlement commits at +6.5 s and its push changes the lobby balance
  about half a second before the bowl opens.
- B, 5 s (one background read that runs into its budget across the close): 1004 + 1003 at +5.25 s, balance at +6.5 s,
  dice at +11.25 s — the balance tells the result 4.7 s early; the 9 s countdown is cut by the 1002 at +15 s.
- C, 9 s or more: the 1002 at +15 s arrives inside the shake and cuts it (TXGV:443): the dice of that round are never
  shown, "+N" never appears, and the client's trend strip lacks the round until its next 1005.
- D, 5 s across the opening: 1002 at opens_at + 5.25 s; the client counts 50 s from there and shows "05" when betting
  closes; the bets of those 5 s are refused with E8-a while the clock still runs.
With slow reads the lag also doubles by construction: once a step (totals + chat reads) outlasts a poll cycle, the read
that saw the close has already signalled, and the narrator waits one more cycle before stepping on it.

**Why the tests miss it** The only "never told late" test is the one where the next round is already open
(`TaiXiuNarratorTests.cs:128-145`). `TaiXiuNarratorTests.cs:321-345` tells a close 2 s late and a 1002 52 s after
`opens_at` — 2 s after that round's own close time — and asserts only the two lag values.

**What I checked to refute it** No time check in `AdvanceAsync`, `NextRoundAsync`, `CloseAsync` or `TakeWaiting`; the
lane is FIFO, so a healthy database keeps the lag near 250 ms + three short reads; nothing acts on `taixiu.narrator.lag`.

**Proof sketch** Harness with `ManualClock`: show a round `Settled` 10 s after its `ClosedAt` while the narrator still
shows it open; today the zone's turn is `[1004, 1003]`; it should be a 1005 with `gS:3` and `rmT:5000`. Same for an open
round shown 10 s after `OpensAt`: today `[1002, 1008]`; it should be a 1005 with `gS:2`, `rmT:40000`.

**Suggested fix direction** Decide lateness by the clock: past about 1 s after `closed_at` (or once the round is settled),
and past about 1 s after `opens_at`, retell (the snapshot carries the right `rmT`) instead of frames; apply the same age
test to a zone's waiting close or new round when its turn comes. Step again without waiting when `view.Current` moved
during a step, and derive the two totals from the positions already read to drop one read at the close.

**Confidence** High on the behaviour. How often a stall of this size happens in production is unmeasured.

---

### N-4 [MEDIUM] Ranking: a read that fails is repeated by every waiting request, one after the other, while each client sits under an overlay with no deadline

**Where**
- Server: `Platform.Api/Lobby/MiniGameRanking.cs:40-66` (the failure path returns the stale board, or throws, and leaves
  `_last` as it was, so the next request in the semaphore finds nothing fresh and reads again; the read is bounded only by
  the caller's own request token, `:53`), `Platform.Infrastructure/Games/TaiXiu/TaiXiuRankingStore.cs:16-27` (the whole
  business day's positions aggregated at every read), `Persistence/Sql/V002_ledger_foundation.sql:75` (statement
  timeout 30 s), `deploy/caddy/Caddyfile:61-63` (no timeout in front of `/gw/*`).
- Client: GHN:159-207 (`sendGETWithLoadingOnTop`: overlay `show("", 7)` at `:163`, no `timeout` set on the request; it is
  hidden only by an answer or an error), TXRV:36-52.
- Design sentence: `THIET-KE-P5.md:572-573` "các yêu cầu khác chờ đúng lần đọc đó" — true only when the read succeeds.

**Scenario** The ranking read starts failing slowly (a wait for a pooled connection, or the 30 s statement timeout on
a loaded database). Ten players open "Xếp hạng" within a minute. Request 1 waits 30 s and is served the stale board; request 2
then starts its own read and waits 30 s more; the tenth player has a black, touch-blocking overlay for 5 minutes. The
database meanwhile runs the heavy query back to back, and one Warning with a stack trace is written per request
(`:59`). On a new business day there is no stale board: the same queue, each ending in HTTP 503.
The read itself grows through the day: at the D2 estimate (about 3,000 positions a round, 1,329 rounds a day) it
aggregates up to about 4 million rows each minute per api process by the evening [estimate].

**Why the tests miss it** `MiniGameRankingTests.cs:59-74` fails one request at a time; `:76-89` proves the single
read only when it succeeds.

**Proof sketch** `Ranked` store with `Failing = true` behind its `Gate`, a board already read and older than 60 s; three
concurrent `TopAsync`; release the gate: assert `Reads.Count == 2` (today 4).

**Suggested fix direction** Remember a failed attempt for a few seconds (serve the stale board, or fail at once, without
reading), give the shared read its own deadline instead of the first caller's token, and keep a per-day aggregate (or a
longer freshness) so that the read does not grow with the day.

**Confidence** High on the control flow; the row count is an estimate.

---

### N-5 [MEDIUM] A zone's turn is bounded in narrations, not frames, and is queued all-or-nothing against a 256-frame send queue: a zone that only waited is closed "too slow"

**Where** `TaiXiuWatcher.cs:21-22` (`MaxWaiting = 32` narrations, "half a minute of 1008s" — written before chat),
`:150-154,182-193` (a turn returns the snapshot plus everything that waits), `TaiXiuNarrator.cs:534-537` (a chat
narration holds up to 15 frames), `Realtime/SocketSession.cs:808-812` (the turn is one `Enqueue`),
`Realtime/SocketConnection.cs:63,156-166` (more than 256 with what is queued ⇒ `Closing.TooSlow`). Design:
`THIET-KE-P5.md:513` "Không bao giờ vì vậy mà đóng socket."

**Scenario** Chat runs at 60 lines/s (N-1, or a lively room after an incident). A player's "Lịch sử" (1009) takes 4.5 s
on a slow database, or the zone's snapshot waits 4.5 s for a permit (N-6). Its work loop is busy that long: 18 chat
narrations × 15 frames = 270 frames wait, under the limit of 32 narrations. Its next turn enqueues 270 frames at once:
270 > 256 ⇒ the socket is closed "too slow" although the client read everything it was sent. It reconnects, logs in,
sends 1005: one more LogIn and one more snapshot read for the gate, at the moment the gate is the bottleneck.
The threshold is 8 or more lines per narration on average (about 32 lines/s) for the length of the wait.

**Why the tests miss it** Overflow is tested with single-frame narrations
(`TaiXiuNarratorTests.cs:386-410`); no test takes a turn larger than the send queue.

**Proof sketch** Socket test: a store whose bet-history read takes 4 s, a chat that writes 15 lines before each read;
send 1009; assert the socket is still open after its answer and that the next frame is a 1005.

**Suggested fix direction** Count frames, not narrations (fall behind well under the send queue's size), and when a turn
would not fit, send a snapshot instead of closing.

**Confidence** High on the mechanism; it needs chat volume, so it is rare without N-1.

---

### N-6 [MEDIUM] Snapshot storms: one request-lane read and one 5 KB tree per zone, an extra balance read each, no spreading — and a zone whose read fails stays dark until the next narration

**Where**
- Server: `TaiXiuNarrator.cs:156-160` (each snapshot reads the player's position through `BoundedAsync`, then builds its
  own frame: about 100 results and 15 lines, some 600 JSON nodes), `:568-583` (`Retell`: every zone at once),
  `Realtime/DatabaseWork.cs:29-34` and `DatabaseGate.cs:13,24-39` (24 permits; the 5 s budget includes the wait),
  `TaiXiuWatcher.cs:138-143` and `TaiXiuCommands.cs:118-123` (a failed read sends nothing; "the next narration tries again").
- Client: TXGV:409 → TXGV:446 and TXGV:414 → TXGV:605 → TXGV:561 (every 1005 with `gS` 2 or 3 makes the client send
  cmd 310 on the lobby socket: one more balance read through the same gate).

**Scenario** Every zone is stale at once — after `CatchUpAsync` (a host that missed a transition), or 20,000 reconnects
after a deploy (the design lists this one, `THIET-KE-P5.md:585`). 20,000 position reads queue on 24 permits with no
jitter, 20,000 snapshots are built one by one (about 100 MB of frames), and each delivered snapshot triggers a cmd 310:
another 10,000–20,000 reads. Reads still waiting after 5 s fail; those zones get nothing — an empty Tài Xỉu window —
until something is narrated: about a second while bets or chat flow, up to 15 s in the paying phase, up to 50 s in a
quiet betting phase. LogIn and 310 of other players queue behind the same permits meanwhile.

**Why the tests miss it** V16 measures the steady state; the 1005 storm is "đo ở P5.5"; the induced 310 is not in the
design (the contract's list of when the client sends 310 omits 1005, see Contract errors).

**Proof sketch** Harness with 2,000 zones and a store that counts and delays `ReadPositionAsync` by 2 ms behind a
24-permit gate: script a missed round; count reads (2,000), failures after 5 s, and the time until the last zone has
its snapshot; with a real client, count the cmd 310 that follow.

**Suggested fix direction** Read the round's positions once per retell and serve the zones from it (most zones have no
bet), encode the shared part of the snapshot once per version, retry a failed snapshot on a timer with jitter instead
of waiting for a narration.

**Confidence** Medium: counts are certain, durations depend on the database.

---

### N-7 [MEDIUM] Budgets are per socket and sized for one tab; a login holds 16 sockets; 1005 has no budget at all

**Where** `TaiXiuCommands.cs:24,30,33` (budgets), `:38` (1005: `Foldable`, budget `null`),
`Realtime/SocketSession.cs:128,636-642,654-662` (a bucket per socket), `Realtime/SocketRegistry.cs:34` (16 per login),
`Realtime/SocketConnection.cs:58-60` (40 frames at once, then 10 a second), `TaiXiuQueries.cs:17` (2,000 bets, about
120 KB an answer), `TaiXiuNarrator.cs:156-160` (a 1005 costs a database read and a ~5 KB frame).

**Scenario** One account, 16 sockets: (a) 1005 at the frame budget = 160 snapshots a second = 160 reads on the request
lane and about 800 KB/s out for a 30-byte request; (b) 1007 for a busy round at 1 a second per socket = 16 answers of
120 KB = 1.9 MB/s out and 16 reads of 2,000 rows a second; seven accounts are about 100 Mbit/s; (c) chat: N-1.

**Why the tests miss it** Budget tests use one socket (`SocketGatewayTests.TaiXiu.cs:204-216`).

**Proof sketch** Socket test: 40 × 1005 in one burst on one socket ⇒ 40 snapshots (no refusal); 16 sockets of one login
each at the 1007 budget ⇒ 16 answers a second.

**Suggested fix direction** Give 1005 a budget (a few at once, then one every few seconds; over it, dropped — the zone
already watches), and keep the heavy budgets per player.

**Confidence** High.

---

### N-8 [LOW] A chat line keeps line breaks and control characters: one line can blank the chat box of every player

**Where** `TaiXiuChatCommand.cs:20-28` (only blank and longer than 50 are refused), `TaiXiuChatStore.cs:9-17`,
`V007_taixiu_chat.sql:23` (length only). Client: `ChatItemView.ts:53-65` (trims the ends only), prefab
`mini_game_node.prefab` (`txt_message` is a `cc.Label` with overflow 3, resize height: it wraps and grows; the input box
is single line with max length 50, so the stock client cannot send it).

**Scenario** A raw client sends `mgs = "a" + 48 × "\n" + "b"`. It is stored, told to everyone and kept in `cH`: each
chat box shows one item 49 lines tall and nothing else; one such line every 3 s keeps it so. A line that is only U+FEFF (a lone byte-order mark) passes
`IsNullOrWhiteSpace` and shows as an empty line (JavaScript trims it). `"a\u0000b"` is refused by PostgreSQL: the player
is answered "busy" and an Error with a stack trace is written per attempt (`TaiXiuLog.cs:9-19`).

**Why the tests miss it** `SocketGatewayTests.TaiXiu.cs:242-248` covers too long, too fast and blank.

**Proof sketch** Socket test: `Chat("a\n\n\nb")` and `Chat("a\u0000b")`: assert neither is told nor logged as an error.

**Suggested fix direction** Refuse or replace control characters and line separators before the length check; treat as
blank what the client's `trim()` would empty.

**Confidence** High on the server; the rendering is read from the prefab, not run.

---

### N-9 [LOW] A snapshot read before the zone fell behind is still followed by whatever waits: frames after a gap (V13), healed one turn later

**Where** `TaiXiuWatcher.cs:150-154` (`[.. encoded, .. TakeWaiting()]` whatever `_stale` says after the read),
`:67-75` (an overflow during the read drops what waited and keeps the newest), `:102-113` (`Shown` leaves the zone stale
when the snapshot is older than `_staleAt`).

**Scenario** A stale zone holds 20 narrations (versions 21–40) kept from a failed snapshot. Its turn reads a snapshot at
version 40 and waits 3 s for a permit. Versions 41–52 arrive (32 waiting); version 53 overflows: 21–52 are dropped, 53 is
kept, `_staleAt = 53`. The read returns: the turn sends `1005@40` then the frames of 53 — 41 to 52 are neither in the
snapshot nor sent. The turn queued by version 41 then sends a fresh snapshot, so the wrong picture lasts one snapshot
read (longer when that read fails too). Without the overflow the same branch only costs a redundant snapshot.

**Why the tests miss it** `TaiXiuNarratorTests.cs:386-410,412-427` drive `Shown` by hand on a narrator with no round,
where `TakeAsync` returns before `TakeWaiting`; a snapshot in flight inside `TakeAsync` is never exercised.

**Proof sketch** Scripted store whose `ReadPositionAsync` can fail and then block: fail one snapshot, tell 31 chat lines
(one per read), block the next snapshot, tell 2 more, release: assert the turn is the snapshot alone (today: snapshot
plus line 33, line 32 missing from both).

**Suggested fix direction** After the snapshot, if the zone is still stale, send the snapshot alone and keep waiting for
a newer one.

**Confidence** Medium-high by reading; needs a failed snapshot and 32 narrations.

---

### N-10 [LOW] `Tell` makes the change "shown" before each zone's frames exist; a fault in the fan-out is never retried, and the two loops are not supervised

**Where** `TaiXiuNarrator.cs:545-563` (`_told` and the version are set, then `frames(watcher)` runs per zone),
`:404-416` (the close builds and encodes each bettor's 1004 inside that loop; `Shared.In` encodes lazily there too),
`:272-274` ("Nothing told: every read comes before what it changes" — not true of a throw inside `Tell`),
`:61-65` and `TaiXiuRoundView.cs:47-51` (the loops are started and never observed until disposal; the sweep and the bus
use `BackgroundLoops.SuperviseAsync` for this reason, `LoginSweep.cs:95-98`).

**Scenario** Anything thrown for zone k of the close (a value the codec refuses, a future per-zone bug): zones before k
have 1004 + 1003, zones from k on have nothing, and the next step sees `Closed == Closed` and tells nothing more: those
players sit at "00" until the next 1002. A loop that ends on an unexpected fault (a log line that throws in the catch)
leaves the host serving sockets with no narration and no signal.

**Why the tests miss it** No test throws inside the fan-out; nothing checks that the loops are alive.

**Proof sketch** Harness: a second zone whose position has no refund (the frame lambda throws): assert that every zone is
told on a later read, or that none was.

**Suggested fix direction** Build and encode every zone's frames before the lock that commits `_told`; run both loops
under the supervision the other background services use.

**Confidence** High on the structure; no reachable trigger found today.

---

### N-11 [LOW] Smaller things

- **A side total can step back for up to a second after a bet.** The narrator reads the totals, a bet of this socket
  commits, its 1000 is queued first (the work loop is still in the bet), then the 1008 read before it follows
  (`TaiXiuNarrator.cs:501-511`, `TaiXiuCommands.cs:66-73`; client TXGV:507-525 replaces its totals). The next 1008 corrects it.
- **1007 over the budget or for a voided round says "Phiên chưa kết thúc".** Browsing sessions faster than one a second
  hits it for finished sessions (`TaiXiuQueries.cs:53`; TXMH:130), and a voided session cannot be passed with the arrows:
  `_sessionID` moves only on success (TXSAV:136-161, 270).
- **Each `Tell` copies the watcher set**: 160 KB at 20,000 zones, a large-object allocation one to five times a second
  (`TaiXiuNarrator.cs:553,576,453`); each work item carries a new empty `JsonArray` (`SocketSession.cs:1016`). P4.5 tuned
  this host to no collection in the hold phase; worth a look in the P5.5 run.
- **Not every 1005 is answered** although the contract says so (`HOP-DONG-TAI-XIU.md:55`): no answer when the snapshot's
  read fails or before the first round (`TaiXiuCommands.cs:118-126`), nor when the request is folded or dropped
  (`SocketSession.cs:282-298`).
- **The first step needs the chat read** (`TaiXiuNarrator.cs:323-326`): while it fails, no zone gets any snapshot.

## Suspicions (unproven)

- A 1005 that replaces a watcher still holding an undelivered void notice loses the notice (`SocketSession.cs:1004-1013`,
  `TaiXiuWatcher.cs:157-171`); the window is the time the 1005 waits in the work queue.
- A host clock ahead of the database's moves the settlement earlier in database time (`RoundDriver.cs:333,360-361` compare
  the host's `now` with `closed_at`), eating the 0.5 s of N-3. Driver's side; noted for whoever reviews it.
- `Told.Chat` keeps a line that moderation later deletes (P8): it stays in `cH` until 15 newer lines push it out.
- The client appends `cH` instead of replacing when the room has fewer than 15 lines (TXCV:128-139): each 1005 then
  repeats them in the chat box. Client behaviour; visible only in a new room.
- A 1004 or 1003 that arrives while `TaiXiuGameView.instance` is null throws in the client (TXMH:99,114 have no null
  guard, unlike 1005/1002/1000). The view is in the same prefab as the controller, so I could not construct the case.

## Contract errors

Sentences of `docs/HOP-DONG-TAI-XIU.md` that the client's code contradicts or leaves incomplete:

1. Line 217-221, "Client tự gửi `310` ở: mỗi `1002`; mỗi `1004`; lúc lộ kết quả; mỗi xác nhận cược." — also at every
   1005 with `gS` 2 (TXGV:409 → `startNewGame` → TXGV:446) and with `gS` 3 (TXGV:414 → TXGV:605 → TXGV:561). It matters
   for load (N-6).
2. Line 105, "`gS` … 3 = đang hiện kết quả" — the client then shows the dice at once, without the shake
   (TXGV:414, `showResult(…, false, false)` → TXGV:623), also a fraction of a second after the close (N-2).
3. Line 150, "`1008` không kèm `b`. Thiếu `b` thì client không ẩn nhãn "cược của tôi"" — right for the label, but every
   1008 rebuilds the client's own-bet copy as 0 (TXGV:508, 517-518), so at 1004 the client takes the "no bet" branch
   (TXGV:682-683) and the label is right only through TXGV:684-685.
4. Line 117, 1004 "hiện "+`gR`"" — only when `gR` > 0 (TXGV:561).
5. Line 288, "đúng 12 mục thì không sang được trang 2" — the last page is unreachable for every multiple of 6 from 12 up
   (TXBHV:61-63, 81), e.g. page 3 of 18 items.
6. Line 55, "Trả **ảnh chụp đầy đủ** cho mọi `1005`" — a server sentence the server does not keep (N-11).

Everything else I compared matches: field names and types of 1000, 1002, 1003, 1004, 1005, 1007, 1008, 1009, 1011 and
`cmd 1` (TXMH:56-146), the 15 chat items, 7 analytics rows, 6 history rows and 10 rank rows (prefabs), `aid` handling
(TXGV:489), the ranking shape and the 500 / 503 paths (GHN:172-180), the E8 texts.

## Checked and found sound

- 1004 before 1003, one indivisible reply per zone: `TaiXiuNarrator.cs:401-415`, `SocketConnection.cs:156-181`.
- No 1008 after a close: `TaiXiuNarrator.cs:308-315` (totals only while the told round is open and unchanged).
- 1002 always with a zero 1008: `TaiXiuNarrator.cs:381-382`; client need: TXGV:450, 792-794.
- A bet's 1000 cannot follow its round's 1004 on the same socket: the work loop is in the bet until its answer is
  queued (`SocketSession.cs:347-352`, `TaiXiuCommands.cs:66-73`); the watch turn waits behind it (`:426-427`).
- Snapshot first, then only newer frames (apart from N-9): the zone is listed before the snapshot is read
  (`TaiXiuNarrator.cs:91-103`, `TaiXiuCommands.cs:112-116`), version and content are read under one lock (`:144-148`),
  frames up to it are dropped (`TaiXiuWatcher.cs:62,112`), the answer is queued before the queued turn runs.
- Per-zone order is the order told, so nothing of round N follows N+1's 1002: one list, appended by the single narrator
  loop and taken whole in one turn (`TaiXiuWatcher.cs:75,182-193`); a 1002 already in a snapshot is dropped (`:62,112`).
- An older snapshot never clears a newer staleness: `TaiXiuWatcher.cs:107-110` (N-9 is the opposite direction).
- A turn queued for a socket that ends, or for a watch replaced or gone, sends nothing: `SocketSession.cs:253-272`,
  `TaiXiuWatcher.cs:122-125`; a second 1005 or a LogOut/LogIn on the same socket leaves exactly one watcher.
- No dice before the close: written only in the close transaction (`TaiXiuRoundStore.cs:249-271`); a snapshot of an open
  round has none of it; 1007 refuses an open, voiding or voided round (`:790`).
- 1007 lists every player's bets by display name, amount, refund and time — exactly what the client's popup shows
  (TXSAV:284-298); the bets of a round still open are never served.
- 1009 paging: `L` at least 1 and at most 500, `S` from 0 to int.MaxValue, by index
  (`TaiXiuQueries.cs:105-119`, `V006_taixiu_rounds.sql:166`); 1007 by index (`V006:189`, `uq_round_sid`).
- `gS` 3 always has the round last in `htr` (the client reads `_results[length − 1]`, TXGV:410): `TaiXiuRoundStore.cs:772`,
  `TaiXiuNarrator.cs:589-598`.
- `rmT` never negative, never above the phase: `TaiXiuNarrator.cs:195-197`, `TaiXiuFrames.cs:23-26`.
- `cH`, `htr`, `gi` always present, `J` never: `TaiXiuFrames.cs:46-57`; `G` present for a bettor, absent otherwise: `:79-92`.
- Integers only, as numbers, within 2^53 − 1, in both codecs: `TaiXiuFrames.cs:236`, `WireCodec.cs:161,320-321,334-337`.
- 1007 and 1009 answered in every path that keeps the socket open: `TaiXiuQueries.cs:24,35,40,53,70,81,99`,
  `SocketSession.cs:627-642`, startup guard `ZoneCommands.cs:153-160`.
- 1009 and the snapshot's own bet are the session's player's, never the body's: `TaiXiuQueries.cs:76`,
  `TaiXiuNarrator.cs:158`; 1004 by `watcher.PlayerId`: `:408`. Names are display names (`V003_identity.sql:57-58`).
- Void notice: once, to bettors only, kept through a snapshot: `TaiXiuNarrator.cs:428-470`, `TaiXiuWatcher.cs:62,112,178`.
- Watcher lifecycle: disposed at LogOut, LogIn as another session, kick and release (`SocketSession.cs:269,694,815-823`),
  replaced by a second 1005 (`:1004-1013`); `Watching` moves only on a real add or remove (`TaiXiuNarrator.cs:96-117`).
- A slow consumer never holds the narrator: `Offer` is a lock and a `TryWrite` (`TaiXiuWatcher.cs:58-79,196-208`,
  `SocketSession.cs:1015-1016`).
- Chat: plain `cc.Label`, no rich text (`ChatItemView.ts:23-27`, prefab); names `[a-z0-9]{6,15}` cannot be "[TOP…" or
  "??????"; server length in UTF-16 units is never above the database's count of characters
  (`TaiXiuChatCommand.cs:25`, `V007_taixiu_chat.sql:23`); a line committed late is told once (`TaiXiuNarrator.cs:525-528`).
- Ranking: business day through `BusinessCalendar` in Asia/Ho_Chi_Minh, yesterday's board never served after midnight
  (`MiniGameRanking.cs:50-57,75`); an empty day keeps `topAssets[0].topUsers` (`LobbyEndpoints.cs:77`; TXRV:42); HTTP 503
  on failure (`:97-111`; GHN:180); `TaiXiuName` is byte-for-byte the client's `T%C3%A0i%20X%E1%BB%89u`.
- E8 texts as approved: `TaiXiuMessages.cs:13-47` against contract §7.
- Frames encoded once per codec per narration: `TaiXiuNarrator.cs:613-623`.
