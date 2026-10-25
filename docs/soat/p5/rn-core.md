# RN-core — round 2 on the narrator's patches (P5.6): memory positions, all-or-none, lateness, pacing, refund notices

Read-only review of `C:\SourceCode-e` (`p5/review-fixes-narrator`, HEAD `e6081b8`). Nothing was built, run, edited or
connected to. Read whole: `TaiXiuNarrator.cs`, `TaiXiuWatcher.cs`, `WakePump.cs`, `TaiXiuCommands.cs`, `TaiXiuRoundView.cs`,
`BetWriter.cs`, `SocketConnection.cs`, `ZoneWatches.cs`, the watch/work-loop parts of `SocketSession.cs`, the close/refund
statements of `TaiXiuRoundStore.cs`, `TaiXiuFrames.cs`, `WireCodec.cs` (encode side), `BackgroundLoops.cs`, `DatabaseWork.cs`,
`DatabaseGate.cs`, the twelve commits of the share, the tests they add or change, `load-self-test.sh`, `load-verdict.py`
(V16), `TaiXiuLoad.cs` (how the generator counts rounds), and the client's `TaiXiuGameView.ts` / `TaiXiuMessageHandler.ts`.

Abbreviations: N = `backend/src/Platform.GameHost/Games/TaiXiu/TaiXiuNarrator.cs`, W = `…/TaiXiuWatcher.cs`,
P = `…/WakePump.cs`, C = `…/TaiXiuCommands.cs`, SS = `backend/src/Platform.GameHost/Realtime/SocketSession.cs`,
TXGV = `Client/assets/minigame/_restored_scripts/r001/TaiXiuGameView.ts`, T = `backend/tests/Platform.GameHost.Tests`.

Result in one paragraph: no path found that moves money, shows a player another player's bet, shows one round's stake in
another, or gives a result away before the close; the wake pump and the three-state turn (none / queued / paced) lose no
wake-up and keep the order told; the supervision is the round view's shape. The defects are where the patches meet each
other: the retry N-6 added serves a zone's OWN 1005 from memory (NC-1); N-3's per-zone deadline has no cheap path, so the
snapshot storm N-6 removed comes back at an opening, per zone, and a winner whose zone is late loses its 1004 (NC-2); the
self-test mutation edd166d retuned is still not deterministic (NC-3); N-3 decides on the host's clock against the
database's stamps and its only real-database test now runs on a clock that stands (NC-4); N-10 moved O(bettors) work in
front of the tell and N-3 moved the lag meter in front of that work (NC-5).

## Findings

### NC-1 [HIGH by the brief's rubric — a bettor shown no bet; reach: a colour switch] The retry of a zone's OWN 1005 is a pushed snapshot, served from memory: a bet taken on the other colour does not show

**Where** (introduced by `46cc57e`)
- C:140-146 — the 1005's read fails ⇒ `RetrySnapshot(watcher)`, no answer. C:157-165 — the same for a 1005 over its budget
  on a zone that did not watch.
- N:359-381 — the retry only queues a turn. W:187 — a turn asks `SnapshotAsync(this, Codec, asked: false, …)`.
- N:263-270 — `!asked` and the round's positions complete ⇒ the player's bet comes from `_positions`, no read.
- N:580, 593, 1055 — `BeginAsync` always reads the positions whole and marks them complete: on a host that has just
  started, the round it starts in is served from memory for the rest of its betting time.
- N:332-333 — "A bet another host took after that read is not known here: it shows at the zone's next own 1005."
- The test that pins it the other way: T/`TaiXiuNarratorTests.Snapshots.cs:274-292`
  ("…another turn after a pause, served from the positions the narrator knows, the database still away").
- The requirement it breaks (the lead's): a zone's OWN 1005 keeps its read by key — bets taken on the other colour must show.

**Scenario** (deploy, blue → green, 10,000 players)
- 20:00:00 round 500 opens; blue drives and serves every socket.
- 20:00:10 green starts. Its narrator's first read is round 500, open: positions read whole, complete. Player 7 has no bet.
- 20:00:25 player 7, on blue, bets Tài 50,000. Blue answers 1000 `tB:50000`; the label shows 50,000.
- 20:00:30 the switch: blue's sockets get 1012 (they bet until then: THIET-KE-P5 §4.8), everybody reconnects to green.
- 20:00:31 player 7's 1005 on green: `asked: true` ⇒ `ReadPositionAsync` waits for one of 24 permits behind the LogIns'
  reads; 20:00:36 its 5 s budget ends (`DatabaseWork.cs:31-33`) ⇒ `SnapshotFailed`, `RetrySnapshot`.
- 20:00:36.5–37.5 the retry — or sooner, the turn the next 1008 / chat line queues: `asked: false`, positions complete,
  `ByPlayer.GetValueOrDefault(7)` is null ⇒ the snapshot of "zones without a bet": `gS:2`, no `b`.
- The client: `startNewGame(500, rmT)` hides both "my bet" labels (TXGV:464-465), `updateBetInfo` sets its own bet to 0
  (TXGV:518); nothing puts it back (a 1008 carries no `b`). Player 7 sees no bet and a balance 50,000 short. A bet on
  Xỉu is refused "Mỗi phiên chỉ được đặt một cửa."; a second bet on Tài answers `tB:70000` and the label is right again.
- 20:00:50 the close reads every position: the 1004 is right. The wrong picture lasts up to the rest of the betting time.

**Why the patch's tests miss it** They assert the opposite: the retried snapshot must come without a read. Every test
has one host; "another host's bet" appears only in the test of a first 1005 that succeeds (Snapshots.cs:105-120).

**What I checked to refute it** The retry cannot pass `asked` (W:187 is the only call from a turn). A fresh host cannot be
incomplete for the round it starts in (N:593 → 1055). Green learns blue's bets by no other way (`BetTaken` is this host's
bet command only, C:84-88; nothing on the bus). Rounds that open after green started are told from their 1002, never
complete, and read by key again — the gap is the first round only. With one colour the memory is whole (every bet is in the
read or in `BetTaken`): the gap needs two hosts taking bets in one round.

**Proof sketch** Harness: round open, narrator begun; `rounds.Positions(id, Position(7, Side.Tai, 50_000))` (written
after the narrator's read: another host's bet); `PositionFault` set; `SubscribeUnansweredAsync(harness, zone, 7)`; clear
the fault; the zone's next turn must contain `"b":{"eid":1,"v":50000}` — today it has no `b`.

**Fix direction** The watcher remembers that its own subscription is still unanswered (set where C:144 and C:161 start
the retry, cleared by a snapshot read by key); while set, its turn reads by key. If "something now" is wanted while the
database is away, serve from memory AND keep the mark, so that a snapshot read by key follows when the read works.

**Confidence** High on the mechanism (a test asserts it). How many first reads fail in a switch at 10,000 players is not
measured: P5.5c at 2,500 had the gate's wait at p99 ~500 ms, and `SnapshotRetryPause`'s own comment expects "the zones a
slow database failed together".

---

### NC-2 [MEDIUM; HIGH if V16 at 10,000 shows `watch.behind{late}` above zero per round] N-3's per-zone deadline has no cheap path: one read by key per late zone at an opening, and a late bettor gets no 1004 at a close — at the same instant the narrator uses for itself

**Where** (`b7e674b`, against what `46cc57e` promised)
- N:663 and N:709 — frames carry `staleAfter = opens_at / closed_at + 1 s`; N:646 and N:683 — the narrator's own test is the
  same instant.
- W:165-176, 266-286 — a turn that takes them later falls behind and asks a snapshot (`asked: false`).
- N:263-270 — at an opening the positions known are the PREVIOUS round's (the 1002 path calls `Tell` without positions,
  N:663): `read = true` ⇒ one `ReadPositionAsync` on the request lane for every late zone.
- N:993-1004 — zones are offered in the array's order: the tail is the same zones at every transition.
- `deploy/scripts/load-verdict.py:658-660` — `taixiu.watch.behind` is a note, judged by nothing.
- T/`TaiXiuNarratorTests.Lateness.cs:156-192` — one slow zone; "the snapshot needs no read" is asserted for the close
  only (:181), not for the opening (:185-191).

**Scenario A — an opening, one pause** 10,000 zones. Round 501 opens at O. O+0.13 s the view reads it; O+0.14 s the
narrator tells `[1002, 1008(0)]`: 10,000 turns queued at once. A collection or a starved CPU holds the process from O+0.2
to O+1.1 s (this host shape has a measured gen1 pause of 1,071 ms, THIET-KE-P4.md:1205). At O+1.1 s every zone's turn
finds its frames late: 10,000 reads by key behind 24 permits and 10,000 snapshots (50 MB) — exactly what N-6 measured away
for a retell ("2,000 reads by key → 0"). Zones whose read misses its 5 s budget stay on the old round until their retry;
`_playing` is false there, so the client answers a bet "Phiên mới chưa bắt đầu!" (TXGV:346).

**Scenario B — no pause, the narrator itself at 0.9 s** A slow read puts the narrator's lag at 900 ms: under the second,
so it tells frames — whose deadline is 100 ms away. The zones served in those 100 ms play the round; every other zone
takes a snapshot of its own, by key. 101 ms later the narrator would have retold with ONE whole read. Between about
(1 s − the fan-out's length) and 1 s the dearest path is chosen.

**Scenario C — a close, the tail** Narrator at closed_at + 0.4 s, fan-out tail + 0.7 s under load (the first V16 run:
pool queue 6,813 items, bet confirm p99 150–380 ms for the same 10,000-item burst): the last zones — the same ones every
round — take their turn past the second. They get `1005 gS:3`: dice at once (TXGV:414), no "Trả Tiền Cân Cửa." (TXGV:672),
and no "+N" at all: `win_amount` is set only by a 1004 (TXGV:674) and is 0 since `startNewGame` (TXGV:442), so
`showResultText(0)` only asks for the balance (TXGV:561, 604-606). The winner learns of the win from the lobby balance,
9 s after the close. Their neighbours are still shaking for 6 s (and the chat is open).
Each such bettor's snapshot is its own 600-node tree: N-6's sharing covers only the zones WITHOUT a bet — 10 of 2,000 in
its test, about a third of the room at a close.

**Why the tests miss it** One zone, a clock moved by hand, the read count asserted where it is 0. No test has more than
one late zone; the benchmark has no transition; V16 does not judge the count.

**What I checked to refute it** There is no other source for an opening's snapshot: N:263 needs `Complete` and the same
round id; `BetTaken` makes a new, incomplete book for the new round (N:340-344). The 310 herd is NOT made worse: the
client asks its balance at a 1002 and at a 1005 alike (TXGV:446). The cost is bounded — one read and one snapshot per
late zone per transition, no loop.

**Proof sketch** Harness: 2,000 zones; round N+1 told on time from its 1002 (`NextRoundToldAsync`); `clock.Advance(1,001 ms)`
before the zones take their turn; take every turn; `Assert.Equal(0, rounds.PositionReads − before)` — today 2,000. On
staging: print and judge `taixiu.watch.behind{reason="late"}` per round in the V16 hold.

**Fix direction** (1) A round told from its 1002 is known "as of its opening": mark its positions complete (empty, plus
`BetTaken`) — the same accepted limit as after a retell — or let the first late zone trigger one whole read for all.
(2) Give the zones a later instant than the narrator's own (or let the narrator retell from, say, 0.7 s): never frames
that expire in the fan-out. (3) Judge the count in V16. (4) For the lead to decide (player-visible): a bettor's pushed
snapshot of a round closed and not settled preceded, in the same turn, by its own 1004 — the client then shows "+N" from
`win_amount` when the 1005 reveals (TXGV:674 then :604-606).

**Confidence** High on the mechanism and on the client's walk. The frequency at 10,000 players is unmeasured.

---

### NC-3 [MEDIUM — harness] `v16-lag` at 600 ms still retells about one transition in three: the self-test's "exactly these two checks" is a coin toss

**Where** `edd166d`: `deploy/scripts/load-self-test.sh:200-208` — `await Task.Delay(600 ms)` inserted before
`if (current.Id != round.Id)` (N:555), i.e. in EVERY step once a round is told. N:505-511 — a step runs on the round it
captured BEFORE its delay, then steps again at once when the view moved. `TaiXiuRoundView.cs:27` — a read every 250 ms.
`backend/src/Platform.LoadGen/TaiXiuLoad.cs:432-438, 518-527` — the generator counts a round only at its first 1002; a
round learnt from a pushed 1005 is bet on but not counted. `load-verdict.py:566-574`.

**Scenario** With the mutation a step lasts ~603 ms and steps start on every third read of the view (reads at +253,
+506, +759 ms). A transition is first read at one of three phases:
- on a step's start: told at v + 600 ms (v = commit-to-read, 3–255 ms): frames, lag over 500 — as the comment says;
- one read into a step: the step in flight ends 350 ms later, the next one sleeps 600 ms: lag = v + ~953 ms — over the
  second whenever v > ~47 ms (about 5 times in 6): RETOLD, no 1002 / no 1004+1003;
- two reads into a step: lag = v + ~700 ms: frames.
So about 0.28 of the openings in the hold come as a 1005. The hold of 300 s sees 4 or 5 openings; one of 4 (or two of 5)
retold makes `rounds` 3 while the bets of ~4.6 rounds are sent: `sent > per_round × (rounds + 1)` ⇒ **"the bettors bet in
every round the hold saw" FAILS**, and with two of 4 so does "the hold saw the game's rounds". By this arithmetic about
half the runs (0.73 with 4 openings, 0.43 with 5) fail a check the mutation does not name, and `--failed-exactly`
reports v16-lag as broken. The commit
says "not run on staging"; `tools/test_load_self_test.py` only checks that the anchor still finds its line.

**What I checked to refute it** `RoundRecord` is a record (value equality): an unchanged round ends the do-while, a
changed one steps again immediately — both as assumed. The delay is before the if-chain, so a step with nothing to tell
sleeps too. The two named checks do fail in every case (the lag is recorded on both paths, N:689, 711, 653, 665).

**Proof sketch** No staging needed: a harness test that applies the same delay through a hook and shows a round at each
of the three phases; or read `taixiu.narrations{retell}` in the mutation's metrics lines — it must be 0 for the comment
to hold.

**Fix direction** Sleep only in a step that carries a change:
`s/^        if (current.Id != round.Id)$/        if (current.Id != round.Id || current.Status != round.Status) await Task.Delay(TimeSpan.FromMilliseconds(600), stop);\n&/`
— the worst case is then v + 600 ms + one short step, under 900 ms. Add "retell = 0" to what the mutation's run asserts.

**Confidence** Medium-high: derived from the code's timings, not run; the exact share moves with the reads' latency.

---

### NC-4 [MEDIUM — latent while database and game host share one clock] N-3 decides on the host's clock against the database's stamps; its only real-database test now runs on a clock that stands

**Where** `b7e674b`: N:645-646, N:682-683 (`time.GetUtcNow() − opens_at / closed_at`), W:275-278 (`_narrator.Now` against
the same stamps). The stamps are `clock_timestamp()` of the database (`TaiXiuRoundStore.cs:293`). The rule it steps
around: THIET-KE-P5.md:725, P5-R9 — "mọi quyết định giờ giấc dựa trên đồng hồ DB; gamehost chỉ dùng đồng hồ của mình để
hẹn giờ". T/`TaiXiuNarrationTests.cs:19-24, 35, 82` — the narrator's clock "standing at the moment the test begins".

**Scenario** The database moves to its own machine (the case R9 was written for). Host clock 1.2 s ahead: every lag is
real + 1.2 s ⇒ EVERY close and EVERY opening is retold: no shake, no 1004, no "+N" for anybody, ever; two snapshot
fan-outs a round; one Warning per transition is all that says so. Host 1.2 s behind: nothing is ever late — N-3 is off,
and a close seen 2 s late shakes for 6 s again while the balance arrives. With 400 ms of skew the second shrinks to 0.6 s
and NC-2 becomes the normal case. Today both run on one VPS kernel: no skew, no effect.

**Why the tests miss it** The harness has one clock for everything. The one test with real stamps had a real clock and
was changed to a standing one "so that a machine busy for a second … cannot make a change late": the comparison of the
two clocks is now exercised nowhere but staging.

**Proof sketch** `TaiXiuNarrationTests` with a `TimeProvider` 1.5 s ahead of the system's: the bettor's zone must get
`1004, 1003` — today a 1005.

**Fix direction** Age on the database's clock plus time elapsed here: the view's read returns `clock_timestamp()` with
the row; lag = (read_at − closed_at) + monotonic time since the read; the zones' deadline is a `GetTimestamp()` value,
not a wall-clock instant.

**Confidence** High on the mechanism; it needs a deployment that does not exist yet.

---

### NC-5 [MEDIUM at large rounds, LOW at 10,000 players] The close builds and encodes a 1004 for every position in both codecs before anything is told — after the lateness test, and after the lag was measured

**Where** `51eba9e`: N:699-707 (a tree per position, watched here or not), N:973-980 (`EncodeBoth` for each).
`b7e674b`: N:682 (lag taken BEFORE that work), N:711 (recorded after it) — before N-3 the meter read the clock after `Tell`
(`git show b7e674b^:…/TaiXiuNarrator.cs`, `CloseAsync`). `load-verdict.py:617-622` judges that meter.

**Scenario** A round with 46,000 bettors. closed_at + 0.13 s the view reads it; + 0.25 s the positions are read; lag
0.25 s ⇒ frames. Then, on the narrator's loop: 46,000 × (a JSON tree + a MessagePack and a JSON encoding + four lazies)
— by reading, 2–2.5 KB and several microseconds each: ~100 MB alive until `Tell` returns (it survives the gen0
collections it sets off; the gen1 pause measured on this host shape was 1,071 ms for 477 MB promoted) and 0.2–0.5 s of
one core. The frames go out at + 0.5…0.8 s with their deadline at + 1 s: NC-2, scenario C, for most of the room — and
each late bettor then builds its own 5 KB snapshot. `taixiu.narrator.lag{close}` says 250 ms; V16's "told every close
within 500 ms" passes. At 3,000 bettors the same work is 20–40 ms: invisible, and equally unmeasured.

**Why the tests miss it** The N-10 tests have two positions; the opt-in benchmark has no close and no bettor.

**What I checked to refute it** A zone that joins while the frames are built does not need them: it is not in the array
captured at the commit (N:984-994) and its own snapshot shows the closed round. Before `51eba9e` nothing was built for a
position without a zone: a bettor's 1004 was built and encoded per watching zone, in that zone's codec, inside the fan-out
(`git show 51eba9e^:…/TaiXiuNarrator.cs`, `CloseAsync`) — and the lag was read after it.

**Proof sketch** Opt-in benchmark: a close with N positions (1,000 / 10,000 / 46,000): time from the step's start to the
first offer, bytes allocated, collections. Unit: with the system clock, the lag recorded must be at least (the last
offer's time − closed_at).

**Fix direction** Read the clock for the meter after the tell. Build for the (player, codec) pairs watching at the commit
only; or commit first and make it "frames or a snapshot": a zone whose frames cannot be built gets `Stale(version)` —
every zone is still told, and nothing is built in front of the tell.

**Confidence** High on the meter and on what is built; the magnitudes are estimates.

---

### NC-6 [LOW] A refund's notice is "told" when it is handed over, not when it leaves: C-6's "never by nobody" does not hold for a bettor whose zone was watching by the server's book

**Where** `9fb2242`: N:820-832 — every bettor with a zone in the array is removed from the refund's owed set; N:839 — the
notice waits in that zone (`kept`). W:253-254 — a watcher disposed drops what waits; SS:1019-1022 — a new 1005 on the
socket disposes the old watcher. N:307 with C:149 — on the snapshot's path the player is removed before `Enqueue`, which
can refuse (socket closing). `RealtimeEndpoints.cs:21, 226` — a socket the client abandoned without a close frame lives
here for up to 20 + 20 s.

**Scenario** One host. Round 41 is refunded at 20:01:10 (no driver at its close). Player 7's phone lost its connection at
20:00:55; the server still holds the socket. `TellVoid`: player 7 is "watching" ⇒ told live, to a socket nobody reads,
and owed nothing. 20:01:20 the client reconnects, sends 1005: snapshot of round 42, no notice — C-6's own sentence:
"bet gone from the table, balance back, not a word". The same when a second 1005 already waits in the socket's work queue
at the instant of the refund: it replaces the watcher that holds the notice (round 1's suspicion, still there).

**Why the tests miss it** Every zone in `TaiXiuNarratorTests.Refunds.cs` takes its turn.

**Fix direction** The lead already accepts "twice at the worst": do not strike the bettors told live; a notice stays owed
until it goes out with the answer to the player's own 1005 (or the ten minutes pass). A zone that stays connected sends
no further 1005 and is told once; one that comes back is told again.

**Confidence** High on the code; it is at-most-once delivery, which the commit message words as a guarantee.

---

### NC-7 [LOW] `BetTaken` lives in the socket's handler: a bet whose socket ends while its batch is in flight is taken and never learnt

**Where** `46cc57e`: C:82-88 — `PlaceAsync(…).WaitAsync(cancellationToken)`; the socket ends ⇒ the handler stops there, the
batch commits (`BetWriter` never drops it), `BetTaken` is not called.

**Scenario** Round retold while open (a catch-up, a late opening, a host's first round): positions complete. Player 7
bets; the socket drops before the answer. Reconnected, its own 1005 reads by key and shows the bet. Any snapshot it is
PUSHED later in that round (overflow, a second retell is fine, a queue full) is served from memory: no `b`. Heals at the
close. Needs two rare things at once.

**Fix direction** Tell the narrator where the batch's outcome is handed out (`BetWriter.Answer`, per receipt), not after
the socket's await.

**Confidence** High by reading; rare.

---

### NC-8 [LOW] Tests that prove less than they say, and what no test guards

- **N-10's "to none for ever" is bounded only by N-3's order of lines** (positions → lateness test → build, N:679-707):
  a close whose frames can never be built is retold after 1 s. No test holds the two together — the N-10 tests run on a
  clock that stands; a later edit that builds before the lateness test brings "told to nobody, every read, for ever"
  back with every test green. One test: a position without a refund, clock + 1,001 ms ⇒ every other zone has a `gS:3`
  snapshot. (The zone of that position then fails its snapshot every second until the next round — N:458, W:189-195.)
- **The retry test pins NC-1** (Snapshots.cs:274-292); **the late-opening test does not count reads** (Lateness.cs:185-191).
- **N-6's headline numbers are a room with 0.5 % bettors** (Snapshots.cs:26-27: "12 frames encoded"); at a retold close
  about a third of the zones are bettors, each with its own tree.
- **Nothing in CI guards the allocation diet or the reuse of the zones' array** (`e0b8753` says so for the array; the same
  holds for the struct, the ValueTask, the shared arrays): the proof is `NARRATOR_BENCH=1`, skipped by default, and it
  measures the steady state of one betting phase — no opening, no close, no bettor, no snapshot.
- **The paced path never runs through a real `SocketSession` in CI**: socket tests have rooms under 65 zones
  (N:996); the pump's wake from its own thread into the work queue is exercised on staging only.
- `The_totals_wake_a_large_room_over_a_good_part_of_a_second_not_in_one_burst` holds a real-time range (150 ms – 2 s).

## Suspicions (unproven)

- **`v16-no-1002` may also miss its exact set since N-3.** A zone pushed a 1005 that names the new round re-arms the
  generator for everybody (`TaiXiuLoad.cs:521-527` writes the shared `_sid`): a single "late" zone, or one late opening,
  in two rounds of the hold ⇒ bets sent for rounds never counted ⇒ "the bettors bet in every round the hold saw" fails
  beside the three expected checks. Needs a stall of ~0.7 s at an opening on staging.
- **A pump whose ticks come more than ~150 ms apart for more than ~6 s** (a starved pool) wakes a tenth of what waits per
  tick; the last zones wait past 32 frames ⇒ overflow ⇒ in a round told from its 1002, one read by key each. Below ticks
  of 90 ms the cap never binds (P:136). Not reachable in the benchmark's numbers (probe max 119 ms, once).
- **A zone that fell behind because its work queue was full has no retry** (W:364-376): N-6's timer covers a failed
  read only. At a close it shows "00" until the next narration — up to the next 1002. Older than these patches.
- **After a first chat read that failed** (`e0b8753`, N:582-590) the next step tells the newest 4 OLD lines as live lines
  (N:908-925, `shown` is empty); the other 11 reach a client only with a later snapshot.
- **At 10,600 zones and more the zones' array is a large object** (8 bytes a zone), rebuilt at the first narration after
  any join or leave — in a busy room, at most narrations.
- **A notice handed to a send queue whose socket then dies** is lost like NC-6; only an acknowledgement would close it.

## Checked and found sound

- Memory is keyed by player and guarded by the round's id on every use: N:263, N:340-351, N:1041-1044. A late answer of an
  older round changes nothing; the first bet of a newer round starts a new, incomplete book ⇒ reads by key.
- The watcher's player is fixed at `Watch` (W:54-60); LogOut, a LogIn as another session and a kick dispose it
  (SS:703-711, 737-752, 827-835); a turn queued for a disposed watcher sends nothing (W:160-163). One work loop per socket:
  a bet, a 1005 and a turn never interleave.
- `BetTaken` only on a receipt, i.e. after the batch's COMMIT answered: C:84-88, `BetWriter.cs:253-262`.
- The shared snapshot is never served to a bettor the memory knows (N:287-289); it is keyed by the version, and the told
  state and the version change under one lock (N:984-994, 1016-1021); life 100 ms, a clock set back rebuilds (N:391).
  A bet does not bump the version and need not: its zone gets its own frame.
- The larger stake wins in both orders (N:348, N:1049); the close's read replaces everything under the lock that shows the
  close (N:986-990, 1046-1051); a `BetTaken` after it cannot put back a record without its refund (the stake guard), so
  `Describe` (N:458) cannot throw on it.
- Told to every zone or to none: every frame encoded before the commit (N:973-980), the offers after it cannot fail.
  "To none for ever": bounded at 1 s (see NC-8); said by `StepFailed` (one line per 10 s) and `ToldLate`.
- Order per zone: one list, taken whole (W:93, 312-340); an urgent narration wakes a paced zone, which takes everything
  in the order told (W:346-352). A 1008 has no session id (TXGV:507-526) and cannot follow the next round's 1002: no
  totals are told once the round is not open (N:563-566), and the close flushes every paced zone.
- No lost wake-up in none / queued / paced — walked: offer vs turn, urgent vs pump, pump vs retry, dispose vs offer
  (W:110-116, 153-156, 244-260, 346-361). A zone woken ahead leaves one stale entry in the pump; it can only wake a later
  paced turn early.
- Pump: Σ(count − woken) equals the queue's length and FIFO matches the batches (P:93-102, 139-147); the arithmetic is in
  `long`; the signal cannot be lost (P:105-108, 172-180); the backlog is at most the zones plus one stale entry per urgent
  wake; no timer callback, nothing registered on a token (P:177; N:372) — THIET-KE-P4 §4.5.4 holds. A tick that throws
  fails the narrator's service (P:168-187, N:147).
- 32 frames: a turn is at most the snapshot + the notices + 32, far under 256 (W:86-93; `SocketConnection.cs:161`). A
  client that reads slowly does not make frames wait in the zone (`Enqueue` never blocks): only a busy work loop, a late
  pump or a late pool do. At the most told (5 frames a second) the bound is 6.4 s of a blocked work loop, 10.7 s at the
  load measured (3 a second); the old bound in the same terms was 6.4–16 s. A zone taking its turn 3–4 times a second
  holds 2 frames.
- N-9: a snapshot older than the zone's last fall goes alone (W:204-209); whatever made the zone stale queued a turn.
- One close, one zone: frames or a snapshot, never both, never neither (W:165-176, 211-223) — "neither" only through a
  full work queue (above).
- `closed_at` is stamped by the last statement before COMMIT (`TaiXiuRoundStore.cs:290-312`): the close's own transaction
  does not eat the second.
- V12: a retell cannot show the result later than the balance unless the narrator (or the zone's work loop) stood still
  for the whole 9 s; the push travels through the same host.
- Supervision (`104579a`): both loops started and supervised in `StartAsync` (N:142-149), `StopAsync` nothing (N:152),
  `ExecuteAsync` hands the host the supervision (N:175); disposal once (N:157-160), the container's second call is a
  no-op and comes after the first has ended; the loops end only on the narrator's stop (N:493-498, P:183-186), so no
  normal end is reported as a fault; a retry after disposal ends at once (N:372).
- Refunds: the gate (N:768-778) walked for a refund nobody saw, one seen live and passed over later, one refunded before
  the window, a young game, a refunded current round; once per player per host (N:307); the window is minutes, the
  clocks' difference does not matter; the read goes by `uq_round_sid` for at most the window's sessions and by
  `round_player`'s key (`TaiXiuRoundStore.cs:870-877`); a catch-up sets what is told to the current round — no loop.
- Self-test anchors against the new code: `v16-closed` (`TaiXiuRoundView.cs:50`), `v16-no-1002` (N:662),
  `v16-slow-bets` (C:90 — the delay now lands after `BetTaken`, before the reply: same meaning), `v16-no-310`
  (`ZoneCommands.cs:252`).
- Arrays shared by every zone of a codec are never written (W:320; SS:820-824; `SocketConnection.cs:156-181`); the work
  item's shared empty frame is never read (SS:103, 431-432); one snapshot tree encoded in two codecs at once is read
  only (`WireCodec.cs:160-203, 295-342`).
- No test of the share was deleted; the three data changes of `b7e674b` keep their assertions (the real-database one
  aside: NC-4).

## Verdict per commit

- `46cc57e` N-6 — the retell is as cheap as claimed and the memory is safe by key and by round; **NC-1** (the retried own 1005 is served from memory), NC-7; its saving does not reach a late zone at an opening (NC-2).
- `e0b8753` N-11 — sound; a cosmetic replay of 4 old chat lines after a failed first read; the array's reuse has no guard in CI.
- `51eba9e` N-10 — all-or-none holds; its bound "not for ever" is N-3's by accident of order and untested; it put O(bettors × 2 codecs) in front of the tell (NC-5).
- `104579a` N-10 round 2 — sound; the round view's shape, nothing found.
- `e9df417` P-1 — the pump is sound (no lost wake, bounded, ordered); proven for the steady state only, by a benchmark CI skips.
- `171befb` N-9 — sound.
- `b7e674b` N-3 — does what it says on one clock and one zone; NC-2 (the per-zone deadline is dear and unjudged), NC-4 (host clock against database stamps, real-clock test gone), NC-5 (the lag meter moved in front of the work).
- `60ee5f5` N-5 — sound; the bound is equal to the old one or up to 2.5 times tighter in time, never a close.
- `9fb2242` C-6 — sound on who, when and once, and on its read; "never by nobody" is at-most-once (NC-6).
- `27a6cf3` — a comment and a test's patience; sound.
- `edd166d` — **NC-3**: 600 ms is not under the second for a step already in flight; the mutation is not deterministic.
- `4884a33` — an honest opt-in baseline of one betting phase; not a guard, and blind to transitions.
