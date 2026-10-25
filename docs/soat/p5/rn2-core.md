# RN2-core — review of the narrator's round-2 patches and their reconciliation with M3-2 / M4-4 (P5.6)

Read-only review of `C:\SourceCode-e` (tree read at HEAD `6ba0aab`; the patches are `git diff 5050ecc 54e4820`). Nothing was
built, run, edited or connected to. Every statement below is **READ** (I opened the line) unless marked **INFERRED**.

Read whole: `TaiXiuNarrator.cs`, `TaiXiuWatcher.cs`, `TaiXiuCommands.cs`, `BetWriter.cs`, `TaiXiuRoundView.cs`,
`TaiXiuServiceCollectionExtensions.cs`, `ZoneWatches.cs`, `SocketSession.cs` (work loop, sessions, watches), `DatabaseWork.cs`,
`DatabaseGate.cs`; in `TaiXiuRoundStore.cs`: `ReadLatestRoundSeenAsync`, `InsertRoundAsync`, `CloseAsync`, `PostBetBatchAsync`,
`TakeBetsAsync`, `ReadAppliedBatchAsync`, `ReadBetBatchFateAsync`, the position reads, `ReadHistoryAsync`. Tests:
`TaiXiuNarratorHarness.cs`, `TaiXiuNarratorTests.{LateBets,LateZones,Closes,Clocks}.cs`, the NC-1/NC-2/NC-7 part of
`…Snapshots.cs`, `TaiXiuNarrationTests.cs`, `TaiXiuRoundViewTests.cs`, `SocketProtocolTests.LateBets.cs`, the `BetWriterTests`
hunks with `StagedClock` and `HeldLedger`. Documents: `HOP-DONG-TAI-XIU.md` whole, `THIET-KE-P5.md` §4.5 (late bet) and §4.9,
`rn-core.md`, `rn-requests.md` (headings), `r3-money.md` M3-2, `r4-money.md` M4-4, the journal's top entry, the message of
`2c8f381`. Client: `TaiXiuGameView.ts` 395-830, `TaiXiuMessageHandler.ts` 48-146 (in `C:\SourceCode\Client`).

Abbreviations: N = `backend/src/Platform.GameHost/Games/TaiXiu/TaiXiuNarrator.cs`, W = `…/TaiXiuWatcher.cs`,
C = `…/TaiXiuCommands.cs`, BW = `…/BetWriter.cs`, V = `…/TaiXiuRoundView.cs`,
SS = `backend/src/Platform.GameHost/Realtime/SocketSession.cs`,
RS = `backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs`, T = `backend/tests/Platform.GameHost.Tests`,
TXGV / TXMH = the client's `TaiXiuGameView.ts` / `TaiXiuMessageHandler.ts`.

## Verdict

1. The three rules hold in every order of events I could build on one host: no bet shown that was not taken, no frame 1000 on
   another round, no other player's numbers, no result before the database's close, and the sealed book is whole because the
   close really waits for every batch (FOR SHARE against FOR NO KEY UPDATE). No CRITICAL and no HIGH found.
2. One MEDIUM: a bettor whose own 1005 is still unanswered when its round closes (NC-1's retry) is never told its 1004 — its
   zone watched through the close, the frames were built, offered and then dropped by a snapshot served as "asked". Five LOW:
   a second door beside "the one door", a blind spot in the new lateness clock, a bound the documents state and the code does
   not have, a broken position nobody learns of, and tests that prove less than they say.
3. The tests are tight against the mutations I tried by reading (18, all red). The changed test of the other branch is a
   fix of the test, not a cover: it now waits for the state its assertions were written for.

## Findings

| Id | Sev | Where | One line |
|---|---|---|---|
| N2C-1 | MEDIUM (HIGH by the letter of the brief's rubric: "a bettor's 1004 never told") | W:253-257, N:337, N:345 | A zone whose own 1005 is unanswered at its round's close gets the retried snapshot as "asked": no 1004, and the close's frames that waited in it are dropped — in NC-1's own scenario (switch + slow key reads) that is every reconnected bettor whose read failed across the close |
| N2C-2 | LOW | C:161-162, N:313-317, W:253-257 | A 1005 that comes before the narrator has a round to show is answered later by a PUSHED snapshot: from the book (not by key), with a bettor's 1004 first (a second 1004 after a restart inside the 9 s), and through no door that ends a debt |
| N2C-3 | LOW | V:51-55, V:132-133, N:818-833, N:551-557 | Lateness leaves out the time between the database reading its clock and this host stamping the answer — the error is on the unsafe side ("in time"), is as long as whatever held the continuation, and the lag meter V16 judges is blind to it too; a zone's deadline moves by the build time; `rmT`/`gS` of the snapshot sent "in place of frames told late" are still host wall clock against database stamps (NC-4 fixed the decision, not the frame) |
| N2C-4 | LOW | THIET-KE-P5 §4.9 l.850-851, journal "≤ 250 ms"; N:663-691, N:815; BW:110-119, 438 | "At most one view read, 250 ms" is not a bound: the late-learnt bet is missing from pushed snapshots until this host has TOLD the close (a view read with a 2 s timeout, then one whole positions read, 5 s budget, retried a read at a time). And R1 as written ("only a bet answered while its round took bets") is not what the code tests: `Taken` is told every bet not learnt from the fate read, also one the ledger answers after the close |
| N2C-5 | LOW | N:846-874, N:877-888 | Since NC-5 a position the close stored no outcome for is seen by nobody unless its player's zone watches: no log line; and when it does watch, the whole room loses its shake (retell) while that zone's snapshot fails once a second to the end of the round |
| N2C-6 | LOW (tests) | T/SocketProtocolTests.LateBets.cs:62-91, :324-332; T/TaiXiuNarratorHarness.cs:428-449 | The end-to-end "host still shows the round open" test asserts `gS:2`, a state one clock cannot reach (production: `gS:1`); every late-bet socket test runs with lateness switched off by its fixture; no test for N2C-1, N2C-2, N2C-3; negative checks of 2 s on a 1 s REAL timer |

---

### N2C-1 [MEDIUM] The retry of a zone's own 1005 is "asked" for ever: a bettor whose round closes before it is answered never gets its 1004

**Where**
- C:151-159 and C:190-200 — a 1005 whose read fails, or one over its budget on a zone that did not watch: `watcher.OwnUnanswered()`,
  `RetrySnapshot`.
- W:253-257 — every later turn of that zone: `SnapshotAsync(this, Codec, asked: owed == OwnRequest, …)`.
- N:337 — the bettor's own 1004 goes in front of a snapshot only `if (!asked && …)`.
- N:342, N:345 — the same snapshot marks the close shown (`CloseShown`) and `Shown(version)` drops what waited (W:175): the
  `[1004, 1003]` the close built for this (player, codec) and offered to this very watcher (N:1208-1211).
- `THIET-KE-P5.md` §4.9, table "Một cửa", row 3: "thử lại … | `1004`: như câu nó thay" — the design says it. What it does not say
  is that this zone was WATCHING at the close.

**Sequence** (NC-1's own: a colour switch, key reads slow behind the LogIns)
1. 20:00:31 player 7 (60,000 on Tài, taken on blue) reconnects to green and sends 1005. The read by key waits for a permit and
   fails at its 5 s budget (`DatabaseWork.cs`): `OwnUnanswered`, retry in 0.5–1.5 s. Each retry reads by key again and may
   fail again; nothing is served meanwhile (W:302-309, by design).
2. 20:00:50 the round closes. The zone is in `watching` (N:808-812): its `[1004 GX 109,000, 1003]` is built (N:846-874) and
   offered; the zone is stale, the frames wait (W:118-119).
3. 20:00:51 a retry's read answers. `asked: true` ⇒ no 1004; `CloseShown(R)`; `Shown` removes the waiting close. The zone
   gets `[1005 gS:3]` alone.
4. The client: dice at once (TXGV:414), no "Trả Tiền Cân Cửa." (TXGV:672), no "+N" — `win_amount` is set by a 1004 only
   (TXGV:674) and is 0 (TXGV:442). `ToldClose(R)` is now true: no later snapshot brings the 1004 either. The winner learns
   of the win from its balance, 9 s after the close — the very outcome NC-2's decision removed for a late zone.

The "asked ⇒ no 1004" rule exists because a NEW watcher cannot know whether the client had the 1004 through the watcher it
replaced. Here it can know: the close was offered to THIS watcher, so no earlier watcher of the zone can have sent it.

**Why the tests miss it** Every test of the retry has an open round (`…Snapshots.cs:381-471`); the tests of a pushed 1004
(`…LateZones.cs`) have zones whose 1005 was answered.

**Red test (in words)** Harness, round open, narrator begun. `PositionFault` set; `SubscribeUnansweredAsync(harness, zone, 7)`.
Positions: player 7 with refund and payout; `rounds.Show(Closed(…))`; a probe zone takes its 1003. Clear the fault. The
zone's next turn must be `[Won109000, 1005 gS:3 …]` — today `Assert.Equal(2, turn.Length)` fails: one frame.

**Fix direction** Decide the 1004 on what the zone was told, not on who asked: a snapshot that drops an untaken narration
whose `CloseOf` is the round it shows carries the bettor's 1004 even when it is read "as asked". A watcher made after the
close was told has no such narration and keeps today's behaviour (a page that has just loaded).

**Confidence** High on the mechanism (three lines). How many 1005 reads fail across a close in a switch is not measured.

---

### N2C-2 [LOW] A second door: the 1005 that came before the narrator had a round to show

**Where** C:161-162 — `snapshot is null ? null : Hand(…)`: nothing is marked on the watcher. N:313-317 returns null before
`OwnAnswered`/any flag. The zone's snapshot then comes with the narrator's first `Retell` (N:717 → N:1238-1241 → W:145-159):
a turn with `owed == NothingOwed` ⇒ `SnapshotAsync(asked: false, byKey: false)` (W:253-257) — a PUSHED snapshot.

**What follows**
- It is served from the book (N:302-305), not by key. Contract §1 says of the same case only "ảnh chụp tới cùng lần kể đầu
  tiên", and of every own 1005 "luôn đọc `b` theo khoá … kể cả khi câu trả lời phải đẩy sau". The book was read by
  `BeginAsync` after the 1005, so on one host it holds the player's bets; a bet whose batch commits after that read and whose
  answer went to a socket that is gone is missing until the close.
- It has a pushed snapshot's rule for the 1004 (N:337): in a round closed and not settled a bettor gets `[1004, 1005]`. A
  client that took `[1004, 1003]` from the process that died, and reconnects to the restarted one inside the 9 s, gets a
  second "Trả Tiền Cân Cửa." and its "+N" again. The design's row for "client gửi `1005`" says "`1004`: không".
- `Hand` never runs for it and `_answeredWith` is not set (W:284: `owed != NothingOwed`): a refund notice that goes with it
  ends no debt — the player is told again at its next own 1005 (the other reviewer's subject; listed for completeness).

**Reach** Only zones whose 1005 is handled before `_told` is set: after a host start, the narrator begins at a read of the
view (N:615; its second one on the fake host, says the journal's pitfall 5) and then makes `BeginAsync`'s reads — some
hundreds of milliseconds after the listener is up, longer when one of those reads fails (N:701-703 are not caught: the
begin is tried again a read later). INFERRED: a client that was
retrying its connection lands in that window; with blue/green the new colour has begun long before the switch, so this is
the crash-restart case.

**Red test (in words)** Harness started with `HistoryFault` set, the round closed, a position with an outcome for player 7.
`new TaiXiuSubscribeCommand(narrator).HandleAsync(Subscription(zone, 7))` ⇒ null. Clear the fault. The zone's first turn:
expected one 1005 and `PositionReads` + 1; today `[1004, 1005]` and no read.

**Fix direction** `if (snapshot is null) watcher.OwnUnanswered();` in C:161 — the first retell then answers it by key, as
asked, and the watcher's next turn ends the debt, as for the retry (third row of the table).

---

### N2C-3 [LOW] The new clock is blind between the database's reading and this host's stamp, on the unsafe side

**Where** V:132-133 — `SeenAt` is `clock_timestamp()` inside the statement (RS:150-160); `Stamp` is `time.GetTimestamp()` once the
awaited read has come back. V:51-55 adds only the time since `Stamp`. The comment says "a few milliseconds, on the side of
'in time'". N:818 / N:769 decide on it; N:826, 836, 778, 794 record it (`taixiu.narrator.lag`).

**Sequence** The read that first shows the close is answered by the database at closed_at + 0.2 s. The process is held for
1.07 s before the continuation runs (the gen1 pause measured on this host shape, or a thread pool with thousands of work
items queued — 6,813 in the first V16 run; both numbers as rn-core.md cites them, not re-read by me). `Since(closedAt)` = 0.2 s. The narrator tells frames; the
zones' deadline is `StampAfter(1 s − 0.2 s)`: frames are taken as "on time" up to 2.07 s after the close; the meter says
200 ms and V16's "told within 500 ms" passes. The old wall-clock comparison saw such a pause (on one machine).
What it costs: the dice are revealed that much later, towards the settlement's balance push (RevealMargin 3 s). The balance
ahead of the dice needs a hold of about 2 s or more (INFERRED: deadline closed_at + hold + 1 s, 6 s of shaking, settlement
at + 9 s) — not a result before the CLOSE in any case.

**Also in this patch's clocks**
- N:832-833 — `lag` is taken before `ForBettors`, `StampAfter(…)` after it: the zones' deadline is closed_at + 1 s + the build
  time (the commit's own numbers: 11–31 ms at 46,000 positions). Small; the contract says "1 s kể từ mốc đó".
- N:551-557 — `Describe` still computes `gS` and `rmT` from `time.GetUtcNow()` against `closes_at` / `closed_at`. NC-4's scenario
  (database on its own machine, host 1.2 s ahead): the snapshot a zone is sent "in place of frames told late — it carries
  the time really left" (N:60-61) is 1.2 s off, and a 1005 in the last 1.2 s of betting says `gS:1`. Latent, as NC-4 was.

**Why the tests miss it** `ScriptedRounds.ReadLatestRoundSeenAsync` (T/TaiXiuNarratorHarness.cs:428-449) reads the clock and
returns in one step: no test can put time between the two.

**Red test (in words)** A store double that computes `SeenAt`, then advances the `SteppedClock` by 1 s before it returns. A
close stamped 0.2 s before `SeenAt` must be retold (it is 1.2 s old); today it is told as frames and the meter records 200.

**Fix direction** Stamp before the statement is sent (inside the store, next to the command, so that neither the gate's wait
nor the pool's is counted) and use that stamp for "may this still be told as frames?": the error is then the request's way
there, on the side of "late" — a snapshot, which is always right. Keep today's stamp for the meter if both are wanted.

---

### N2C-4 [LOW] "At most one view read, 250 ms" is not the bound; and R1 as written is not what `Taken` tests

**The bound** (journal, "Đã thấy mà không sửa"; THIET-KE-P5 §4.9 l.850-851; §4.5 "host chưa thấy ván đóng")
A bet learnt from its batch's fate is not told (BW:438), so the book of its round lacks it until `Know` replaces the book at
the close (N:1256-1268). That happens when this host has TOLD the close, which needs:
- a read of the view that shows it — each attempt has the statement's 2 s (RS:156) inside a 5 s budget that also covers the
  wait for one of the background lane's 2 permits (`DatabaseWork.cs`, `DatabaseGate.cs`), then 250 ms (V:126-166);
- then the close step's whole read of the positions (N:815), 5 s budget, tried again only at the next view read. While it
  fails the step throws before `ChatAsync` (N:683-690): nothing at all is told on this host.
The late answer comes before that in two ways: both woke on the same view read (BW:396-403 cut the pause; the narrator's
positions read and the writer's fate read race), or the writer's pause ran out while the view was stale. In both the window
is as long as the database keeps this host from telling the close, not 250 ms.
What the zone shows meanwhile: its answer, read by key, has `b` (N:302-323). A snapshot PUSHED in the window (it needs an
overflow, a full work queue or a retry — no close or opening is told in it) has no `b`. On one clock that snapshot is
`gS:1` (the round is past its time: N:553-556) and the client then keeps its label (TXGV:409: no `startNewGame`); with the
host's clock behind the database's it is `gS:2` and the label is hidden (TXGV:464-465) until the 1005 after the close.
Harmless in practice; the documents should say "until this host has told the close".

**R1's wording** BW:110-119 "Told every bet taken WHILE ITS ROUND WAS OPEN", N:464-465 "only a bet answered while its round took
bets", THIET-KE §4.9 "khi ván còn mở". The test in the code is `AfterItsRound: false` = "not learnt from the fate read"
(BW:355, 438). A first send answered late, or a resend the ledger finds applied (RS:744-746 → 914-936, after a fate read
that said "open": BW:291-299), is told through `Taken` although the database has closed the round. It does no harm — an
unsealed book takes a real stake and the close replaces it; a sealed book ignores it (N:452); another round is ignored
(N:471) — but the sentence a later reader will rely on ("the narrator is never told a bet after its round") is false, and
R2 is what makes it safe, not R1.

---

### N2C-5 [LOW] One broken position: who learns of it now?

**Where** N:860-866 — the outcome of a position is looked at only when a zone of that (player, codec) watches. N:877-888
(`TotalsOf`) does not look either. Before NC-5 every position was checked before the close was told (`git show 5f82432^`).

- Its player does not watch: the close is told; no log line anywhere in the narrator. The position surfaces when that
  player's zone next takes a snapshot of the round (N:580 throws ⇒ `SnapshotFailed`, one Error line per 10 s for every
  socket together).
- Its player watches: `ForBettors` throws at every read (N:639-643, `StepFailed`) until the close is 0.7 s old, then the
  room is retold (N:819-827): no shake for anybody, every bettor `[1004, 1005]`; that one zone's snapshot throws at every
  retry, once a second, to the end of the round (W:259-265).
"No longer blocks the close" is true; the price is that the narrator stopped being the place where a close without
outcomes is noticed. The close's own transaction guards it (RS:376-380), so this is a second line only.

**Fix direction** Count the positions without refund or payout while `TotalsOf` walks them and write one Error line: no frame
is built, the close is told as now.

---

### N2C-6 [LOW] Tests that prove less than their names, and what has no test

- **T/SocketProtocolTests.LateBets.cs:62-91** `A_bet_learnt_while_this_host_still_shows_its_round_open_…` asserts
  `"gS":2`. The fixture's rounds lie 50 s ahead of both clocks (`LateBets.Round`, :328-332; the host's clock is a
  `FakeTimeProvider` started at real now). On one clock the database cannot have closed a round whose `closes_at` this
  host has not passed: production sends `gS:1`, `rmT` 0 (N:553-556). What the client does with it (TXGV:409 nothing, :418
  the label from `b`) is shown by no test; contract §3.4 says "ảnh chụp của ván còn đang cược".
- **Every socket test of a late bet runs with lateness off**: `Since(closedAt)` is about −50 s by the same fixture ("so
  each of its steps is seen in time"). The late answer against a close that is retold, or frames that expired behind the
  bet (W:281-299 from `AnswerByKeyAsync`), is covered in the narrator harness only, by direct calls.
- **No test**: a close while a zone's own 1005 is unanswered (N2C-1); the first snapshot after "nothing to show yet" in a
  closed round (N2C-2); time between the database's clock and the host's stamp (N2C-3).
- **Real time**: the retry pause is a real second (`SteppedClock` does not override `CreateTimer`), and the negative checks
  that guard it wait 2 real seconds (`QuietAsync`, `…Snapshots.cs:400, 492, 514`): on the busy machine CI runs on, a second
  pause that fires late passes them.
- **Mutations I tried by reading, all red**: BW:438 without `AfterItsRound: false` (`BetWriterTests` "…is not told as taken…":
  `Assert.Empty(told)`); the hook after `TrySetResult` (the `Answered` flag of "Each_bet_taken_is_told_before_its_answer…");
  N:452 without `!Sealed`; N:1260 without `Clear()`; N:471 without the id (`…Snapshots.cs:252-253`); N:302 without the
  round's id (`…LateZones.cs:163-188`); N:337 without `!asked`, without `!ToldClose`, with Settled; N:342 without
  `CloseShown`; N:346 `asked` only; W:193 and W:198 removed; W:449-452 and W:460-463 removed (both shapes of the turn are
  in `…LateZones.cs:99-130`); the `unbuilt` scan removed (`…Closes.cs:104-136`); N:819 with `ToldLateAfter`; C:97 back to
  a new subscription (`SocketProtocolTests.LateBets.cs:33-59`).
- **The changed test of the other branch** (`BetWriterTests.A_fate_that_cannot_be_read_once_the_round_was_seen_to_leave_open_…`,
  `8277ce5`): a fix of the test. The old wait (`AsleepAsync(1)`) was already true during the FIRST pause, before the writer
  cut it and read the fate; the test then enumerated a plain `Queue` (`ledger.FateFailures`) while `HeldLedger.FateAsync`
  dequeued from it. The new condition (`Woken >= 1 && Asleep == 1`) is reached only once the second pause sleeps — after
  the failed fate read (`Sleep.Over` decrements before it counts; the second timer is made after `FateAsync` threw). The
  assertions are the same five. The mutation "ask the view again once it said the round left open" stays red at
  `Assert.Equal(1, asked)` (it would be 3). The later waits were never racy: `FakeTimeProvider.Advance` fires the timer,
  and with it `Sleep.Over`, before it returns.

---

## The late bet: order of events → what the bettor's zone receives

The bettor's socket is inside its bet's handler from the bet to its answer (SS:353-358: one work item at a time), so
nothing narrated reaches it before the answer: it waits in the watcher. Round R, the bettor P, its zone's watcher Wz.

| # | Order of events | The narrator's book | Frames to the bettor's socket, in order | Client |
|---|---|---|---|---|
| 1 | Answered by the ledger while R takes bets | `Taken` ⇒ stake in R's book | `1000`; at the close `[1004, 1003]` (if its turn is more than 1 s late: `[1004, 1005 gS:3]`) | "Đặt cược thành công!", then the usual close |
| 1b | Answered by the ledger (first send, or a resend found applied) after the database closed R | `Taken`: before this host told the close ⇒ added, then replaced by the close's read; after ⇒ ignored (sealed) | `1000`, then the close that waited: `[1004, 1003]` within 1 s of closed_at, else `[1004, 1005 gS:3]` | the toast after the close, on the round the socket still shows — its own (the author's "seen, not fixed"; I could not move it to another round) |
| 2 | Learnt from the fate after the database closed R, before this host told the close | not told; R's book lacks it until the close is told (N2C-4) | `1005` of R as this host shows it — `gS:1` on one clock, `gS:2` only with the host's clock behind — with `b` = the stake, read by key; then `[1004, 1003]` when the close is told | label from `b`, no toast; then the usual close, once |
| 3 | Learnt after this host told the close, before the settlement | sealed book holds it (the close read it) | `[1004, 1005 gS:3, b.v = stake − refund]`, then what was kept (a refund's notice); the `[1004, 1003]` that waited are dropped; `_closeTold` = R | one "Trả Tiền Cân Cửa.", dice at once (earlier than the room, accepted), "+N" |
| 4 | Learnt after the settlement, before the next round is told | sealed | `[1005 gS:3, b]` alone | dice, no toast, no "+N"; the balance has told |
| 5 | Learnt after the next round was told | R+1's book | `[1005 of R+1, gS:2]`, no `b` (unless P bet in R+1 through another socket) | nothing of R at all: no toast, no result; balance by 310 |
| 6 | R refunded, told before the answer | — | `[1005 gS:1, totals 0, no b]`, then the kept notice, once | the notice |
| 6b | R refunded, answer first | — | `1005` of R as still shown (with `b`), later the notice | the same |
| 7 | The answer's read by key fails | — | nothing now; the retry (0.5–1.5 s) is still "the server's answer": by key, the 1004 first — one of rows 2–6 as it then stands | — |
| 8 | The narrator has nothing to show yet | — | nothing now; with its first retell, by key (`ServersAnswer` stays owed) | — |
| 9 | The socket ended before the answer | as rows 1–5 | nothing; the player's next own 1005 reads by key | — |

Rows 3 against 2 when the narrator's close and the writer's fate read race on one view read: I walked both orders and the
order "snapshot's lock, then the close is told, then the read returns" — the close's frames, offered after the snapshot's
version, follow the snapshot in the same answer and set `_closeTold` (W:281-290, 447-463); exactly one 1004 each time.

## What I tried and could not break

**1. Told something false about its bet**
- (a) Missing from `b`, never corrected: every path that sets `_told` to another round goes through `Know` (N:1177-1181,
  1228-1229), so "the book of the round told is whole" holds for this host's own bets in all of BeginAsync / CatchUp / late
  opening / in-time opening / close; a bet told before the narrator tells its round starts the round's book and survives
  `Know(…, [])` (N:442-446, 1251-1254). The book of a newer round is thrown away only by `Know` of an OLDER round, which
  needs a bet taken in R+1 before this narrator told R+1: an honest client learns R+1's `sid` from this narrator only; a
  client told by the other colour bets through the other colour. A client that guesses `sid + 1` can do it to itself.
  What remains is documented: another colour's bets, and row 2 above.
- (b) A bet not taken in `b`: book entries come from a receipt (BW:354-355, 438) or a read; N:471 keeps a late answer of
  round R out of R+1.
- (c) Frame 1000 on the next round: the socket's display changes only by frames of this socket, all behind the bet in the
  work loop; a 1005 or LogIn the client sends meanwhile queues behind it too. Other tabs never get the 1000.
- (d) Twice: `_closeTold` is written by the two ways a zone learns a close (W:327-333, 447-463) and read under the same
  lock; both run on the zone's work loop; a snapshot that carries a 1004 is always handed to the send queue or the socket
  ends. Never: N2C-1, and N2C-2's reverse.
- (e) Another player's or another round's amounts: `own` is keyed by `watcher.PlayerId` for `told.Round.Id`, both taken
  under one lock (N:293-311); the 1004 is built only when that `told` is Closed (N:329); `ForBettors` is keyed by
  (player, codec) and looked up by the watcher's own pair (N:1208); a watcher's player is fixed and watchers die with the
  session (SS:709).

**2. The sealed book** RS:324 locks the round FOR NO KEY UPDATE; a batch holds it FOR SHARE from RS:766 to its COMMIT; the
bets are read by a new statement after the lock (RS:339-341); every player with a bet gets an outcome or the close throws
(RS:376-380); a batch that starts later waits and reads the round closed. So a `Taken` after the close's read is in that
read, and a `Taken` for a batch the close did not wait for cannot exist. A host that started in mid-round has the round
whole as of its begin plus its own bets; its pushed snapshots are NOT read by key until the close — the contract's
accepted limit, which NC-2 widened from "the round green starts in" to "every round in which both colours take bets".

**3. Lateness** Frames and a snapshot of the same change: a snapshot at version V drops what waits up to V, later offers of V
are refused (W:106, 175). Neither: only the old "work queue full at the close, no narration before the settlement" (rn-core's
suspicion, unchanged: W:501-513). A result before the close: `gS:3`, `htr` and the 1004 need a status the view read after the
close's COMMIT; dice do not exist in the database before it. A failed read keeps the old reading, and `Since` then still
estimates the database's "now" correctly; no transition is judged without a fresh read. A 5 s stall with 10,000 zones:
on return the view's read, then one positions read (a close or a late opening) or three to five reads (a catch-up); zones 0
reads each;
by key only the zones whose own 1005 failed meanwhile, and the bets learnt late (at most one batch, 256).

**4. The close's frames** A zone watching before the read: built by pair; joined during the read: `unbuilt` ⇒ snapshot with
its 1004 first; same player, other codec: its own pair; 16 sockets: one array, read only; a non-bettor never matches a
bettor's key. The reference test `!ReferenceEquals(watchers, ownBuiltFor)` is sound because every join or leave drops the
array (N:205, 232).

**5. The one door, `Watching`** Called after an await but inside the work loop's single item: LogOut, LogIn, kick, a 1005 and
the release cannot run meanwhile (SS:353-358, 394-438; `Released` runs after the loops ended). The watcher found is never
disposed (disposed watchers leave `_watches`: SS:830-838, 1022-1027) and always the current session's (SS:709). A zone that
never sent 1005 watches from the answer on — said in the code. The answer spends no 1005 budget; a socket has one bet
waiting at a time, so one late answer per socket per batch whose COMMIT had no answer — nothing a player can cause.

**6. BetWriter's two hunks** `BetTaken` reads a volatile field, takes one lock and writes a dictionary: nothing in it throws
short of out-of-memory; it is unguarded, so a throw would fault the writer's loop with the rest of the batch unanswered
(the host then stops: supervised). The lock is held across `Know` (one dictionary write per position) and the scans of the
zones' array — milliseconds at a close; lock order is narrator → watcher everywhere (N:363-372), never the reverse. No way
back into the writer. `pending.RoundId` is the batch's round (BW:237, 268).

**7. Tests** See N2C-6.

## Notes at the border (the other reviewer's subjects)

- C:173-181 with W:274-279: when the late answer goes "alone" (the zone went stale again while its read by key was in
  flight), a kept notice stays in the watcher, yet `Hand` strikes every notice the zone was ever handed (`Noticed()`). If a
  client 1005 that was queued before that notice's turn then replaces the watcher, the notice is gone and owed no longer.
  Three coincidences; the superset in `Noticed()` is the cause.
- `[1004, 1005]` in one turn, checked against the client: "+gR" and "+(GX − gR)" are one label (`showResultText`,
  TXGV:559-570), set twice within the same instant — a bettor both partly refunded and paid sees only the second. Contract
  §3.2 lists both. The refund still shows in "my bet" (`b.v`) and in the balance.
- `_telling` is a HashSet's enumeration: the same zones are last at every urgent fan-out, so `watch.behind{late}` falls on
  the same players (rn-core NC-2, scenario C) — the new V16 check counts a share, not who.
