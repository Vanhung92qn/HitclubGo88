# P5.6 review round 4 - the driver's side of the round-3 fixes, D3-1 and the operator's switch (Tai Xiu)

Scope: `git diff main...HEAD` in `C:\SourceCode-h` (branch `p5/review-fixes-r2`, HEAD `3a71a74`, main `de158c6`), my part
only: A = `4449e19` `30c8536` `fcf9eb3` `15d0ec6` `cabfc62` and the comments of `169339f` / `3410f22`; B = `37e249c`;
C = `3a71a74`, driver side; T = the tests of those commits and the two test fixes `6057264` `6f6ea28`.
Read only: nothing built, run, queried or measured; no configuration file opened. While I read, the worktree's HEAD
moved from `3a71a74` to `4abfb31` (a merge of main: P6.4a, the card tables - not mine); `git diff 3a71a74 4abfb31` is
empty for every file cited below, so the line numbers hold for both. Every statement is marked READ (I
read the line) or INFERRED (follows from what I read plus something I did not: Npgsql's internals, PostgreSQL's
protocol, the client).

`Driver` = `backend/src/Platform.GameHost/Games/TaiXiu/RoundDriver.cs`; `Store` =
`backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs`; `Switches` =
`backend/src/Platform.Infrastructure/Games/GameSwitches.cs`; `Pool` =
`backend/src/Platform.Infrastructure/Persistence/DatabaseServiceCollectionExtensions.cs`; tests are under
`backend/tests/Platform.GameHost.Tests/` unless a path says otherwise. T = a round's `closes_at`.

## Verdict

1. The round-3 fixes hold where they were aimed: I could not break the three-way partition of an open round (D3-2), the
   count against the bar (D3-3), the last line (D3-4), the bounded stop (D3-6) or the switch as the driver lives it.
   No CRITICAL, no HIGH. Nothing in the diff moves when a settlement may happen or lets an absent holder close a round.
2. One MEDIUM, in D3-1: the acquisition was given a 2 s command timeout, and the acquisition is not idempotent - asked
   again by the same process it re-stamps `acquired_at`. A hand-over that was APPLIED before the close but answered
   late (a COMMIT that stalls ~4 s, or an answer lost) is turned into "no driver was present" and the round is
   refunded. On main the same switch closes the round late and plays it.
3. Six LOW: the "inside the self-fence" arithmetic and its pin (the keeper lives 2 + 5 = 7 s, not 5), a full stop on a
   slow database that no longer fits its 60 s, a round that can open after `close` was acknowledged, three bounds no
   test pins, the stop's exit still unbounded through two sibling services, and what D3-1 changed beyond its message.

## Findings

| id | severity | one line |
|---|---|---|
| D4-1 | MEDIUM | The acquisition's new 2 s limit + the same-host arm: an acquisition applied before T and given up client-side is re-taken a few seconds later with a NEW `acquired_at` > T => `AbsentAtClose` => a switch refunds a round it used to close late |
| D4-2 | LOW | "5 s, inside the self-fence (6 s)": the keeper's attempt starts a renewal period after the last answer - 2 + 5 = 7 s > 6 s. One dead connection DOES fence the steps for 2-3 s and writes the Warning; the lease's own margin is 1 s. The pin asserts `2 + 3 < 6`, the wrong sum |
| D4-3 | LOW | D3-3's count is 8 turn-periods, not 3 s: with every statement answered in ~1.5 s (inside every budget) a full stop's close + wait + settlement is ~68 s; the round is left closed, unsettled, where main ended it in ~46 s. "17 s at the worst" is true only for instant answers |
| D4-4 | LOW | The switch is read in the opening's snapshot and not locked: a round whose INSERT began before `close` committed opens after `close` was acknowledged. Milliseconds normally; the runbook's "age > 15 s" covers an opening in flight for up to 9 s |
| D4-5 | LOW | Tests that prove less than they say: the switch read's 2 s bound is pinned by nothing (mutation survives); "one reading decides and stamps" is not pinned; "after their own two seconds" is "within thirty" |
| D4-6 | LOW | D3-6 bounded the driver's two waits; in the same fault the process is still held by `TaiXiuNarrator.DisposeAsync` and `BetWriter.DisposeAsync` (unbounded awaits, statements of 33 s): exit 137 is still reachable |
| D4-7 | LOW | D3-1 changed more callers than its message lists: the round VIEW's read (5 s -> 2 s, every host), the outbox's balance read (30 s -> 5 s), the bus listener's connect (15 s -> 3 s), and a pool wait in the lobby REST now ends after 3 s as a bare HTTP 500 |

---

### D4-1 [MEDIUM] An acquisition that was applied and not heard of is asked again - and the second one moves the stamp past the close time

**Where** (`37e249c`)
- `Store:58-69` - `TryAcquireLeaseAsync` now carries `QuickStatement` (2 s). `Store:62`: `acquired_at = clock.at`, always.
  `Store:66`: `... OR l.holder_host = $2 OR ...` - the same-host arm, no condition on the holder id, the round or the
  offer. READ.
- `Driver:689` - the step loop's acquisition: the caller's token only, no budget of its own; `Driver:653-668` - whatever
  it throws is a turn that failed: one line, `AfterFailure` (1 s, `Driver:167`), and the turn is taken again with
  `Lease` still null. READ.
- `Driver:810-827`, `Store:410-422` with `Store:1250` (`held.acquired_at > r.closes_at`) - the freeze of a missed
  close, asked first at every close. READ.
- The commit's own sentence: "The acquisition had no budget before: it now gives up after 2 s and is asked again a
  second later." READ. What "asked again" does to the stamp is not in it.

**The sequence** (a colour switch; the database's COMMITs stall for 4.6 s - a WAL flush that does not return - from
T-3.1 to T+1.5; reads and the execution of statements go on; lease lifetime 10 s, so this is "the database loses a
few seconds", not a lapsed lease).
1. T-7: blue is told to stop; its offer is applied and answered (`Driver:560-575`).
2. T-3.0: green's ask (one a second) runs: the lease is on offer, no open round is past its close ->
   `holder = green, epoch 8, acquired_at = T-3.0, offered = false`. The row is written; its COMMIT waits.
3. T-1.0: green's command timeout (2 s). Npgsql sends its cancel request; a COMMIT in progress is not cancelled.
   T+1.0: the cancellation timeout (2 s) ends, the connection is broken, `TryAcquireLeaseAsync` throws
   (INFERRED - the timings are the commit's own measured "served" row, 4.0-4.1 s). `Driver:653-668`: Warning "could
   not reach the database", wait 1 s.
4. T: the round is due. Blue's renewals wait behind green's uncommitted row and run out of their budget: turns without
   an answer, nothing concluded (correct). Nobody closes.
5. T+1.5: the stall ends; green's first acquisition commits - epoch 8, stamped T-3.0: "present". Blue's next renewal is
   refused: "handed over", last line, gone.
6. T+2.0: green asks again. `holder_host = $2` matches its own row: `epoch 9, acquired_at = T+2.0`.
7. Green reads the round open past its close; `FreezeMissedCloseAsync`: `T+2.0 > T` -> applies. "round #S was still
   open past its close with no driver to close it; frozen to be refunded", then the refund.

On main (`de158c6`) step 3 does not happen: the acquisition has the pool's 30 s, returns at T+1.5 with epoch 8 stamped
T-3.0, `FreezeMissedCloseAsync` refuses, `CloseAsync` applies: closed 1.5 s late, played. READ (the diff: `""");` ->
`""", QuickStatement);`).

The same end without a stall, on main too: the acquisition's answer is lost on the wire. That road is old; the 2 s
limit added a second one, and it lies on the path THIET-KE-P5 4.8/6 promises ("mot lan doi mau khoe manh khong huy van
nao - ke ca khi DB mat vai giay dung luc do"). It is not one of the three ways the document lists for a switch to cost
a round.

**Refuting myself.**
- It needs the acquisition APPLIED and its answer more than ~4 s away (2 s if Npgsql does not hand back an answer that
  arrives inside the cancellation window - not verified), and the close time between the two stamps (a window of 3-5 s
  in a 65 s cycle), inside the one second between blue's offer and green's take. Rare. A statement that merely WAITS
  more than 2 s (a lock, a slow executor) is cancelled before it applies and costs nothing.
- The accepted case D2-S2 ("answers slower than the budget: the game stands") does not cover it: a renewal asked again
  is the same row and the same epoch; an acquisition asked again is a new epoch and a new stamp.
- A real restart of the container is a new holder id; the stamp must move there, and does.

**Why the tests miss it.** No test loses the acquisition's answer (`grep StoreCall.TryAcquireLease`: none of the
scripted tests; the one hook on it, `RoundDriverDrainTests.cs:89`, only watches the ask go by). `BoundedStatementsTests.cs:91` checks
that the acquisition gives up, and (`:105-107`) that nothing was applied - true there, where it waited behind a lock.

**Red test** (scripted clock; the double already has the arm: `ScriptedGame.cs:331-352`).
`DriverStage` with `game.ShowOpen(0.5 s)` and `AnswerLost = call => call == TryAcquireLease`, once: the first ask is
applied and throws; the driver asks again a second later, past the close. Assert: the round ends Closed, no
`FreezeMissedClose` applied. Today: Voiding, then Voided. And on PostgreSQL: holder G takes an offered lease 1 s before
the close; the answer is thrown away; past the close the same host and holder id ask again; assert `CloseAsync` under
the lease returned applies and `FreezeMissedCloseAsync` refuses. Today: the reverse.

**Fix direction.** Make the acquisition idempotent for its own holder: when the row already names this `holder_id` and
has not expired, keep the stamp -
`acquired_at = CASE WHEN l.holder_id = $3 AND l.expires_at > clock.at THEN l.acquired_at ELSE clock.at END`
(the epoch may still move: the process never knew the old one). That closes both roads. Giving the acquisition its
30 s back closes only the new one. **Confidence.** High on the code path; the trigger needs measuring (suspicions 1, 4).

---

### D4-2 [LOW] "Five seconds, inside the self-fence": the keeper's sum has a renewal period in front of it

**Where** (`37e249c`)
- `Driver:19-20` - Lifetime 10 s, Renew 2 s, SelfFence 6 s. `Driver:723-777` - the keeper: sleep `Renew`, then the
  attempt; `_renewedAt` moves only with an answer (`:745`). `Driver:714` - fenced when the last ANSWER is 6 s old;
  `Driver:702-707` - a fenced stepper takes no step. READ.
- The claim, in four places: `Driver:37-39` ("For those five seconds the keeper renews nothing ... inside the
  self-fence (6 s) and the lease's lifetime (10 s)"), `Store:35-37`, `docs/THIET-KE-P5.md:661-663` and `:690-691`,
  and the pin `RoundDriverClockTests.cs:182-191` (`QuickStatement + ConnectTimeout < SelfFence`, whose summary says "a
  keeper stuck in such a renewal is back before its steps would be fenced for it"). READ.

**The sequence** (s = the last renewal answered; the keeper's next renewal draws a connection that died without a reset).
- s+2: the attempt leaves. It returns, failed, at s+7 (new connections swallowed too), s+6 (served), s+5 (refused) -
  the commit's three columns.
- s+6: `SelfFenced` is true. The stepper returns `Recheck` every 100 ms without stepping. In the "served" and
  "swallowed" columns the keeper's own check (`Driver:771-775`) writes the Warning "lease epoch N not renewed for
  00:00:06; this host takes no step until a renewal succeeds" and counts `lapsed`.
- s+8 / s+9: the next attempt (a period later). Answered: "renewed again". The lease expired at s+10: a margin of 2 s
  (served), 1 s (swallowed - where the next attempt cannot connect either, so the margin is moot).

So one dead connection does not lapse the lease (true, with 1-2 s to spare, not 5), but it DOES fence the steps for
2-3 s and says so at Warning: a round whose close falls there is closed that much late. The existing test of the
keeper's clock already shows the shape with a live server (`RoundDriverClockTests.cs:50-53`: asked at 2, 6, 10; fenced
at 8). Two dead connections drawn in a row lapse the lease (s+14) - see suspicion 2.

**Why the tests miss it.** The pin compares the cost of the STATEMENT with the fence; the fence counts from the last
answer. `Renew + QuickStatement + ConnectTimeout` is 7 s.

**Red test.** Scripted, production's timings: the keeper's first renewal `Dead`, ended by the test after 5 s (then
4 s) of the scripted clock; assert no "not renewed for" line and no fenced turn. Red today - which is the point: either
the sentence goes ("fenced for 2-3 s, the lease kept"), or the keeper asks again AT ONCE, once, after an attempt that
got no answer (then 2 + 5 < 10 with room, and the fence still trips at 6), or the fence is reasoned from the 7.
**Confidence.** High.

---

### D4-3 [LOW] The wait for a successor is now eight turn-periods; on a database that answers slowly a full stop no longer ends its round

**Where** (`30c8536`) `Driver:150` (0.4 s a turn at the most), `Driver:1057-1068`, `Driver:591-597`; a waiting turn is a
renewal + a read + 200 ms (`Driver:473-499`). READ.

With every statement taking L (answered, inside its 2 s budget): a turn is 2L + 0.2 s and counts 0.4 s, so "nobody
took" takes 8 x (2L + 0.2): 3.2 s at L = 0.1 s, 17.6 s at 1 s, 25.6 s at 1.5 s, 32 s at 1.9 s. (The commit's own
test, `RoundDriverDrainDecisionTests.cs:121`: 16.8 s with renewals of 1.9 s.) Before: 3 s between the first and a
later answer, whatever the turns cost.

**The sequence** (a full stop, L = 1.5 s for every statement: the keeper still renews, the game still runs).
Stop 7.9 s before T. Turns of 3.2 s until T; the close (the missed-close freeze, then claim, bets, two updates, the
transition, COMMIT) ends near T+12; offer; nine waiting turns: "nobody took" near T+42; the settlement (about twelve
statements) would end near T+60 - 68 s after the stop. The drain's token ends at 60 s, in the middle of it: the ledger
transaction is rolled back, last line Error "the drain ran out of its time", the round stays Closed with its stakes in
escrow until a host starts again. On main the wait was one turn (3.2 s): done ~46 s after the stop.

**Refuting myself.** For a switch the longer count is harmless (the successor takes the lease whenever its ask gets
through; nothing is refunded sooner). "Out of time: the next host goes on" is the documented fallback
(`docs/THIET-KE-P5.md:611-612`). A database at 1.5 s a statement is in distress. LOW - but the document's "17 s at the
worst" (`:606-609`) now holds only where turns cost nothing, and a stop is what an operator does to a database in
distress.

**Why the tests miss it.** Only the renewal is delayed in the one test with `Delays`, and nothing asserts a total.

**Red test.** Scripted: `Delays = _ => 1.5 s`, `ShowOpen(7.9 s)`, a drain with a share of 60 s on the scripted clock;
assert the round is Settled when the drain returns. **Fix direction** (the lead's trade): count a turn by what it
lasted once it is itself slow (the successor's asks are slow by the same factor), or keep the cap and write the real
bound - 5 + 8 x (turn) + 9 - where the 17 s is.

---

### D4-4 [LOW] `close` acknowledged, then a round opens: the opening reads the switch in its own snapshot and holds nothing

**Where** (`3a71a74`) `Store:203-225` - the INSERT's `EXISTS (... game.game_switch ... AND sw.open)` (`:211`), READ
COMMITTED, no row lock; then two more statements and the COMMIT (`:246-260`). `Switches:71-121` - the write:
`FOR UPDATE`, `UPDATE`, COMMIT. READ.

**The sequence.** The driver's INSERT takes its snapshot (switch open). The operator's `game-switch 100 close` commits
and prints `"changed":true`. The driver's transaction inserts the two sides, reads the round back, commits: a round
opened - visible - after the acknowledgement. `docs/THIET-KE-P5.md:939-940` ("no lock is added: the opening either
sees the switch open, or does not") is true of the statement and silent about this.

**Refuting myself.** The window is the opening's own transaction: three round trips, milliseconds. The runbook does
not tell the operator to trust the acknowledgement: it says wait until `game-status` shows the round settled with
`age_seconds` > 15 (`docs/VAN-HANH.md`, section 15). The next opening is asked 6 s after the settlement, so that rule
covers an opening in flight for up to 9 s. Beyond it (COMMITs stalled for more than 9 s exactly then) a round appears
after the operator has concluded the game stands still. The round is then played normally.

**Fix direction.** Either a sentence in 4.14, or the opening takes the switch row `FOR SHARE` in its transaction (the
runtime role has UPDATE on four of its columns, which is enough for a row lock): then `close` waits for an opening in
flight and no opening can follow it. **Confidence.** High on the reading.

---

### D4-5 [LOW] Three places where a test proves less than its name

1. **The switch read's bound.** `Switches:60` (`ReadAsync`, `Quick` = 2 s) is the third statement of a paused driver's
   turn, and `Switches:142` the status read. `BoundedStatementsTests.cs:87-94` (Platform.Ledger.Tests/Operations)
   lists five statements; no test touches these two (`grep GameSwitchStore backend/tests`: the switch's own tests and
   the reconciler's, none with a pool that cannot give up). Surviving mutation: `dataSource.CreateCommand(sql)` without
   `Quick` at `Switches:60` - every test green; a paused stepper then waits 33 s on a dead connection where
   `Store:33-40` says "the two reads of a driver's turn" wait 5.
2. **"One reading of the clock decided and stamped"** - `TaiXiuRoundStoreTests.cs:1312-1313`
   (Platform.Ledger.Tests/TaiXiu): `ClosedAt < ClosesAt` for a round frozen 50 s before its close. Surviving mutation:
   `SET closed_at = clock_timestamp()` at `Store:394` with the condition left on `clock.at`. (The two readings differ
   only across the wait for a batch's row lock.)
3. **"Give up after their own two seconds"** - `BoundedStatementsTests.cs:154-159`: each statement must throw within
   `Patience`, 30 s. A statement bounded at 20 s passes. The constant is asserted (`:77`), its use by each statement is
   not. (The author's mutations remove the bound; none lengthens one.)

And the pin of D4-2. Not found: an assertion of these commits that depends on real time. `6057264` and `6f6ea28` fix
the STAGE (it moved its clock while a loop was still working; a budget's timer was taken for a loop asleep); I found
no race of the driver behind either - the driver's loops meet no such condition on a real clock.

---

### D4-6 [LOW] The stop is bounded for the driver; the process is not

**Where** (`15d0ec6`) `Driver:152-158` - "what is left then is a few seconds, for every service of the host";
`Driver:390-406`. And beside it, unchanged: `Platform.GameHost/Games/TaiXiu/TaiXiuNarrator.cs:162-167`
(`await Task.WhenAll(narrating, waking)`), `BetWriter.cs:190-196` (`await loop`): no bound. READ. Their statements keep
the pool's default: 33 s on a connection that died without a reset (the commit's table, "history read"); the token of
`DatabaseWork` cuts nothing there.

**The sequence.** The fault D3-6 was written for, begun late in a stop: the narrator's read (or a bet batch) goes out
on a dead connection a few seconds before the host's stop returns; disposal waits for it up to 33 s; the stop used
more than 57 of its 75 s (a drain that ran its share) -> past Docker's 90 s: exit 137. The driver gives up after 5 s;
the container does not exit sooner for it.

**Refuting myself.** Narrow: the outage must begin within ~33 s of disposal and the stop must already be long. It
costs what D3-6 cost - the exit code. Listed because the fix is told as "the process outlives its 90 s" and that
sentence is still true of two services disposed in the same breath.

---

### D4-7 [LOW] What D3-1 changed that its message does not list

All READ unless marked.
- **The round view.** `ReadLatestRoundAsync` (`Store:121`) is also every host's view, four times a second, on the
  background lane with a budget of 5 s (`TaiXiuRoundView.cs:117`). Its read now ends at 2 s. On a database that
  answers that read in 2-5 s the view used to lag and now stands still: `BettingRound` (`:70-71`) refuses every bet
  quickly, and the narrator, which follows the view, tells nothing. (At that latency the driver's renewals fail too:
  the game stands either way.)
- **The outbox's balance read.** `Platform.Infrastructure/Outbox/LedgerBalancePublisher.cs:40`
  (`ReadPlayerBalancesTouchedByAsync`): 30 s -> 5 s. Not a "read for a screen" at the door; a handler that fails is
  delivered again (INFERRED: the relay's retry, not read).
- **The bus listener.** `Platform.Infrastructure/Cluster/PostgresClusterBus.cs:270-276` clones the pool's string: its
  connect is 3 s now; it reconnects in a loop (`:207-253`).
- **The lobby REST.** `Platform.Api/Lobby/LobbyEndpoints.cs:84`: `AuthenticateAccessTokenAsync` is outside the `try`
  that turns a database failure into HTTP 503 with an envelope (`:93-111`). A wait for a pooled connection that now
  ends at 3 s ends there as a bare HTTP 500. The client shows its generic error for any HTTP status but 200 (INFERRED
  from `docs/HOP-DONG-DANG-NHAP.md:40`; the client is not in this repository), and its refresh loop reads the BODY's
  status 500, which an empty 500 has not (`docs/HOP-DONG-CLIENT-TONG-QUAN.md:46`).
- **The migrator** connects within 3 s and tries a connect once: `LiveMigration.cs:117-128` gives way only on
  55P03/40P01. It fails before anything changed.

---

## What I tried and could not break

**A1 - the partition (D3-2).**
- On one reading: `acquired_at > closes_at` -> the missed-close freeze only (`Store:417`); `acquired_at <= closes_at`
  and `closes_at <= clock` -> the close only (`Store:285-286`); `closes_at > clock` -> the stop's freeze only
  (`Store:396`), and there `acquired_at <= clock < closes_at` holds without being asked. Complete and exclusive; the
  boundary is `<=` against `>`.
- The CTE is one reading (a volatile function is not inlined); the lease's expiry is a later reading, which only
  refuses more.
- A freeze that waits for a batch's row lock applies with its early reading (the row is locked, not changed: no
  re-check): the round is then frozen at a real time past T, stamped before it. One round, one end, every bet
  refunded; the same was true of the stamp before the patch.
- Zombie statements of the same lease (a cancelled close still running on the server): they serialise on the row; the
  loser's re-check sees the status moved. Never both.
- A stop at T exactly; a lease taken after T (the drain's rule 1 freezes it as missed, `Driver:537`); the host's clock
  ahead by 3, 4.9, 5.1, 12 s and behind by 2, 10, 20 s: every case ends closed, refunded-not-due or refunded-missed,
  by the statement that owns it. All three refused (`Driver:970-981`) -> `Recheck`, and the next turn's renewal or
  close says why. I found no state of (lease, round, time) with the database answering in which nobody may act.
- The full stop still ends every round with the database answering promptly; D4-3 is where it stops being so.

**A2 - the count (D3-3).**
- A turn that asks the close and THROWS: caught at `Driver:488-497`, `Unanswered()` starts the count again. Refused:
  counts - and rightly: the ask precedes `WaitedOut` in the same turn (`Driver:584-591`), so every interval credited
  ended before an instant at which the database said "not due", i.e. before the bar began.
- The guard resets the count every turn (`Driver:528`); after a close here it restarts; a successor taking the lease
  between this turn's renewal and its count is a false "nobody took" followed, one turn later, by "handed over" (old).
- Count complete while the successor is barred: only with the HOST's clock more than 5 s BEHIND the database's (the
  check is `now >= overdue.ClosesAt` on the host's clock, `Driver:584`): the count runs from database-T to host-T-5.
  Then `EndRoundAsync` closes (the database holds it due), the successor takes the lease during the settlement's
  wait: a false Warning, the right round. Host and database share a kernel clock today.
- A database that never lets the count complete (one failed statement in every ~30): at a switch the successor still
  takes the offered lease; at a full stop the round is closed at its time by rule 1 and left Closed at 60 s with the
  Error line. The old count restarted on a failed turn too: only the slow case (D4-3) is new.

**A3 - the last line (D3-4).** `ReadStandingAsync` is called once (`Driver:340`), in a `finally`, after every
decision; `GiveUp` (`:360`) nulls a lease the row no longer names and nothing reads `Lease` afterwards but the keeper's
`continue`. The old last line RENEWED; the new one reads: the lease is at most one keeper period shorter at the end of
a failed drain - a successor that must wait for a lapse waits up to 2 s less. A failed read after a refused renewal:
Warning, nothing else differs. Columns 0-22 match `ReadRound` and the record; one statement, one snapshot.

**A4 - the bounds (D3-6).**
- The drain's token ends while the step loop is still inside a statement: `Driver:302` throws before any turn; the
  last line asks nothing; `:313` cancels the keeper. Lease: as last renewed (10 s at the most), on offer only if an
  offer was applied earlier. Round: untouched by the drain.
- In flight at exit: a COMMIT already sent is never cut (`Store:260`, `:368`; the ledger's) - it lands or not, and the
  next holder reads the status or finds the key. A statement cancelled whose cancel arrives late is rolled back with
  its transaction, except the autocommit ones (the two freezes, renew, offer, the settlement of a round without
  bets, `Store:486-491`): each is fenced by status and lease and leaves a state the next holder handles. A renewal
  that lands after the host gave up keeps a lease nobody drives for up to 10 s (old; the document's third way).
- A loop left behind: its statement ends by throwing; the loop's next line is a `Task.Delay` on a cancelled token.
  With D3-1 the longest statement is 33 s, so the drain's bound cannot fire for the step loop alone any more; the
  disposal's 5 s can.
- Tokens used after their source is disposed (`Driver:403-404`; the drain's, `SocketDrain.cs:119-120`) were cancelled
  first: they read as cancelled and register nothing.

**A5 / C - the switch as the driver lives it.**
- The rule is in one statement only (`Store:211`); close, freezes, settlement and void do not read the switch: a live
  round is finished normally whatever its state when the switch is closed.
- Closed for hours: the keeper is independent of the stepper (`Driver:723`); the stepper returns `PausedPoll`, capped
  by `Renew` (`:710`). A paused game writes nothing but its renewals (a refused INSERT ... SELECT inserts no row).
- Cost: a read, BEGIN + INSERT, ROLLBACK, a read - four round trips a second, one connection at a time, AROUND the
  gate (the driver never uses `DatabaseWork`), from the 14 connections the gate leaves the pool (40 - 24 - 2).
- A switch of colours while paused: blue's drain reads a settled round, offers; green takes within its second
  (`NoCloseOverdue` looks at open rounds only), is refused its opening, says "paused" once (its own `_paused`), waits.
  Blue: "handed over", "round #S was Settled and goes on there". No void, no error. With no successor:
  `EndRoundAsync` returns null at once. A full restart while paused: the same-host arm, then "paused".
- Reopened: one round - only the holder opens (`HeldBy`), the statement refuses a live or paying round, the index
  stands behind; a draining driver never opens.
- No row: Error once per process (`:926-929`), then one ask a second for good and nothing more said; the idle check is
  silent by its own comment; `game-switch` refuses to create the row. Only a migration ends it. I found no way for
  the runtime role to remove game 100's row (no DELETE). A missing TABLE is loud: the INSERT throws every turn.
- "Goes on" can be said by a driver that said "paused" under a lease it has since lost and regained, for a round
  opened hours after the switch: a stale Information, nothing else.

**A6.** Both callers of the settlement still pass `SettleDelay` (`Driver:861`, `:1001`); `Store:479` unchanged. The
stop's freeze stamps `closed_at` earlier than before by a lock wait at most; a void has no delay. `PresentAtClose` is
untouched. D4-1 is the opposite error (a present holder made absent).

**B1 - Timeout=3 for every pool.**
- Pools (READ `docs/THIET-KE-P4.md:776-779`, `Pool:26-36`; I did not open the deployed strings): api 40, worker 40,
  game host 40 each + the bus listener outside the pool, migrator one connection at a time.
- Game host: every query a socket causes passes the gate (24 + 2, `DatabaseGate.cs:13-16`; callers: the admission,
  `RealtimeEndpoints.cs:175`, LogIn, `SocketSession.cs:488-492`, the readers, the narrator, the view, the sweep, the queries, chat). Around it: the
  driver (stepper or drain, and the keeper), the bet writer's loop, the bus sender, the health check. Under 40: the
  pool cannot run dry by reading. Gated work fails at 3 s of pool wait instead of 5 s of budget - the same transient.
- Money paths that meet a connect or pool wait of 3-15 s now fail where they waited, all as "known not applied": a
  bet batch (`PostgresLedger.cs:556` inside `WithRetryAsync` -> `LedgerUnavailableException`, `:505-509`; the
  escrow's `EnsureAccountAsync`, `:309`, throws the raw transient, which `BetWriter.cs:413` passes and `:422` does not
  take for "may be applied"); close, settlement, void (the driver's loops take the turn again); the outbox relay
  (`OutboxRelay.cs:198`, pass failed, next poll). None becomes "unknown".
- Api: no door. The 41st concurrent user of the pool waits 3 s, then `/id` answers status 1 "busy" (a toast;
  `IdentityEndpoints.cs:162-177`; no retry, no sign-out) and the lobby REST an HTTP 500 (D4-7). A herd of 10,000
  after a colour switch does not reach the api: sockets come back with the wsToken they hold
  (`docs/THIET-KE-P4.md:92`); the password hash runs outside any connection (`PostgresIdentityService.cs:173`). I
  could not build an outage out of the 3 s from the code.
- The health check opens from the same pool; the probe gives up at 4 s (`HealthProbe.cs`), so 3 s or 15 s read the
  same to Docker.

**B2 - the statements given 2 s / 5 s.**
- Renewal cancelled, applied on the server: the row is extended, `_renewedAt` is not; fenced after 6 s; never "lost"
  (only an ANSWER of zero rows drops a lease, `Driver:751-754`). The reverse cannot be: one row is answered only
  after the implicit COMMIT.
- Offer: `_offerSentEpoch` (D3-4). Reads: a turn without an answer. The switch read: a failed turn, 1 s.
- Acquisition: D4-1.
- The four balance reads have three callers, none inside a posting (`BalanceReader.cs:38`, `DatabaseWork.cs:50`,
  `LedgerBalancePublisher.cs:40`).
- `Pool:50`: `ContainsKey("Timeout")` is the right key - the Npgsql assembly knows no other spelling of the connect
  timeout (strings of 10.0.3: `Timeout`, `Command Timeout`, `Cancellation Timeout`, `Internal Command Timeout`).

**B3 - the numbers.** 2 + 3 = 5, 5 + 3 = 8, 30 + 3 = 33 follow from the code as the mechanism is told; I did not run
the measurement. Its pool has ONE warm connection (`DeadConnectionMeasurements.cs:95-103`): it measures one dead
connection, not a pool of them. Still at the pool's 30 s on the drain's path: `FreezeMissedCloseAsync` (asked first at
every close), every statement and the COMMIT of `CloseAsync`, `FreezeForVoidAsync`, and of a settlement or void
`NotYetDueAsync`, `ReadPositionsAsync`, `FindAccountsAsync`, `EnsureAccountAsync` and the whole posting; on the step
loop also the opening's INSERT. One of them on a dead connection is 33 of the drain's 60 s; two end it.

## Suspicions I could not settle by reading (what to measure on staging)

1. **What Npgsql does with an answer that arrives after the command timeout and inside the cancellation timeout.** If
   it is handed back, D4-1 needs an answer more than 4 s late; if not, 2 s. Measure: an acquisition whose COMMIT is
   held 2.5 s and 4.5 s (a pass-through that delays the server's bytes); read the call's result and the lease row.
2. **A pool of dead connections, not one.** What kills a connection without a reset kills them all. If Npgsql clears
   the pool at the first break (I believe a break on a transient failure marks the host offline and clears it:
   `NpgsqlConnector.Break(reason, markHostAsOfflineOnConnecting)` in its documentation file; not read in source), the
   keeper pays 4-5 s once. If it does not, the keeper draws the next idle one - they are handed out first-in-first-out
   - and two in a row lapse the lease (s+14). Measure: `DeadConnectionMeasurements` with three warm connections, two
   renewals in a row.
3. **The other side of the same behaviour.** If a timed-out statement whose cancel request is not answered in 2 s
   clears the pool, the first 2 s limit to fire on a database that is ALIVE and stalled closes every connection of
   the game host as it comes back, and the door's 26 queries reconnect with 3 s each at the moment the database is
   slowest. The step loop's reads and the acquisition time out by the command timeout now (they have no token
   budget), which may break as a timeout where a cancelled token broke as a cancellation. Measure: `pg_stat_activity`
   backend start times of a game host across a stall of 5 s.
4. **How often a COMMIT of the lease's row takes more than 2 s on the VPS during a deploy** (CI and image work share
   its disk): `log_min_duration_statement` on the three lease statements over a week of deploys. It sizes D4-1 and
   the accepted D2-S2.
5. **What the client shows for a bare HTTP 500 from `/gw/sa/`** (D4-7) - and whether it retries.
6. **Host clock against database clock.** `Driver:584` and `:524` are the host's clock; the bar is the database's.
   Equal today; the day the database moves to another machine the cases under A2 want a look.
7. **The proposed post-deploy probe** (`docs/THIET-KE-P5.md:999-1001`, not in any script yet) requires
   `.switch.open`: a deploy made while the game is paused - the use 4.14 names first - would be reported as failed.
   The other reviewer's part; one line for the lead.

## One line per commit

- `4449e19` (D3-2) - holds. The stamp's "same reading" is not pinned (D4-5, 2).
- `30c8536` (D3-3) - holds for what it was written for; the wait now scales with the turn (D4-3).
- `fcf9eb3` (D3-4) - holds. No decision reads the standing.
- `15d0ec6` (D3-6) - holds for the driver; the exit is not the driver's alone (D4-6).
- `cabfc62` (D3-7) - the double's rule is reached; both new tests pin what was only read before.
- `169339f`, `3410f22` - the sentences I checked against the code are true, except the 17 s (D4-3) and, from
  `37e249c`, "inside the self-fence" (D4-2).
- `37e249c` (D3-1) - the bound is real and the renewal, the offer and the reads are right under it; the acquisition is
  not (D4-1); the arithmetic told is the statement's, not the keeper's (D4-2); wider than said (D4-7).
- `3a71a74` (C-2, driver side) - holds: one condition in one statement, a wait that keeps the lease, two lines. The
  acknowledgement is not a barrier (D4-4); the switch read's bound is unpinned (D4-5, 1).
- `6057264`, `6f6ea28` - the stage's races, not the driver's.
