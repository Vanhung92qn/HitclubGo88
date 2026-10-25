# Adversarial review, round 2 - the coalescing reader after its patches (`p5/perf-balance-reads`, `d20e31f`)

Tree `C:\SourceCode-i`. Read only: nothing edited, built or run. Diff read against `0d21682` as briefed
(`git diff 0d21682...HEAD`); **`main` moved while I read** - it is now `5050ecc`, a merge that contains `d20e31f`, so
`git diff main...HEAD` is empty and what follows is about main as it stands. Line numbers are those of `d20e31f`.
`Realtime\` = `backend\src\Platform.GameHost\Realtime\`, `LoadGen\` = `backend\src\Platform.LoadGen\`,
`Tests\` = `backend\tests\Platform.GameHost.Tests\`. No configuration, connection string or secret was opened: the
pool's size (40) is the figure written in `Realtime\DatabaseGate.cs:5`, `:12`.

Every statement is READ in the code unless marked INFERRED.

## Verdict

1. **No CRITICAL.** The rule the reader exists under holds in every interleaving I could build of the inline wake,
   the halves, the commands left behind and the disposal: an ask is only ever answered by a statement built from a
   batch it was already in, and nothing a statement brought back survives its own telling.
2. **One HIGH, and it is the half of B-1 the patch does not answer:** four connections dead without a reset are still
   every ask's failure - for one budget per four of them - because a lane is handed back at the same 5 s at which the
   asks that waited behind it end. The money path is NOT touched: the two readers hold 12 of the 24 permits at the very
   worst (verified), and bets, settlements and the lease do not go through that door at all.
3. **Four LOW:** V16's "a refresh is RIGHT" cannot see a stale balance; the positions' read has a default
   implementation that nothing pins the host away from; B-4's silence is closed for half its cases; loose sentences
   and one unjudged edge. B-2, B-5, B-6, G-1 and T-9 are answered as their commits say.

## Findings

| Id | Severity | Where | In one line |
|---|---|---|---|
| B2-1 | HIGH (the remainder of B-1; rare on a private network, bounded, told by lines) | `Realtime\CoalescingReader.cs:126`, `:374`, `:441-452`; `Realtime\BalanceReader.cs:40`; `Tests\BalanceReaderTests.cs:310`, `:362`, `:547` | A lane handed back at 5 s meets asks whose own 5 s ended with it: with 4 or more dead connections a herd is lost or 5 s late whole, then one more budget for every 4 more; the old path lost one ask a dead connection. The three tests of "the lane serves what waits" give the waiting ask a second of slack a herd does not have |
| B2-2 | LOW | `deploy\scripts\load-verdict.py:746-749`; `LoadGen\TaiXiuLoad.cs:224-236`; `Tests\LoadGeneratorTests.TaiXiu.cs:437-442` | "RIGHT" compares only lobbies whose balance never changes: a balance read before its ask is the same number and passes; a bettor's is compared with nothing. V16 has no check that can fail for the one invariant that matters |
| B2-3 | LOW | `backend\src\Platform.Infrastructure\Games\TaiXiu\ITaiXiuRoundStore.cs:89-103`; `backend\src\Platform.GameHost\Games\TaiXiu\TaiXiuPositionReader.cs:38-39`; `backend\tests\Platform.Ledger.Tests\TaiXiu\TaiXiuPositionsReadTests.cs:43`, `:85`, `:136`; `Tests\HookedRounds.cs:33` | The store's ONE statement is reached through the interface only as long as two signatures stay identical; every test of it calls the concrete class. A drift falls back, silently and green, to a thousand statements under one permit and one budget |
| B2-4 | LOW | `Realtime\CoalescingReader.cs:340-351`, `:358-365`, `:407-422` | An ask that ends "late" INSIDE a read that then comes back writes no line: lanes that work in 2.5 to 5 s a read still say nothing while most refreshes go unanswered |
| B2-5 | LOW | `Realtime\BalanceReader.cs:18`; `docs\THIET-KE-P4.md:262`, `:343`; `Realtime\RealtimeMetrics.cs:174-176`; `load-verdict.py:284-291`, `:788`; `Realtime\ZoneCommands.cs:248` | Sentences and edges: "16 always left" is 12 since the positions' reader; "the host's whole share" leaves out both pool hops at the socket's edges; the host's count does not judge the hold's last seconds; one guard no test holds |

---

### B2-1 [HIGH - the remainder of B-1] Four dead connections are still every ask's failure: the lane comes back at the instant its waiting asks end

**Where.**
- `Realtime\CoalescingReader.cs:126` - an ask's own timer: `DatabaseWork.DatabaseBudget` (5 s) from the ask.
- `:374` - a read's lane budget: the same 5 s, from the read's start; `:441-452` - at it the lane leaves the command
  behind and goes on. `:293-310` - only a lane takes asks off the queue.
- `Realtime\BalanceReader.cs:40` - four lanes. (`TaiXiuPositionReader.cs:31` - two.)
- `Tests\BalanceReaderTests.cs:310`, `:362`, `:547` - in each of the three tests where "the lane serves the ask that
  waits", the clock is moved one second BEFORE that ask is made.

**The sequence** (the event of the author's own test comment, `BalanceReaderTests.cs:351-353`: "a network event kills
the pool's idle connections together"; D = connections dead without a reset among the idle ones).
1. t=0, a herd of 10,000 at a 1004. The first four asks each find a lane idle and go alone, at once (`:72`, the
   inline wake): four statements on four pooled connections, all dead. Every lane is now inside `:441`.
2. t=0..50 ms: 9,996 asks are queued. Nothing reads them.
3. t=5 s: the four lane budgets fire (`:443-452`), four commands are left behind, the lanes come back - and the asks
   in the queue are at their own 5 s (`:126`, `:516`): those made before the reads started are already "late"; one
   made x ms after has x ms left. The lanes take what is still alive, a thousand each, oldest first (`:297`).
   - D >= 8: those four statements draw dead connections again. The whole herd is lost; the herd at the reveal
     (t=6 s) waits behind lanes that come back at t=10 s and is read with one second to spare, or lost with the next
     four. No balance is read for about 5 s x floor(D/4), less what the rest of the host draws from the pool meanwhile.
   - 4 <= D < 8: the connections drawn at t=5 s are alive. A batch is answered if its 3 to 6 ms of statement fit in
     the x ms its asks have left: the first thousands are lost, the rest are answered 5.0 s after they asked.
   - D <= 3: one lane a dead connection for 5 s, its batch lost (1 to 1,000 asks); the other lanes serve the herd.
4. Each wave writes its four Warning lines (`:397`); `asks|late` and `|failed` count every ask.

**The old path, same event** (one read an ask, on main's `BoundedStatements`): D asks drew the dead connections and
failed; the other 24 - D permits served the herd. With D = 8: eight asks of ten thousand. Here: ten thousand.
Round 1 named exactly this ("two dead connections failed every cmd 310 ... where one read an ask had lost two asks");
the patch moved the number from two to four and took the driver's 8 s (45 s then) out of each wave. The design text
still reads as if it were gone (`CoalescingReader.cs:29-31`, `docs\THIET-KE-P4.md` section 4.3, the red paragraph).

**Why handing the lane back does not help the herd that met the dead connections.** The lane's budget and the ask's
budget are one constant, and the lane's starts later. So by construction a lane freed by its budget finds no ask
older than its own read still alive. What the hand-back buys is the NEXT arrivals - which is what the tests show.

**Why the tests miss it.** `A_read_that_does_not_come_back_is_left_behind_..._serves_the_asks_that_wait` (`:302`),
`With_a_read_that_does_not_come_back_on_every_lane_an_ask_that_waits_is_still_served_at_their_budget` (`:356`) and
`A_command_left_behind_that_comes_back_makes_room_...` (`:528`) all do `h.Clock.Advance(1 s)` and THEN make the ask
that is served: it has a second left at the hand-back. An ask of the same herd has milliseconds, or none. And
`No_more_commands_are_left_behind_than_the_reader_has_lanes_...` (`:396`) builds two dead waves and asserts the
queued ask's loss as the design ("waits out its budget ... and is never read") - the same move round 1 objected to
in the test this one replaced.

**The red test, in words.** Every lane draws a connection that never answers, and so does each lane's next read;
the test's driver gives a command up 8 s after it started. A herd of 100 asks is made in the same instant as the
first reads; the clock moves to 5 s, then on. Assert: no more asks fail than were in a statement that hung
(8 statements here), and the others are answered within their budget. Today all 100 fail.

**Refuting myself.**
- Does the pool hand the reader dead connections first? When ALL idle ones are dead, whatever its order. When some
  are, it depends on the order Npgsql hands idle connections out in - not read; INFERRED that the 1,400 or so
  statements of a herd (the commit's own count for four lanes) walk through every idle connection.
- How often do connections die without a reset here? The database is on the same private network
  (`DatabaseServiceCollectionExtensions.cs:15`); a process that dies resets its connections, and those fail fast.
  Rare - as it was when round 1 rated the same mechanism. A server that is frozen fails both paths alike.
- Is it worse than before the patch? No: it was two lanes and 5 s + c a wave. It is better than round 1's code and
  worse than the path the reader replaced, for 4 <= D < 24.
- The money path is not in it (the permit count below).

**Fix direction** (the lead's: each one moves a number the door or the pool is reasoned from).
(a) Give a lane's read much less than an ask's budget - a read of 1,000 is 3 to 6 ms, one second is two hundred of
them - and do not fail the asks of a read left behind while they have budget left: they go in the lane's next
statement (sent later: still fresh; the result left behind is dropped as now). A dead connection then costs a
lane-second, not its asks. The cap on commands left behind must grow with it (a command holds its permit 8 s), which
is permits taken from the rest of the door. (b) A command left behind is evidence about the idle pool: drop the idle
connections then - for every user of the pool, so the money path's owner decides. (c) Accept it in writing, and
correct `CoalescingReader.cs:29-31` and section 4.3: it is four connections now, a budget for every four.

**Confidence.** High on the mechanism (three lines of this file). Medium on which connections a herd draws. Low on
frequency.

---

### B2-2 [LOW] V16's "a refresh is RIGHT" cannot see a stale balance - the one thing the reader must never show

**Where.** `LoadGen\TaiXiuLoad.cs:224-236` - a cmd 310's gold is compared with the gold of the first login, for a
player that does not bet; `LoadGen\LoadRun.cs:419-422` - a bettor's gold is given to no comparison.
`deploy\scripts\load-verdict.py:746-749` - `kept >= kept_floor`. `Tests\LoadGeneratorTests.TaiXiu.cs:437-438` - the
test's own words: "a number that is not the player's - another lobby's, or one read before its ask".

**The sequence.** A host answers every cmd 310 from what it read at the player's first ask. The 9,000 lobbies that
do not bet hold the grant from first to last: every refresh is "kept". The 1,000 bettors, whose balance does move,
are compared with nothing. The host's own count says every ask answered, none failed, none late; the p99 is better
than ever. 18 checks, PASS. (In the real host `lobby.TryShow` would hide part of it once a push arrives - which no
check looks at either.) The unit tests catch that mutation; the claim here is about the instrument that gates a
deploy: of "answered", "fast" and "right", the third is still only "not another bettor's number, and not missing".

**Two smaller holes of the same check.** With every player a bettor, `idle` is 0 and `kept_floor` is 0: the
comparison is of nothing and passes (`:746-747`) - not V16's settings, and nothing says so. And "the host answered
every balance" reads the lines stamped inside the hold (`:284-291`, `:788`): a line covers the 5 s BEFORE its stamp,
so a balance failed in the hold's last seconds is in a line after it and is judged by nothing (the generator does
not count a refresh younger than its patience as unanswered either, `LoadGen\LoadRun.cs:173`).

**Why the tests miss it.** They assert the comparison as built: `A_refresh_answered_without_a_gold_..._and_a_
bettors_is_compared_with_nothing` (`:459`) holds the gap as the design.

**The red test, in words.** A server that takes a bet of 10,000 and then answers that bettor's cmd 310 with the
gold of before the bet: the run must end with a problem. (What the generator needs: after a bet taken, the next
cmd 310 of that lobby shows no more than the gold it last showed less the stake, while the round takes bets.)
And a self-test mutation beside `v16-slow-310`: the reader answers from its first read of a player; V16 must fail.

**Confidence.** High.

---

### B2-3 [LOW] The store's one statement is behind a default implementation that nothing pins the host away from

**Where.** `ITaiXiuRoundStore.cs:89-103` - the default: pair by pair, each a `ReadPositionAsync`.
`TaiXiuRoundStore.cs:1343-1358` - the real statement, a public method that implements the member only because its
signature is the interface's, letter for letter. `TaiXiuPositionReader.cs:38-39` - the host's reader binds
`store.ReadPositionsAsync` through the INTERFACE. `TaiXiuPositionsReadTests.cs:43`, `:85`, `:136` - every test of the
statement calls `world.Store`, the concrete class (`TaiXiuWorld.cs:37`).

**The surviving mutation.** Widen the class method's parameter to `IReadOnlyCollection<(long, long)>` (or rename
it). Everything compiles: the class no longer implements the member, the default does. `TaiXiuPositionsReadTests`
stay green (they call the class), `TaiXiuPositionReaderTests` stay green (a delegate, and `ScriptedRounds`),
`The_host_starts_the_reader_...` stays green (`SocketProtocolTests.cs:776-783`: one pair, answered by the default).
In the host, a read of 1,000 pairs becomes 1,000 statements one after the other inside ONE permit and ONE 5 s budget
(`DatabaseWork.cs:30-35`): after a colour switch most snapshots time out, with no line that names the cause.

**Also.** `Tests\HookedRounds.cs:33` ("the real store behind a hook") does not forward the new member: once the
narrator is wired, every test host built over it reads positions by the default - never by production's statement -
and a test cannot hold or fail the read of many pairs.

**The red test, in words.** A `TaiXiuPositionReader` built by its public constructor over a real `TaiXiuRoundStore`
typed as `ITaiXiuRoundStore`, 50 pairs asked before it starts: the database saw ONE statement (count them:
`pg_stat_statements`, or a data source that counts commands). Or make the member abstract and give the five test
stores their three lines.

**The statement itself holds** (answers to question 6 below). Asked by nobody today, hence LOW.

---

### B2-4 [LOW] B-4's silence is closed for the asks no read took - not for those that end inside a read that comes back

**Where.** `CoalescingReader.cs:340-351` - `waitedOut` counts an ask already ended when a lane takes it off the
queue. `:407-422` - a read that comes back tells its asks; one that was already "late" is passed in silence
(`TrySetResult` is false), and a read that succeeded writes nothing.

**The sequence.** The database works, slowly: a statement takes 4 s (or waits 3 s for a permit behind a storm of
logins and reads in one). An ask waits up to 4 s for a lane, then 4 s in its read: every ask that waited more than
1 s in the queue ends "late" at 5 s, inside a read that returns a second or three later, successfully. No read
failed: no line (`:397`, `:401`). No ask was ended before a lane took it: no line (`:361`). Three refreshes in four
go unanswered and the log is empty at Warning - what round 1's B-4 described ("a host whose every refresh waits out
its budget behind slow-but-working lanes writes nothing"); `asks|late` moves, as it did.

**Why the test misses it.** `Asks_that_wait_out_their_budget_in_the_queue_are_told_...` (`:451`) proves its name:
the queue. No test ends an ask inside a read that then succeeds and asks for a line.

**The red test, in words.** Every lane busy; an ask queued; two seconds later one read is released and its lane
takes the ask; the clock moves to the ask's 5 s; the read is released a second later, inside the lane's budget.
Assert a Warning that says one ask went unanswered. Today `h.Log.Written` is empty.

**Fix direction.** Count into the same throttled line the asks a read finds already "late" when it tells them
(`:412` returning false on an ask that completed successfully).

---

### B2-5 [LOW] Sentences that say more than the code, an unjudged edge, a guard no test holds

- **`BalanceReader.cs:18`, `docs\THIET-KE-P4.md:262`: "16 are always left".** Since `15d2f71` the host also starts
  the positions' reader (`TaiXiuServiceCollectionExtensions.cs:26-27`): 12 at the very worst, as
  `TaiXiuPositionReader.cs:18-19` says itself.
- **`RealtimeMetrics.cs:174-176`, `THIET-KE-P4.md:343`: "the host's whole share".** `realtime.refresh.duration` runs
  from `SocketSession.cs:334` (the frame decoded and queued) to the reply queued (`ZoneCommands.cs:247-252`). It
  leaves out the hop BEFORE the stamp - the read loop's own turn on the thread pool while the frame sits in the
  transport (INFERRED: Kestrel schedules a socket's reads through the pool) - and the send loop's turn after it. The
  pong's number does carry its `readAt` to the send (`SocketConnection.cs:315`, `:342`). Both hops go through the
  pool a herd fills: the reading "the rest is the rig's" is not supported by this number alone - B-4's point, one
  level out.
- **The host's count over the hold** leaves out its last seconds (B2-2).
- **`ZoneCommands.cs:248` `if (closing is null)`**: no test has a refresh whose reply could not be queued; without
  the guard the suite is green (the only test of the number is `SocketProtocolTests.cs:792-825`).
- **`CoalescingReader.cs:358-365`**: two lanes that pass late asks in the same instant - the count of the second can
  fall after the first's `Exchange` and is told only if a lane passes another late ask ten seconds later or more.
  The meters count each; the line may tell fewer than went unanswered.

---

## The permit count, worked out

A reader with L lanes (all READ in `CoalescingReader.cs`):
- a lane has ONE read of its own at a time: `:377-378`; the halves of a statement are read one after the other
  (`:499`), each after the statement before it gave its permit back;
- commands left behind: at most L, counted under a lock (`:445-452`), and counted until `BoundedAsync` has RETURNED,
  that is after `DatabaseGate.cs:37` released the permit - the count over-states (a command left behind while still
  waiting at the door holds none);
- so 2 x L at the very worst: L left behind and, past the cap, L lanes each waiting for its own (`:455`).

| | lanes | left behind | permits at worst |
|---|---|---|---|
| balances (`BalanceReader.cs:40`) | 4 | 4 | 8 |
| positions (`TaiXiuPositionReader.cs:31`) | 2 | 2 | 4 |
| both | | | **12 of 24** - the author's number stands |

With the bounded statements (`PostgresLedger.cs:53`, `TaiXiuRoundStore.cs:1326`: 5 s + the pool's 3 s) a command is
back 8 s after it started and a lane leaves one every 5 s: the 12 are reached for the 3 s in every 5 that dead
connections last, and the cap (`:455`) is not.

**What is left, and for whom.** 12 permits at worst (18 with no read hung) for the door's other users: the admission
(`RealtimeEndpoints.cs:179`), a LogIn's two reads (`SocketSession.cs:488`, `:492`), the chat
(`TaiXiuChatCommand.cs:41`), a session's detail and the bet history (`TaiXiuQueries.cs:33`, `:79`), a snapshot's own
position (`TaiXiuNarrator.cs:283`).

**The money path is not behind this door.** The brief's premise does not hold in the code: `BetWriter.cs` and
`RoundDriver.cs` name `DatabaseWork` only for `Describe` and `IsTransient`; a lease renewal goes straight to the
store under its own budget (`RoundDriver.cs:784-800`). A herd of dead reads delays a renewal through the door by
nothing. Through the pool: the door (24) and its background lane (2) bound what sockets take of the 40, before this
branch as after; the readers' commands are inside the 24.

## What I tried and could not break

**1. Freshness after the rewrite.**
- The asker that wakes the lane: its ask is handed to the lane inside `TryWrite` (`:117`), the batch is closed at
  `:297-300`, the statement is built from that batch at `:370-377`. An ask that enqueues while the lane collects is
  either in the batch (statement after it) or left for the next read. One that enqueues after the batch was taken
  and before the send is not in it. Two lanes: an ask is taken off the queue once.
- Nothing a statement brought back outlives `:408-422`. A command left behind is awaited by `:460-467` alone and
  its result dropped; past the cap, the result a lane waited for (`:455`) meets asks already ended by their own
  timers (`TrySetResult` false) and their askers' NEW asks are other objects, in the queue. The disposal's drain
  answers with the stop only (`:218-221`); no path returns `default` as a value (`:140-147`).
- A second cmd 310 sent after a bet while the first is being read is a new ask (the fold is released before the
  handler asks, `SocketSession.cs:626-629`), never folded into the read in flight.
- By halves: a half is a NEW statement, sent after the one that failed, over asks of the ORIGINAL batch only
  (`:488-494`). Each ask is in exactly one half at each level (`:490`); every path of `:368-428` ends every ask of its
  list (answered, failed, or the recursion); odd sizes (`keys.Length / 2`, both halves non-empty from 2 keys up); the
  broken key alone fails its own asks (`:382` is false at one key); two broken keys; a failure gone on the retry; an
  ask given up meanwhile (`:493`); a stop in the middle (not caught at `:380`, ends every ask of the lane's list at
  `:313-320`); a line that throws (`:321-331`). Never twice (`TrySetResult`), never left (and each ask has its own
  timer, `:126`).
- One broken key among 1,000: 21 statements (1 + 2 x 10), one after the other on one lane, each on a permit; k
  broken keys: about 2k x log2(1000/k), 1,999 if every key is broken - and cut at 5 s whatever k, because an ask
  given up is not read again. What breaks a key: `PostgresLedger.cs:432-436` alone - a player with one of its two
  accounts; sign-up opens both in one transaction (`PostgresIdentityService.cs:580-581`). I found no path by which a
  client makes its own key break.

**2. B-1's fix, apart from B2-1.** Permits: above. The late result: dropped. The cap: `:447` under the lock; the
race of a read that returns between the filter and the lock adds and removes it at once (the lock is re-entered by
the same thread). The queue: an ask is removed only when a lane passes it (`:340-351`), so it grows while no lane
passes - at most one ask a socket every 5 s (its work loop asks one at a time; cmd 310 is folded), for as long as the
driver takes: bounded, about sockets x 2 with the 8 s statements. A refused ask tells a cmd 310's client nothing
(`ZoneCommands.cs:236-242`); a LogIn tries again with its backoff and gives up with 1013 after its patience
(`SocketSession.cs:534-561`). The "late" line: one in 10 s (`:58`). An asker's cancellation while its ask is being
read: its continuation runs on the thread that cancelled its own token, the ask stays a dead entry of the lane's
list until the read ends, its timer is disposed (`:126`), the read's token is untouched (test `:233`).

**3. The asker's thread.** What it does for others when it wakes a lane: collect what waits (a few asks - a lane
is idle only while the queue is empty), build one statement, take a permit if one is free, start the command; it
returns at the driver's first real wait. It does NOT tell the answers: the lane goes on where the read completes -
a pool thread - and each answer's continuation is queued, never run on the lane (`:532`
`RunContinuationsAsynchronously`; the timer's callback `:516` likewise): a socket with a full send queue holds
nothing. An exception of the lane's stays in the lane's task, its fault reaches only the asks of its own list
(`:321-331`); an asker's token never reaches a lane. One observation, not a finding: when a read ends WITHOUT a
real wait - it fails at once - the lane stays on the asker's thread and takes the next asks, until the queue is
empty or a read does wait; that asker's own work loop is held inside `TryWrite` meanwhile (INFERRED for the driver:
a write on a connection already reset can fail at once; bounded by the pool's dead connections).

**4. Disposal.** Nothing throws: the stop's callbacks are caught (`:188-199`), the waits suppress (`:205`, `:216`),
the last line is in its own catch (`:227-235`), `BackgroundService.Dispose` cancels a source nobody registered on.
How long: a lane's own read and the commands left behind end with the driver - 8 s after a statement started for
both readers' statements; a second reader's commands started before the first's disposal began, so the two waits
overlap: about 8 s past the host's stop (75 s, `SocketDrain.cs:34`) against the container's 90.

**5. The metric.** The stamp is a field of two structs (`SocketSession.cs:334`, `:1043-1054`;
`ZoneCommands.cs:95-103`): nothing allocated. A frame that waited behind an Ordered one is timed from its own read
(test `SocketProtocolTests.cs:792-825`). Counters absent from the host's lines do not pass (`answered >= floor`,
`load-verdict.py:790`); a run that compared no refresh does not pass (`:747-749`) unless nobody is idle (B2-2).
The self-test's two V16 mutations still fail where expected: a 400 ms delay ends no ask late, a reply removed
leaves the host's count whole.

**6. The positions' reader.** The statement (`TaiXiuRoundStore.cs:1332-1337`) returns a row only for a pair that
has a position - an inner join, each pair once (`DISTINCT`), the table's key is (round_id, player_id)
(`V006_taixiu_rounds.sql:154`), so no pair comes back twice and `found.Add` cannot throw; the reader gives every
key asked an answer (`TaiXiuPositionReader.cs:66`: null where the statement had no row), matched by (round, player),
never by place. A pair asked twice is one key; a round that does not exist is "no bet", as the read of one pair says.
`PositionRecord` is a class: "none" is null, not a zero bet. What that design gives up: a statement that returned
too few rows is indistinguishable from "no bet" - as for the read of one pair it replaces. Idle, a lane holds a
place in the queue's readers and a registration on the stop: no permit, no connection, no timer.

**7. The generator.** `socketsAtEnd` got STRICTER: a socket never logged in is no longer counted, so it is missing
(`LoadRun.cs:782-785`); every decrement has its increment (`:523`, `:544`, `:454`, `:307-311`, `:366`). No check of
the verdict reads the field except a note (`load-verdict.py:815`). The stop: the last measured phase is closed
(`:174`) before the sockets' token is cancelled (`:175`), on every way out of the schedule. T-9's test proves more
than before, not less: a reconnection goes on only when all twenty are inside the connector together, which a limit
of one opening in flight (`:475-478`, before the connector) can never allow - red by its 60 s patience.

**8. The tests.** Mutations I walked by reading (not run): the inline wake off (`:124` red), the cap gone or off by
one (`:396` red), the commands left behind not awaited by the disposal (`:573` red), the second half never read
(`:690` red), a given-up ask read again (`:725` red), the stamp not carried or taken at the frame's turn
(`SocketProtocolTests.cs:822` red), the host's count read over the whole run (`test_load_verdict.py` "judged by
nothing" red). Survivors: B2-3's signature drift; B2-5's guard; and "a lane does not fail the asks of a read it
leaves" - equivalent, their own timers end them microseconds apart. Real time left in the new tests: only as
patience for something that must happen (10 s, 30 s, 60 s), never as a bound on how fast. What the removed tests
rightly held is kept: the ask that waits out its budget behind lanes that cannot serve is asserted at `:410-425`
(transient, counted, timed, never read); the three tests of `149944a` tested code that is gone.

## Round 1's findings, as they stand

| Round 1 | Now |
|---|---|
| B-1 a lane held past its budget | The hold past the budget is gone; "the unit of failure is the house" remains at four dead connections (B2-1) |
| B-2 telling in parts | Reverted, on a measurement in the regime it was argued in. Closed |
| B-3 "answered and fast", never "right" | A foreign bettor's number and a missing one now fail; a stale one does not (B2-2) |
| B-4 the number and the silence | The number is renamed and a new one added, with two hops still outside it (B2-5); the silence is closed for the queue only (B2-4) |
| B-5 a thousand reads for one broken key | 21. Closed |
| B-6 loose ends | The disposal's last line is caught. One new sentence to correct (B2-5) |
| G-1, T-9 | Closed |
