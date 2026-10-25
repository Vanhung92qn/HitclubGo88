# Adversarial review - the balances' coalescing reader (`p5/perf-balance-reads`)

Tree `C:\SourceCode-i`. Read only: no build, no test run, no VPS. The branch moved while I read it
(`9ea11db` -> `14886af`, a merge of main); none of the reader's, the generator's or the P4 design's files changed in
that merge. Line numbers are those of `14886af`. Paths are relative to `C:\SourceCode-i`; `Realtime\` is
`backend\src\Platform.GameHost\Realtime\`, `LoadGen\` is `backend\src\Platform.LoadGen\`, `Tests\` is
`backend\tests\Platform.GameHost.Tests\`.

**Bottom line.** No CRITICAL. The rule the reader exists under - an answer is never older than its ask, and is the
asker's own - holds in every interleaving I could construct, and the "never older than what the lobby shows" rule of
P4 is untouched. What the patch changes for the worse is the UNIT OF FAILURE: one ask used to fail alone; now two
lanes carry the whole house (B-1). The second commit (`149944a`) is correct but its gain is shown only in the regime a
herd is not in (B-2). The new V16 check proves "answered, and fast", never "right" (B-3).

One fact of the tree that the brief's scenario has the other way round, and that every reading of "fresh" must
start from: the 1004 is told AT THE CLOSE, with the 1003 (`backend\src\Platform.GameHost\Games\TaiXiu\TaiXiuNarrator.cs:669-711`);
the client reveals 6 s later; the ledger settles 9 s after the close (`...\TaiXiu\RoundDriver.cs:101-104`). So the
310s at the 1004 and at the reveal read the balance BEFORE the settlement, on the old path as on the new; a win
reaches the label by the bus's push at about close + 9 s, or by the 310 at the next 1002. The reader is not the path
that shows a win.

## Findings

### B-1 [HIGH] Two lanes are every lobby's balance: a read that does not come back holds its lane past the budget, and the old path's "one bad connection = one ask" is gone

**Where** (`a2eee6c`)
- `Realtime\CoalescingReader.cs:288` - the lane awaits `_database.BoundedAsync(...)`.
- `Realtime\DatabaseWork.cs:30-35` -> `Realtime\DatabaseGate.cs:31-38` - `BoundedAsync` awaits `gate.RunAsync`, which
  awaits `query(...)` and releases the permit in `finally`: the budget CANCELS the command, it does not end the wait.
  The lane and its permit are held until Npgsql really returns.
- `Realtime\BalanceReader.cs:34` - `ReadsInFlight = 2`; `:15-21` argues "a read that hangs ... holds its lane for the
  whole budget (5 s)". Same sentence in `docs\THIET-KE-P4.md:257`.
- `deploy\compose.yml:23` - the connection string sets no `Keepalive`, no `Cancellation Timeout`: Npgsql ends a
  cancelled command only after its cancel request plus its Cancellation Timeout (this project's own note,
  `docs\soat\p5\r2-driver.md:237-240`; the brief's measured worst case on a connection dead without a reset: 45 s).
- `Realtime\ZoneCommands.cs:232-238` (cmd 310: unanswered, silently), `Realtime\SocketSession.cs:506-561` (LogIn: late
  = transient = backoff and try again, the socket stays open).

**Scenario (10,000 lobbies; c = what Npgsql takes to return after the budget cancels it: 2 s at best, 45 s as measured).**
1. t=0, herd at 1004. Lane A takes ask #1, lane B ask #2 (an idle reader reads the first two alone). Both statements
   go out on pooled connections that died without a reset.
2. t=0..50 ms: 9,998 asks are queued. Nothing reads them: both lanes are inside `:288`.
3. t=5 s: both read budgets fire. Every queued ask's own timer fires too (`CoalescingReader.cs:99`, `:387`): 9,998
   asks end `late`. Every cmd 310 goes unanswered (the label keeps its old number); every LOBBY LogIn that
   reaches its balance in this window waits 5 s, backs off, authenticates again, asks again.
4. t=5 s..5 s+c: the lanes are still held. The herds at the reveal (t=6 s) and at the next 1002 (t=15 s) are lost
   whole as well when c is large. No line is written until a hung read returns (a `late` ask is counted, not logged).
5. t=5 s+c: each lane writes one Warning and takes what waits. If the next two pooled connections are also dead
   (a network event kills the idle pool together), steps 1-5 repeat: ceil(dead/2) rounds if the reader is the only
   reader of that pool at that moment.

**Old path, same event:** the two reads that drew the dead connections hung; the other 22 permits served the
remaining 9,998 asks in about a second. A total outage is the same on both paths; "a few bad connections" is not.

**Second form of the same change:** a read that fails takes with it everyone who asked while it was in flight
(up to 1,000: `BalanceReader.cs:31`). A read that fails fast (reset connection after a PostgreSQL restart, `53300` at
pool growth when both colours are up) carries few asks; one that fails slowly carries a thousand. Before: one ask.

**Why the tests miss it.** `Tests\BalanceReaderTests.cs:245-279` builds exactly this (a `Deaf` ledger on both lanes)
and asserts it as designed: "both lanes stay taken, whatever the budgets say", three asks `late`,
`Assert.Empty(h.Log.Written)` (`:267`). It pins the behaviour instead of guarding against it. No test puts one deaf
read on each lane and asks whether a third ask is served.

**Refuting myself.** (a) Is the permit released at the budget? No: `DatabaseGate.cs:35-38`. (b) Did the old path
also wait for Npgsql? Yes - the SOCKET's work loop was held past 5 s then; the new ask ends at exactly 5 s, which is
better for the asker; the lane inherits the wait. (c) Memory: the queue is unbounded (`CoalescingReader.cs:53`) but a
socket has one ask at a time and a lane passes every dead ask each cycle (`:239-242`, `:273-279`): at most about
sockets x (5 s + c) / 5 s `Ask` objects - 225,000 (some 45 MB) at 25,000 sockets and c = 40 s. Bounded; the doc's
bound ("two budgets or so", `CoalescingReader.cs:25-27`, `THIET-KE-P4.md:277-278`) assumes a read ends at its budget.
(d) LogIn does not close and the server causes no reconnect storm (`SocketSession.cs:534-561`); what the CLIENT does
with a LogIn unanswered for 5 s + c I could not read (no `Client\` in this tree).

**Fix direction.** A lane must not be held past its read's budget: at the budget fail the batch (transient, one line)
and hand the lane back; the cancelled command keeps ITS permit until it returns, so the gate's bound still holds -
with a cap on such abandoned commands (past it the lane waits as today). Cheaper and partial: 4 lanes instead of 2
(an idle lane costs nothing; natural batching is unchanged), and one immediate retry of a read that failed transiently
and fast, on a fresh connection, before failing its asks. Connection-level (`Keepalive`, `Cancellation Timeout`) is the
lead's call: it changes every user of the pool. Correct the sentence at `BalanceReader.cs:17-19` /
`THIET-KE-P4.md:257` either way.

**Confidence.** High on the mechanism (code). Medium on duration and frequency: they depend on how the connection dies.

---

### B-2 [MEDIUM] `149944a`: in a pool flooded by a herd's own frames, the lane's thread runs its askers' continuations BETWEEN the parts - the next statement waits for them. "No worse, no better" is not what the code does

**Where** (`149944a`) `Realtime\CoalescingReader.cs:321-323` (`Task.Run` per 100 asks, awaited by the lane), `:338`
(`TrySetResult` on a source with `RunContinuationsAsynchronously`, `:403`).

**Scenario.** t=0, herd: 10,000 inbound frames, their work-loop wake-ups and the narrator's 10,000 outgoing frames
are in the pool's GLOBAL queue. Lane A's statement of 1,000 returns on worker W.
- W queues 10 part tasks. `Task.Run` from a pool thread goes to W's LOCAL queue. W awaits and returns to its loop.
- A worker takes local work first (LIFO), then global work, and STEALS only when the global queue is empty. During
  the herd it is not: nobody steals the parts.
- W pops part 10: 100 `TrySetResult`. Each asker's continuation is queued `preferLocal` - onto W's local queue, on top.
- W pops those 100 continuations before part 9: 100 sockets' work-loop steps (`TryShow`, encode, enqueue the reply,
  take the next work item). Then part 9, 100 more ... then part 1. Only then does `WhenAll` complete and the lane
  take its next 1,000 asks.
- Before this commit: W told all 1,000 in a row, went STRAIGHT ON to take the next asks and send their statement
  (every await on that path completes synchronously up to the socket read), and ran the continuations while
  PostgreSQL worked.

So in the regime a herd creates, the commit puts about 900 askers' continuations in front of the lane's next
statement. Nobody sees a wrong number; the 2nd to 10th thousand of a herd may wait longer than under `a2eee6c`.
The commit body says of this regime "telling is what it was before: no worse, no better".

**Why the evidence does not show it.** `Tests\BalanceReadBenchmarkTests.cs:145-155`: the askers do nothing after
their answer and nothing else loads the pool, so the pool steals and the parts spread - the opposite regime. The
headline gain ("in the reader p99 42-73 -> 11-48 ms") is `realtime.balance.ask.duration`, which stops at
`TrySetResult` (`:338-341`, see B-4): it measures exactly the step the commit moves earlier, not when a socket has
its answer. End to end the commit reports 78-130 -> 63-100 ms across runs at different machine loads. The premise
(10 us per `TrySetResult` = waking a thread) does not hold when every worker is already awake. The one test of
concurrency (`BalanceReaderTests.cs:473-511`) needs a steal to pass: it proves the idle regime.

**Refuting myself.** Correctness is sound: parts are private arrays (`Chunk`), the dictionary is never written, the
lane awaits every part, a throw fails the batch then the loop (`:258-268`, test `:552-590`); a socket has one ask, so
no order between two asks of a socket is lost; no deadlock (the lane's own thread runs the parts). My claim is the
dispatch ORDER, from how the runtime's pool works (local, then global, then steal; asynchronous continuations and
`Task.Run` queue locally from a worker). I did not run it; the magnitude is unknown.

**Fix direction.** Do not ship it with `a2eee6c` in the first staging run. Measure `a2eee6c` alone in V16 run 3 with
a host-side clock from the 310's dequeue to its reply enqueued (B-4); then A/B this commit under that load. If telling
is still the lane's limit: let the lane take its next asks without waiting for the parts (the answers are already
read; a part's fault completes something the supervision awaits), rather than park the lane behind them.

**Confidence.** Medium (mechanism), low (size).

---

### B-3 [LOW] V16's new check proves "answered, and fast" - never "right"; and for the 1,000 bettors a push stands in for the answer

**Where** (`017e4c9`, standing on the generator as it is)
- `deploy\scripts\load-verdict.py:717-719` - `unanswered == 0`, a p99, a floor of samples. `:663` - the judge is
  given the host's metrics lines and reads nothing of the reader's from them.
- `LoadGen\TaiXiuLoad.cs:208-215` - the generator reads `frame.Cmd` only; ANY cmd 310 frame on the lobby, an answer
  or a push, answers EVERY refresh that waits (`:684-692`), timed from the oldest.
- `LoadGen\LoadRun.cs:408-428` - a balance's VALUE is compared only at a non-bettor's re-login, never on a 310.
  `deploy\compose.yml:26` - every lab player signs up with the same grant.

**Scenario 1 (the value).** A host answers every 310 in 20 ms with a number read before its ask, or with another
lobby's. Every frame is a `cmd 310` in time: the check is green, 0 unanswered. Among the 9,000 non-bettors even a
comparison would not tell: they all hold 10,000,000. Under load, "each ask gets its own, fresh number" rests on the
unit tests and on the benchmark's check of the player id (`Tests\BalanceReadBenchmarkTests.cs:152`).

**Scenario 2 (the bettors).** The refresh the constant's own reasoning is about - after a bet taken, "the client's
gold is stale until the answer comes" (`load-verdict.py:173-176`) - is, for the generator, answered by whichever comes
first: the host's answer, or the push the bet's posting sets off (outbox, bus, `LobbyPush`). A reader that fails or
is slow for these is timed at the push's latency and counted answered: some 4,500 of a round's 34,500 refreshes. For
the player the label is right either way; but there the check measures the bus, not the reader.

**Refuting myself.** I first believed a refresh the host DROPPED hid behind the next herd's answer. It does not, for
the 9,000 non-bettors: their refreshes are 6 s, 9 s and 50 s apart (1004 at the close, the reveal 6 s later
`TaiXiuLoad.cs:73`, the 1002 at close + 15 s), all past the generator's patience of 5 s (`:62`, `:702-712`), so a
dropped one is given up and fails two checks. That holds by ONE second (6 s against 5 s): a shorter reveal delay or a
longer patience would let the reveal's answer absorb a dropped 1004 refresh, silently. The check cannot pass on no
data (`p99 is not None`, `count >= max(100, half of 3 x players x whole rounds)`).

**Fix direction.** In the generator: compare a non-bettor's 310 `As.gold` with the gold of its first login (it
already keeps it, `LoadRun.cs:417-428`), and give the lab players distinct balances so a foreign number shows. In
`judge_v16`, over the hold's lines: `realtime.balance.asks|failed` + `|late` == 0 (the keys exist:
`docs\VAN-HANH.md:1176-1177`) - the host's own count does not depend on the 6 s against 5 s.

**Confidence.** High.

---

### B-4 [LOW] `realtime.balance.ask.duration` is the reader's share, not "the host's share of a cmd 310's latency"; a refresh given up for its budget writes no line anywhere

**Where** (`a2eee6c`, `e90c95c`) `Realtime\CoalescingReader.cs:338-341` - an answered ask is timed when its source
is completed, on the telling thread; `:113-117` - a late one is timed in the asker. `Realtime\RealtimeMetrics.cs:158-164`,
`docs\THIET-KE-P4.md:290-292`, `docs\VAN-HANH.md:1177`, `load-verdict.py:182-183` ("some 50 ms of the bound are the
reader's ... the rest is the socket's way there and back") present it as the host's share.

**What it leaves out.** The 310's wait in its socket's work queue before the handler asks; the pool's queue between
`TrySetResult` and the asker's continuation (10,000 work items at the herd's instant); the encode and the send queue.
If run 3 fails the 250 ms bound with this number at 30 ms, the reading "the rig's tail" is not supported by it: the
host's own thread pool sits in the part it does not measure. And a host whose every refresh waits out its budget
behind slow-but-working lanes writes nothing at Warning: only `asks|late` moves (`ZoneCommands.cs:234-237`).

**Fix direction.** Time the 310 in the session (dequeue to reply enqueued), or record the answered ask in `AskAsync`
after its await; rename the doc's sentence. One throttled Warning for asks given up (`LogThrottle` is there).
**Confidence.** High.

---

### B-5 [LOW] One broken player turns a read of 1,000 into up to 1,000 reads through the gate on one lane

**Where** (`a2eee6c`) `CoalescingReader.cs:292-296`, `:357-373`; `BalanceReader.cs:44`.
**Scenario.** A player with one account of its two logs in during a herd; its ask shares a statement with 999
others. The statement fails; each key is read again alone, each read taking a permit of its own (`:370` -> `:288`).
Gate free: about 1,000 x 0.6 ms = 0.6 s on that lane - that batch's 310s blow the 250 ms bound. Gate saturated (a
colour switch): each single read queues behind the herd; the asks behind time out at 5 s and their LogIns retry.
The broken player gets 1011; if its client reconnects, it repeats at each attempt that meets a herd.
Failure is isolated as before (only that player fails: tests `:341-361`, `:675-706`); latency is not.
Bounded: asks given up are skipped (`:365`), so a lane is gone for 5 s plus one read at most.
**Fix direction.** Bisect instead of one by one (10 reads find one broken key in 1,000), or read the rest in ONE
statement without the key the exception names. **Confidence.** High; the trigger is a broken invariant, hence LOW.

---

### B-6 [LOW] Loose ends that will bite at the merge, and sentences that say more than the code

- **`deploy\scripts\load-self-test.sh:36`, `:199-202`** still expects `v16-no-310` to fail at exactly ONE check; with
  `017e4c9` that run fails two (`tools\test_load_verdict.py:1346`). The commit declares it "for the lead"; as merged
  the self-test is red for a reason of its own. Change both in one merge.
- **`CoalescingReader.cs:134-136` "Never throws"**: the last statement (`:173-176`) is a log line outside any catch.
  Everything else is done by then, so only the container's later disposals are at stake - but by this project's own
  rule (`THIET-KE-P4.md:493-495`) a line that throws is the fault to design for.
- **`BalanceReader.cs:17-19`, `THIET-KE-P4.md:257`** "for the whole budget (5 s)" and **`CoalescingReader.cs:25-27`,
  `THIET-KE-P4.md:277-278`** "two budgets or so": both assume a read returns at its budget (B-1).
- **`149944a`'s body** "no worse, no better" (B-2); **`a2eee6c`'s body** "no real-time margin anywhere":
  `BalanceReaderTests.cs:473-511` blocks pool threads up to 10 s waiting for a steal, and `:426-441` is a race
  repeated 2,000 times (said so in the commit). Bounds of liveness, fair - but CI runs on the production VPS.

## Suspicions (unproven)

- **S-1. The size of B-2.** Whether the parts cost or save time at 10,000 real sockets: only a staging A/B says.
- **S-2. How long a cancelled read holds a lane (B-1's c).** 2 s is Npgsql's default after its cancel request; the
  45 s is the brief's. I found no record of that measurement in this tree, and did not read Npgsql's source.
- **S-3. The client under B-1.** Whether it closes and reconnects when a lobby LogIn is unanswered for 5 s + c (then
  B-1 also feeds an opening storm), and whether it ever repeats an unanswered 310. `Client\` is not in this tree;
  `ZoneCommands.cs:111-114` names only what triggers a 310.
- **S-4. A lane fixes its asks BEFORE it has a permit** (`CoalescingReader.cs:236-246`, then `:288`). At a colour
  switch the gate's FIFO holds some 10,000 authentications; the first two balance asks take both lanes as reads of
  ONE and wait behind all of them. By my arithmetic no worse than the old path (the herd then goes in 10 reads), but
  "the permit first, then what waits" would coalesce better and start the read's budget later. Not measured.
- **S-5. The numbers' tally under ten telling tasks.** `RealtimeMetricsLog`'s `Tally` takes 10,000 samples a herd
  from several threads now; I did not read its locking.

## Checked and found sound

- **Freshness.** An ask is made at `CoalescingReader.cs:89-90` (written to the queue before `AskAsync` first awaits).
  A read fixes its asks at `:236-242`, deduplicates the keys of THAT list only (`:283`), then takes its permit and
  sends (`:288` -> `DatabaseGate.cs:29-33` -> `Platform.Infrastructure\Ledger\PostgresLedger.cs:375-377`). Nothing
  joins after `:242`; nothing a read brought back outlives `:321-323`; key-by-key re-reads are new statements
  (`:357-373`). READ COMMITTED: snapshot at statement start >= send > ask. Two asks of one player, one before and one
  after the read took its keys: the later waits for the next read (test `BalanceReaderTests.cs:104-124`).
- **After a bet.** A bet is answered from its batch's outcome, after the COMMIT
  (`backend\src\Platform.GameHost\Games\TaiXiu\BetWriter.cs:290`); the client's 310 follows that answer, on its lobby
  socket. Ask after commit, statement after ask: the balance shown is after the bet. LogIn: the lobby joins the
  directory BEFORE it asks (`SocketSession.cs:498-506`), as before.
- **After a settlement.** Not a case of the reader's (see the top): the asks at the 1004 and at the reveal come
  before the credit on both paths. An ask made just before the settle's COMMIT and read just after it shows the new
  balance; one read before it and answered after the push is refused by `TryShow` (`LobbyDirectory.cs:160-170`).
- **Never older than what the lobby shows.** The answer carries its positions (`PlayerBalances`, same SQL
  `PostgresLedger.cs:397-405`); cmd 310 still does `TryShow(read)` then replies `Shown` (`ZoneCommands.cs:240-244`);
  LogIn `SocketSession.cs:598`. Line by line against the old path (`git show a2eee6c`): only the source of `read`
  changed.
- **The wrong player's number.** Matched by key, never by position: `BalanceReader.cs:37-38`,
  `CoalescingReader.cs:336`; one row a player (`GROUP BY a.owner_id`). Second guard on both paths:
  `LobbyDirectory.cs:235-241`. A row absent is a failure, never a zero: `CoalescingReader.cs:343-346`,
  `BalanceReader.cs:47`; no path returns `default` (`:113-120`).
- **The timer.** One `ITimer` an ask, disposed by `using` (`:99-111`; counted in test `:127-142`); its callback is
  `TrySetResult` on a source with `RunContinuationsAsynchronously` (`:387`, `:403`): no continuation runs on the
  timer's thread, nothing can throw there. No `CancellationTokenSource` per ask. The session's token is cancelled by
  `CancelAsync` (`SocketConnection.cs:105`, `:428`), never by a timer. THIET-KE-P4 4.5.4 is respected; the reader
  registers no callback on the read's budget.
- **Asks given up.** Dropped at `:273-279` and `:365`; an ask in flight only wastes its key; one ask a socket (work
  loop `SocketSession.cs:353-358`, 310 Foldable `ZoneCommands.cs:200`). 10,000 sockets closing leave 10,000 dead asks
  that the next pass removes without a read (test `:282-299`).
- **Failure isolation.** Only `LedgerInvariantViolationException` re-reads key by key (`BalanceReader.cs:44`,
  `CoalescingReader.cs:292`): an outage is one failed read, not a thousand. The asker gets the read's own exception
  (`:299-303`), so LogIn's transient / other split is unchanged (`SocketSession.cs:534-545`); the line keeps the
  Warning / Error split (`:305-312`). Lines are one a read; under a fast-failing database that is far fewer than one
  an ask.
- **Lifecycle.** Singleton + hosted (`RealtimeEndpoints.cs:46-47`); loops started and supervised in `StartAsync`
  (`:124-128`, `:183-193`); `StopAsync` does nothing (`:131`); disposal: stop, close, await the loops, drain
  (`:150-169`); twice is silent (`:140`); an ask after it throws at once (`:90-94`); a callback that throws is caught
  (`:146-157`). The reader is created at `RealtimeEndpoints.cs:92`, before the hosted services, so it is disposed
  after them and before the gate and the ledger it uses.
- **`SocketServices.Standalone`** is reached only through the 6-argument `SocketSession` constructor
  (`SocketSession.cs:35-38`), used only by tests (`SocketCloseTests.cs:247`, `:277`, `:376`;
  `SocketProtocolTests.cs:1934`). Production: `RealtimeEndpoints.cs:234`.
- **The statement of 1,000.** `kind IN (1,2) AND asset = 1 AND owner_id = ANY($1)` on the unique index
  (kind, owner_id, asset), unprepared (a plan per array), one snapshot - the statement the lobbies' resync already
  runs at this size (`LobbyPush.cs:30`). It reads, it locks nothing a bet waits on.
- **The generator's pace** (`50589f1`). `_betAt` is set before the send's first await (`TaiXiuLoad.cs:366`), read and
  written by the scheduler alone. 1,000 bettors at one bet a second carry the 300 a second of a bunched round. A run
  that under-delivers in the HOLD fails "the bettors bet in every round the hold saw" (`load-verdict.py:694-697`,
  tolerance 2 %, `:160`) and "the host took the bets"; in the ramp it is a note, by design.
- **Mutations sampled** (r01, r04, r09, r12c, r23, r31): each fails its test by construction - r01 at `:121`, r04 at
  `:82`, r09 at `:259` (after 10 s), r12c at `:141`, r23 at `:409`, r31 at `:296`. r20's test is a race (run five times,
  as the commit says).
- **The two changed `SocketProtocolTests`** (`:535`, `:563`): stricter than before (exactly one Warning / one Error),
  and what an operator needs for a failed READ; what they no longer give is in B-4.

## Verdict per commit

| Commit | Verdict |
|---|---|
| `6f50a25` benchmark of the old path | Merge. Opt-in, skipped by default, honest about its machine. A measurement of this process, not proof about a host. |
| `a2eee6c` the reader | Correct on freshness, matching, budgets, lifecycle. Merge once B-1 is decided: fixed (a lane freed at its budget, or more lanes plus one retry), or accepted by the lead in writing with the doc's sentence corrected. |
| `149944a` answers told in parts | Hold (B-2). |
| `50589f1` generator's pace | Merge. |
| `017e4c9` V16's 310 check | Merge, with the self-test's expected set in the same merge (B-6). B-3's two additions are cheap and worth having before run 3: the check then says something about the number, not only about its speed. |
| `e90c95c` docs | Merge after correcting `THIET-KE-P4.md:257`, `:277-278`, `:290-292` (B-1, B-4). The journal entry matches the code and says plainly that nothing was measured on staging. |

**Would I merge `149944a`?** No, not with the first staging run: it is correct as written, but its gain is shown only
where the pool is idle and by an instrument that stops before the socket has its answer, and in the regime a herd
creates it puts the askers' continuations in front of the lane's next statement - measure `a2eee6c` alone first.
