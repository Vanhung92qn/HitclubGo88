# P5.6 review round 3 - the drain of the round driver as rewritten after round 2 (Tai Xiu)

Scope: `097bc0a` `68b4e50` `7b77d09` `ab5ca5f` `ef5f407` (driver side) `92a8a29`, and the two sed mutations of the drain,
read in `C:\SourceCode-h` (branch `p5/review-fixes-r2`, HEAD `a64f366`). Read only: nothing built, run, or queried; no
EXPLAIN, no staging. Every claim below is from reading; where a reading is not enough it is under "Suspicions".

`Driver` = `backend/src/Platform.GameHost/Games/TaiXiu/RoundDriver.cs`; `Store` =
`backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs`; tests are under
`backend/tests/Platform.GameHost.Tests/` unless a path says otherwise. T = a round's `closes_at`.

**Verdict in one paragraph.** I could not break it. With the database answering I found no timing of a colour switch -
stop 6 s, 5 s, 4.9 s, 1 s, 0 s before the close or 1 s after it - in which the round is voided, closed by a holder that
was not present, settled before `closed_at + 9 s`, or left to nobody; and with one fault added at each step the outcomes
are the ones the lead decided (closed late by the driver that was there; refunded only through a lease that EXPIRED).
The new rule in the acquisition is sound in the database: one reading of the clock, safe under a concurrent renewal,
no lock on `game.round`, no wedge longer than a drain's share plus a lease. What I found is smaller than round 2's and
of one family: places where the new drain still decides by something other than a fact the database states - the order
of two calls (D3-2), a span between two answers (D3-3), whether an ANSWER came back rather than what happened (D3-4) -
none of which I could turn into a wrong round with the database healthy. No CRITICAL, no HIGH, no MEDIUM; 7 LOW.

---

## Findings

### D3-2 [LOW] At a full stop, "refund the open round" is kept away from a round that is due only by the order of two calls: the freeze has no condition of its own, and a refused close has three meanings

**Where** (`097bc0a`)
- `Driver:770-782` - `EndRoundAsync`, open round: `CloseOrRefundMissedAsync`, and when it answers false,
  `FreezeForVoidAsync`. The comment at `:751-754` reads the refusal as "the database does not hold it due".
- `Store:328-340` - `FreezeForVoidAsync`: `status = 1` and the lease held. Nothing about the round's close time.
- `Store:231-250`, `:296-316` - `CloseAsync` answers false when the round is not due, AND when the lease is not held
  at its claim, AND when it is no longer held at its last statement ("the lease lapsed while the outcome was being
  written").
- The other two decisions of the same kind are complementary conditions in the statements themselves
  (`Store:1184`/`:1187` present/absent; `Store:1199` for the hand-over). This one is the call order in C#.

**Timeline A (latency inside one turn; full stop, database in distress - statements take seconds).**
1. 02:00:00.0 "nobody took lease epoch 7" (`Driver:453`); round #40 read open, `closes_at` 02:00:05.4 - 5.4 s away,
   outside the guard (`:402`).
2. 02:00:01.5 `FreezeMissedCloseAsync` answers false. 02:00:03.0 the close's claim runs: 2.4 s early -> no row;
   answered false at 02:00:04.5.
3. 02:00:06.0 `FreezeForVoidAsync` runs on the server - 0.6 s AFTER `closes_at`, lease held (the keeper renews) ->
   status 5; refunded. The driver was present at the close time and the database held the round due when it froze it.

**Timeline B (the refusal was the lease).** A close of a large round outlives the lease while the keeper's renewals
answer after their budget (D2-S2's weather); its last statement refuses (`Store:311-315`); a renewal lands; the freeze,
asked next, passes: a due round refunded with its outcome computed and thrown away.

**Refuting myself.** At a full stop an open round 5 s or more from its close IS refunded by design, so the outcome
differs from the design only when the freeze lands past the close time or the refusal was not "not due". With normal
latencies (three statements, a few ms, at least 5 s to the close at `:401`) neither can happen; B needs a renewal to
land between two statements issued back to back. On a switch the same lines run only after "nobody took". So: LOW.
Reported because the drain was rewritten to stop deciding once on something that can go stale (D2-2), and this is the
one decision left of that shape.

**Why the tests miss it.** `ScriptedGame` answers at the instant of the call; mutation d7 pins the ORDER (close asked
first), which is exactly what stands in for the condition.

**Fix direction.** Give the freeze its half of the partition, in the statement: `FreezeForVoidAsync` applies only while
`r.closes_at > clock_timestamp()`. Then for one round and one lease exactly one of three can apply - absent: missed-close
freeze; present and due: close; present and not due: refund at a stop - whatever the order, the latency, or what a refusal
meant; `EndRoundAsync` just asks again (`Recheck`) until one does. **Confidence.** High on the code; trigger rare.

---

### D3-3 [LOW] "Three seconds of turns answered 'still yours'" is the time between two answers, and it goes on running while the successor is not allowed to take the lease

**Where** (`097bc0a`; the bar is `68b4e50`)
- `Driver:445-455` - `UntakenSince` is set once and compared with elapsed time. It is reset only by a turn that THROWS
  (`:376`, `:859-863`). A turn that was answered late is an answer.
- `Driver:402-408` - a turn that waits for the close returns before the wait block and leaves `UntakenSince` running.
- `Driver:426-428` then `:431-454` - after "could not be closed" the lease is offered with the round open, and the
  count starts.
- `Store:55`, `:1199-1200` - while an open round is past its close on the database's clock, nobody can take the offer.

**Three ways "nobody took lease epoch N; ending the round" (`:454`) is said without three seconds in which somebody could have.**
- (a) *Two answers are enough.* A turn is a renewal and a read, each with 2 s of budget: answered at t0 (count starts)
  and at t0+3.8 is "three seconds of answers". Likewise a host that did not run for 3 s (starved of CPU with the rest
  of the machine) says it in its first turn back - the same turn that goes on to the freeze, five round trips later,
  while the successor, starved too, needs one.
- (b) *The database's clock ahead of the host's by d.* Offer at host T-7; from database-T the successor is barred; blue
  waits in the guard until host-T, closes, and its next turn finds 7 s on the count: "nobody took" - the successor was
  barred for the last d of them.
- (c) *After the give-up* (database's clock more than 5 s behind): the offer is made on a round the database will hold
  overdue within seconds. From then the successor is barred, the count runs, "nobody took" 3 s after the offer; only
  then is the close asked again (`:771`) - up to 3 s late (walk below).

**What follows.** In (b) and (c) the round is by then closed or about to be (`EndRoundAsync` asks the close first), the
settlement waits its 9 s, and the successor takes the lease meanwhile: the right outcome behind a false Warning, and
`NoSuccessor` true for the rest of the drain. In (a) a refund by a switch needs a stall of the whole machine for ~2.8 s
or more inside the one second between the offer and the successor's ask, and the old colour then winning five round
trips against one.

**Refuting myself.** A database that stalls and then answers does not do it: the successor's ask was in flight through
the same stall and lands with the first statements served (whichever of blue's renewal and green's take gets the row
first, green ends with the lease: `Store:79-81` leaves `offered`). A stall of blue's process alone does not either:
green takes the lease during it. I also looked for a way to act wrongly on a sticky `NoSuccessor`: the freeze needs the
round open and NOT due at the freeze, the bar needs it overdue - the database's clock does not go back.

**Why the tests miss it.** Every scripted answer is immediate and turns are exactly 200 ms apart;
`Nobody_took_the_lease_is_said_only_after_a_whole_wait_of_answers` (`RoundDriverDrainDecisionTests.cs:91`) holds a lower
bound from the last call that got NO answer.

**Fix direction.** Count the wait in answered turns: add to it, per answered turn, no more than (say) twice
`HandOverPoll`; start it again (`UntakenSince = null`) in a turn that waited for a close, and in one whose read shows an
open round past its close (the successor is barred, the read just said so). **Confidence.** High on the reading; that
(a) can void a round: low.

---

### D3-4 [LOW] What the old colour SAYS about a lease that changed hands follows whether its offer was answered, not what happened - and what the drain counts is never printed

**Where** (`097bc0a` for the last line; `GiveUp` kept from round 1)
- `Driver:433-442` - `_offeredEpoch` is set when the offer's ANSWER arrives; `:464-481` - "handed over" (Information,
  counter `handed-over`) or "was taken by another host" (Warning, counter `lost`) by that field alone.
- `Driver:275-278`, `:904-905` - "lease epoch N is another host's now; round #S was {Status} and goes on there".
- `Driver:262-268` - a last line whose read fails is an Error, also when the turn before established the hand-over.
- `backend/src/Platform.GameHost/Realtime/RealtimeMetricsLog.cs:90-113` - the metrics line is a background service: it
  stops at SIGTERM and writes no last line.

**Timeline 1 - a healthy hand-over that reads like a lease stolen.** 14:00:30.00 blue's offer commits; its answer is lost
(or comes after the 2 s budget: `:433` throws) -> a turn without an answer. 14:00:30.40 green takes the offered lease.
14:00:31.00 blue's turn (or its keeper first): renewal refused -> `_offeredEpoch` is 0 -> **Warning "lease epoch 7 was
taken by another host; this one stops driving"**, counter `lost`; neither `offered` nor `handed-over` counted. The
round is fine.

**Timeline 2 - a round refunded by the deploy that reads like a clean hand-over.** Offer answered at T-7; the database
away from T-6.9 to T+10.5 (longer than the lease: the accepted case D2-S1). T+10.6 green takes the EXPIRED lease,
stamped after T; it freezes #S as missed and refunds it. Blue: renewal refused, `_offeredEpoch` matches ->
**Information "lease epoch 7 handed over to another host"**, then **Information "drain done: lease epoch 7 is another
host's now; round #S was Open and goes on there"**. It does not go on. The Warning is on green ("was still open past its
close with no driver to close it"); the container kept "for its logs" (`deploy/scripts/gamehost.sh:24`) says all went well.

**Timeline 3 - an Error after a hand-over.** Renewal refused (the lease is green's, said), then the last line's read fails
once: Error "drain done, lease epoch 7; how the round was left could not be read ...". The one thing that matters -
whose the lease is - was read.

**And the counters.** Everything a drain counts - `taixiu.lease{offered|handed-over|lost}`, the `close`, `freeze`,
`void`, `settle` it makes itself - is counted after SIGTERM, when no metrics line is written any more.
`docs/THIET-KE-P5.md:711` lists them as numbers one can read; for a drain they never leave the process. (P4's stop order,
not this round's; it is why the labels above are the only trace.)

**Refuting myself.** No script reads these lines or counters (grep over `deploy/scripts`, `tools`, `docs/VAN-HANH.md`:
none); nothing acts on them. LOW - but item 5 of the brief asks for false alarms and missed alarms: 1 and 3 are the
first kind (Warning, Error), 2 the second.

**Why the tests miss it.** `A_lease_taken_between_the_drains_freeze_and_its_refund...` and `A_drain_that_fails_says...`
take the lease with the offer answered; no test loses the offer's answer, none takes an expired lease from a drain that
had offered it.

**Fix direction.** Remember "offer sent" apart from "offer answered" (sent and unanswered -> "taken; it may have been on
offer", Information). In the last line, when the lease is another's and the round is open past its close time by the
round just read, or frozen, say that its new holder can only refund it, at Warning. When the lease is known to be
another's, a failed read is a Warning, not an Error. **Confidence.** High.

---

### D3-5 [LOW] The idle check's grace is anchored on `acquired_at`: silent for good for a host that takes its own lease back more often than once a minute, and not anchored at all where a lease is revived

**Where** (`ab5ca5f`) `backend/src/Platform.Infrastructure/Reconciliation/LedgerReconciler.cs:278-294` (the condition: `:290`).

- (a) Every restart of the same container re-takes the lease through `holder_host = $2` (`Store:55`) and stamps
  `acquired_at`. A host that dies within 60 s of each start without having opened a round is never reported by this
  check again (before: an Error every five minutes whenever the snapshot fell on a live lease), and
  `GameScheduleSql` (`:261-270`) says nothing either: no round is live. The fixer wrote this cost into the commit; what
  it leaves is a state with no line from reconciliation at all. Narrow: the step loop retries inside the process
  (`Driver:503-518`), so the death must come from elsewhere and before the first opening.
- (b) A lease that lapsed and is renewed back to life keeps its old stamp (`Store:79-81`): after an outage longer than
  paying + 60 s, between the first answered renewal and the opening that follows it (one `Recheck`, a read, an insert:
  ~0.1-0.2 s, `Driver:552-557`) the check reports "the game stands still" at Error - the false alarm M2-S3 removed for
  an acquisition. A window of a fifth of a second against a five-minute period.

**Fix direction.** (a) a stamp that the same-host arm does not move ("held by this host since"), or the restarts counted
somewhere an alert reads; (b) nothing worth a column - say it in the comment. **Confidence.** High on the reading.

---

### D3-6 [LOW] Two waits of the driver's stop have no bound: on a connection that died without a reset the process outlives its 90 s

**Where** (measured and documented by `7b77d09`; the waits are older)
- `Driver:219`, `:306-318` - `StopSteppingAsync` is the drain's first line and awaits the step loop with no token: a step
  hung for the fixer's 45 s is 45 of the drain's 60.
- `Driver:289-300`, `:321-332` - `DisposeAsync` -> `StopDrivingAsync` awaits the keeper, whose renewal in flight is not
  ended by its token in that case (`Driver:30-37`).
- `Driver:80-82` and `docs/THIET-KE-P5.md:553-554` say only that `SocketDrain` does not wait for a hung turn. The
  PROCESS does: disposal comes after the host's 75 s.

**Timeline** (nothing sent to the database is answered or reset from t = -1 s: the fixer's measured case; a frozen
database container would be one way there - not tried).
t=0 SIGTERM. The step loop's statement, in flight since -1, returns at t=44: the drain's first turn starts with 16 s of
its share left; its renewal hangs past t=60 (share over, drain left alone). t=60-75 sockets told 1012. t=75 the host's
stop returns and disposal begins: a renewal of the keeper begun just before it returns up to 45 s later, t~120 at the
worst. t=90 Docker kills the container: exit code 137 (`deploy/scripts/load-verdict.py:443-445` "stopped by itself within its grace" would be red).

**What it costs.** Nothing of the game: every socket had its 1012, the round is as the outage left it, the lease lapses.
The exit code, and whatever is disposed after the driver.

**Refuting myself.** With a server that is alive, however slow, both waits end with the cancellation (the fixer's
2.03 s). By the brief's scale a host past its grace is HIGH; here it needs the one kind of outage in which nothing can
be settled anyway, and the kill comes after the drain's work. LOW, and listed because the document's sentence is true
of `SocketDrain` and silent about the exit. I did not reproduce the 45 s.

**Fix direction.** Bound both waits by what is left of the stop (`WaitAsync`), leaving a hung query behind as
`SocketDrain` leaves a participant; or the connection settings the fixer lists at `THIET-KE-P5.md:555-556`.

---

### D3-7 [LOW] The case `68b4e50` exists for - an offer that IS on the row when the close time passes - is played by no test that has a driver in it; the scripted double's copy of the rule is never reached

- `RoundDriverDrainTests.cs:132-179` (`A_deploy_that_meets_an_outage_across_the_close...`): the outage begins in the
  hook's `Before` of blue's first `OfferLease` (`:154`; `HookedRounds.cs:57-61` awaits the hook BEFORE the store call):
  the offer is never applied. Across the close the lease is held and not on offer; green is refused for that. With
  `NoCloseOverdue` removed from the store (68b4e50's mutation a) this test still passes. Its summary - "from its offer
  on the database answers neither colour" - reads as the offered-across-the-close case; it is the other one.
- `ScriptedGame.cs:285-286` (`closeOverdue`): no `AskAs` of the 17 scripted tests meets an offered lease with an open
  round past its close (`RoundDriverDrainDecisionTests.cs:47`, `:75`, `:139`, `:397`, `:452`, `:485`, `:516`: no such
  round; `:137`: nothing on offer; `:422`: expired). Delete the condition from the double: 17 of 17 unchanged, by reading.
- So "offer applied -> both colours silent across the close -> the successor asks first and is barred -> the old colour
  closes late -> the successor takes the lease and settles" is asserted only as two halves, in two projects. By reading
  it holds (`Driver:402-416` with `Offered` already true; `Store:55`).
- No test takes the lease inside the last 5 s from an offer made before them (it happens: D3-8, first bullet).

**Proof sketch** (scripted, no real second): `ShowOpen(7 s)`; `AnswerLost = OfferLease, once`; no answers from then
until `closes_at + 1 s`; back: `Assert.Null(AskAs("host-green"))`; run until the round is Closed;
`Assert.NotNull(AskAs("host-green"))`; assert closed late, no freeze of either kind, and the line D3-4 wants. With
the condition removed from the double the first assertion is red - which is the point of having it there.

---

### D3-8 [LOW] The document, and the driver's own comments, against the code

1. `docs/THIET-KE-P5.md:496-498` ("while a close of its own is still to make it does not offer"), `Driver:68-70` ("never
   inside the last HandOverGuard of betting"), `Driver:388-391`. The code never OFFERS inside the guard; an offer made
   before it stays on the row through it, and the store hands the lease over until `closes_at` itself (`Store:55`,
   `:1200`): stop at T-5.2, a successor a little late, taken at T-0.3 - a hand-over inside the last five seconds.
   Harmless (the taker is stamped at or before T, "present", and closes: `Store:1184`); `THIET-KE-P5.md:757` already
   concedes that such a hand-over voids nothing. But the sentence is not what happens. After the give-up
   (`Driver:426-428`) the lease IS offered with the close undone.
2. `THIET-KE-P5.md:496-497` "closes however late". Not after five seconds of answered refusals (`Driver:420-428`): then
   it offers, and at a full stop refunds. Only line `:511` hints at it.
3. `THIET-KE-P5.md:453-455`: the acquisition as printed has no `acquired_at`, reads the clock three times and shows a
   bare `OR offered`; the statement is `Store:48-57`.
4. `THIET-KE-P5.md:737` (section 6, full stop): "a round already in its last 5 s is closed and settled". It is 8 s
   (`Driver:74-76`; `docs/VAN-HANH.md:967` and `deploy/scripts/load-verdict.py:456-459` say 8).
5. `THIET-KE-P5.md:515-518`, `:736` "a switch voids no round", with the lapsed lease as the one exception written down.
   Two more follow from the code: the successor does not ask within 3 s of answered turns -> the old colour refunds an
   open round 5 s or more from its close (`Driver:445-457`, `:776`); the old colour's drain ends without handing over
   (its 60 s, or a failure that does not pass, `Driver:369`) with the round open -> the lease lapses and, past the
   close, its taker refunds.
6. `THIET-KE-P5.md:519-521`, `Driver:55-57`, `:756-759`: the reason given for never settling early is "the balance a
   settlement pushes to their lobbies". A draining host pushes nothing: its bus stopped at SIGTERM
   (`docs/THIET-KE-P4.md:452`, `:600`; `PostgresClusterBus.cs:152`). What an early settlement would give away is the
   answer to the client's own cmd 310 (`THIET-KE-P5.md:435`) and the push on the OTHER colour - the rule is right, the
   mechanism named is not the one at work. And one consequence is written nowhere: a round the draining host settles
   itself (a full stop in the last 8 s, or one that meets a closed round) is never pushed to its lobbies - the client
   asks at its reveal (6 s), reads the old balance (settled at 9 s), and shows it until its socket is closed and it
   logs in again; at a full stop, after the restart.
7. `THIET-KE-P5.md:522-526` "17 s at the worst": the drain's time does not count `StopSteppingAsync` (D3-6).

---

## Suspicions (unproven)

- **A successor slower than `HandOverWait`** (rounds 1 and 2) stands, unchanged in size: 3 s of answered turns, then an
  open round 5 s or more from its close is refunded with the lease still on offer. I found no new way for a healthy
  successor to miss it: at SIGTERM Kestrel stops listening on the old colour, but its sockets move only after the
  driver's drain, so the new colour is idle while it matters.
- **An acquisition applied but cancelled at SIGTERM** (rounds 1 and 2) stands: `Driver:222` sees no lease, `:539` was
  cancelled after the server applied it; ten seconds with nobody driving. Needs a host without the lease at SIGTERM.
- **The planner.** I expect the `NOT EXISTS` at `Store:1200` to be a plain correlated SubPlan, evaluated only when
  `l.offered` is true (the two arms before it false), on `uq_round_live` (`status = 1` implies its predicate;
  `V006_taixiu_rounds.sql:91`) - one row at most. If it fell back to scanning the game's rounds it would do so only
  while an offer is pending, but in the successor's take. Not EXPLAINed. Every ask now takes ACCESS SHARE on
  `game.round` (it used to touch `game.lease` alone): behind a pending ACCESS EXCLUSIVE there the standby's asks queue
  with the holder's statements.
- **`v6-void`'s "nowhere else".** After the mutated drain refunds the round the lease is not on offer: about 11 s with
  no round until it lapses and the new colour opens one. I read no check of a switch run that this trips
  (`deploy/scripts/load-verdict.py:335-368`, `:522-528`); the commit says the mutation was applied with sed and compiled, not run.
- **A failure that does not pass ends the drain at once** (`Driver:369`), where the step loop asks again every second
  (`:503-518`). A close that throws so past its close time leaves the round to the lease's lapse and its taker's
  refund. I found no such failure a healthy database gives (`Store:290-293` and V009's guards are faults).
- **The keeper dead before the drain** (D-4's scenario, `TaiXiuLoopSupervisionTests.cs:70`): the drain's turns renew
  between its transitions, nothing renews during one; a transition longer than a lifetime is refused at its last
  statement and repeated for the rest of the share.
- **A database that answers in 2-3 s** (D2-S2) under a deploy: every turn's renewal runs out of its budget and lands;
  the lease is kept alive and never offered (the offer comes after the renewal and the read); the drain runs its 60 s,
  the lease then lapses, and past the close the successor refunds: about 70 s of a game standing still, then a refund.
  The document accepts "the drain concludes nothing"; this is where that ends.
- **Wall-clock steps.** `Driver:404`, `:420` assume the host's clock does not go back (a refusal's count could survive
  a second wait for the close); the database's clock stepping forward expires a lease at once (the accepted race).

---

## Checked and found sound

**The loop's state (item 1)**
- A turn without an answer counts for nothing and resets both counts: `Driver:369-378`, `:859-863`; what "passes"
  covers a budget run out, timeouts, Npgsql's transient errors (57P01, 55P03, 57014 included), the ledger's "unknown" and
  "unavailable": `Driver:487-488`, `Realtime/DatabaseWork.cs:19-20`, `Ledger/PostgresLedger.cs:511-513`.
- Every turn asks the lease first, and a refusal is final: `Driver:354-358`; `Store:74-86` with `:1203`; every
  acquisition moves the epoch: `Store:51`.
- `Offered` is true only for a lease on offer: set by an answered offer (`Driver:433-441`); the column is cleared only by
  an acquisition (`Store:52`), which also ends the drain; a renewal leaves it (`Store:79-81`), a revival too. False for
  a lease that is on offer (answer lost): the next answered turn offers again (`Store:96`, idempotent) or finds it taken.
- An open round is frozen by a drain only after: the lease on offer, the wait, and a close refused in the same turn:
  `Driver:445-457`, `:770-782`. A freeze needs the round NOT due, the store's bar needs it overdue: a successor barred
  during the wait and a refund after it cannot both be (the database's clock does not go back).
- After the give-up nothing due is refunded: `Driver:771` asks the close first. Walked: database 6 s behind the host
  (stop at host T-3): refused from host-T for 5 s, given up at database T-1, offer; a successor asking within that
  second takes it and closes on time; one asking after is barred, "nobody took" at database T+2, the close then
  applies (2 s late), the successor takes the lease during the settlement's wait. 30 s behind: offered 25 s before the
  database's close, taken, played; at a full stop refunded 22 s before it. 1 s behind: refused for 1 s, closed on the
  database's time, no give-up.
- No spin: every zero wait follows a transition that applied or a state set once (`Driver:415`, `:428`, `:773`, `:779`,
  `:789`, `:806`); every "not done" waits `Recheck` and the next turn's renewal says why.

**Close here, then offer (item 2)** - the table is below.
- At most one close, by a present holder: claim `Store:235-237`, last statement `:300`, complement `:356`.
- A take asked while the holder's close is in progress is refused (the round is open and overdue in every snapshot
  until the COMMIT): `Store:1200`; a take that began before T and commits during the close makes the close's last
  statement refuse, or - committing after it - leaves a round closed once and a successor that settles.
- The lease lapsing under a drain: revived by the turn's renewal (`Driver:354`) unless taken first; then the renewal is
  refused, one line, the last line, done - no loop (`Driver:356-357`, `:256-259`).

**`NoCloseOverdue` (item 3)**
- One reading for the condition, the stamp and the expiry: `Store:49-53` (a CTE with a volatile function, referenced
  five times, is materialised; a re-check after waiting for the row uses the same reading and the same snapshot of
  `game.round`). `<` at `:1200` against `<=` at `:1184`: a take at `closes_at` exactly is "present".
- A round inserted in the same instant: closes a betting time later, cannot be `< clock.at`; and no holder that has
  offered opens one (the only offer is `Driver:433`, after `:219`; `EndRoundAsync` `:762-814` never opens).
- An expired lease is free whatever the round and the offer: `Store:55`, first arm;
  `backend/tests/Platform.Ledger.Tests/TaiXiu/TaiXiuRoundStoreTests.cs:210`. Its taker refunds: `Store:356`.
- The same-container arm is untouched: `Store:55`, second arm; `RoundDriverTests.cs:174`.
- No wedge: an offered lease is renewed only by a draining process (`Driver:354`, `:593`), whose drain ends with its
  token (`:380`) and stops the keeper (`:235-238`). A holder alive that cannot close (the close THROWS each time - a due
  round under a held, present lease is never refused): 60 s of share + up to 10 s of lease + 1 s to the next ask, about
  71 s, then its taker refunds; with a turn hung on a dead connection the keeper lasts until disposal or the kill:
  about 100 s. Before `68b4e50` the same case was a refund within a second.
- No lock in `game.round`: a read in a subquery.

**Never early, when due (item 4)**
- Two callers, both pass `SettleDelay`: `Driver:710`, `:802`; held on the database's clock inside the ledger
  transaction: `Store:418`; the look before it answers only "still closed and not due": `Store:405-408`, `:504-516`.
- The drain asks when its own clock says due (turns of 200 ms, the last one what is left: `Driver:795-799`), then every
  100 ms while the database says "not yet"; bounded by its token.
- Out of time with the round closed: Error (`Driver:266-267`), plus `SocketDrain.cs:161` and `:280`; the next host's
  step loop settles (`Driver:702-717`). Nothing else has stopped: the narrator and the bet writer stop at disposal
  (`TaiXiuNarrator.cs:152`, `BetWriter.cs:144`): a close made by a draining host is told (1004/1003) as usual. The
  balance push is not sent by a draining host at all (D3-8, 6).
- A drain on a host that does not hold the lease: `Driver:222`, at once.

**The last line (item 5)**
- Information only when the DATABASE said the lease is another's (`Driver:256-259`, `:277`) or it is this host's and no
  round is live (`:279-281`); Error when this host's and live (`:285`) or unread (`:267`). With the token ended it asks
  nothing (`:255`). In a healthy switch and a healthy stop: no Warning but "nobody took" at a stop, no Error.

**Supervision and stop order (item 6)**
- Two renewers cannot disagree for long: a refusal is monotonic (the epoch moved); `GiveUp` is one compare-and-swap
  (`Driver:466`); whichever learns second finds no lease (`:354`, `:586`).
- Disposal against a drain left alone: both stops behind flags (`Driver:308`, `:324`); the orphan's token was cancelled
  before its source was disposed (`SocketDrain.cs:119-120`), so it can only be inside a query, and ends on it.

**The idle check (item 7)** - `LedgerReconciler.cs:289-291`: `'-infinity'` passes; a hand-over is a new stamp and a
successor that never opens is reported 60 s later.

**The mutations (item 8)**
- Each pattern matches exactly one line of `Driver` (counted: `:433`, `:457`, `:104`; v5's `:720`).
- `v6-void` (`deploy/scripts/load-self-test.sh:165-168`): the offer taken as made, the row never offered -> green
  refused -> 3 s -> close refused (12 s early) -> freeze -> refund: both named checks red. Deterministic thanks to the
  phase gate (`load-taixiu.sh:50-51`: 15 s before the close): 15 - 3 - 5 leaves 7 s for SIGTERM to arrive; nearer than
  8 s the mutated drain would close and settle, and nothing would be red.
- `v7-open` (`:171-174`): `return null;` compiles in `Task<TimeSpan?>` (no rule makes the then-unused method an error:
  `backend/.editorconfig`); the drain ends with the round open and the Error line; both named checks red whichever
  side of the close the restart falls.
- `settle-early` (`deploy/scripts/taixiu-server-self-test.sh:36`): one line; the step loop (`Driver:703`, `:710`), the
  drain (`:795`, `:802`) and the statement (`Store:418` through the argument) move together.

**The tests (item 9)**
- A scripted test cannot pass over a loop that hangs or spins under the same script: the clock moves only when every
  loop sleeps on it (`DriverStage.cs:106`), with 15 s of patience (`StagedClock.cs:48`). What the double cannot show
  is latency and two real drivers (D3-3, D3-7).
- Removed or changed, each still held: the 9 s upper bound -> `RoundDriverClockTests.cs:68` + the store's
  `A_closed_round_is_settled_as_soon_as...`; the deleted renewal test -> `RoundDriverClockTests.cs:30`, stricter, on a
  token that ends the call (said); "one line instead of the last line" -> weaker by "nothing follows", said; the
  keeper test now arms a line outside every catch (`Driver:621-625`).
- d1-d15, e1-e9 and the store's a-d: each can fail the test it names, by reading (d1 fails the closed-round test on its
  "nobody took" assertion, not on a settlement).

---

## Item 2: the walk, turn by turn

Production timings (renew 2 s, ask 1 s, lease 10 s, guard 5 s, wait 3 s, poll 0.2 s, settlement 9 s); the database
answering; equal clocks. f = the time from blue's offer to green's next ask, 0 to 1 s.

| Blue told to stop | Blue, turn by turn | What green's asks meet | Closes | Settles | Blue's driver done |
|---|---|---|---|---|---|
| T-6 | renewal "mine", read Open 6.0 s -> offer, count starts; then every 0.2 s renewal + read (from T-5, if still its own: waits for T, the offer stays) | before the offer: held, null. At T-6+f: offered, no round past its close -> taken, stamped <= T | green, at T | green, T+9 | at the turn after green's take: refused, "handed over", "another host's now; was Open" (T-5.8 to T-4.8) |
| T-5 (4.99 s on the read), T-4.9, T-1 | no offer. Renewal + read every 0.2 s until T (the last wait is what is left). At T: missed-close refused, close applied. Next turn: Closed -> offer -> count | until the offer: held, not offered, null. After: no open round -> taken (stamped after T: only the settlement is left, `Store:417`) | blue, at T (+ms) | green, closed_at+9 | <= T+1.2 |
| T-0 (the step loop about to close, or closing) | the stepper's close is cancelled (rolled back unless at its COMMIT); turn 1 reads Open past its close -> closes with other dice (or reads Closed); then as above | as above | blue | green | about 1.2 s after its close |
| T+1 (a late close under way) | the same; the work already spent is done again | as above | blue, later by that much | green, closed_at+9 | the same |

At no point: a void, a close by a holder stamped after T, a settlement before closed_at + 9 s, a round with nobody.
Full stop (no green): T-8.1 -> refunded at T-5.1; T-7.9 -> closed at T, settled T+9, done after 16.9 s; closed c
seconds before -> done after max(3, 9-c).

One fault added:

| Fault | Placed | What happens | End |
|---|---|---|---|
| no answers for 2 s | stop T-3; away T-1 to T+1 | two turns fail, counts reset; T+1: "mine" (lease good past T+8), Open past its close -> closed | closed 1 s late by blue; handed over; settled by green |
| 6 s | stop T-3; away T-1 to T+5 | the same | closed 5 s late by blue |
| 6-7 s, the offer already on the row | stop T-7; away T-6.9 to T+0.1 | green's ask: offered, but an open round past its close -> barred. Blue: renewal, read, close | closed late by blue; then taken; settled by green. Before `68b4e50`: taken, refunded |
| 11 s | stop T-3; away T-1 to T+10 | the lease lapsed near T+9. First to land: blue's turn (every 1 s) or keeper (2-4 s) -> revived, blue closes at T+10; or green's ask (every 1 s) -> the expired lease, stamped after T -> missed-close -> refund (accepted). Blue then: refused, one line, last line | no loop either way |
| the renewal answered, the read not | anywhere | the turn counts for nothing; the lease stays alive and, if not yet offered, un-offered; nothing moves until a read answers or the token ends (Error; the round as it is) | - |
| the close committed, its answer lost | stop T-3 | the turn throws; 1 s later the read says Closed -> offer -> hand-over. "closed" is neither logged nor counted | settled by green |
| the offer committed, its answer lost | stop T-20 | green takes within its second; blue 1 s later: refused -> "was taken by another host" (D3-4) | round unaffected |

---

## One line per commit

- `097bc0a` - holds. With the database answering I found no wrong round; with one fault, only the accepted refund. Left
  in it: a refund guarded by call order (D3-2), a wait that is a span and runs while the successor is barred (D3-3),
  labels that follow the offer's answer (D3-4), sentences (D3-8).
- `68b4e50` - sound in the database: one clock reading, safe under a concurrent renewal, expired stays free, the
  same-host arm untouched, no lock in `game.round`, no wedge beyond a drain's share plus a lease. No test composes it
  with a driver (D3-7); the planner's choice not seen.
- `7b77d09` - the tests say what ends a renewal and what does not; every assertion removed is held elsewhere or the loss
  is stated. The measured 45 s also bounds two waits the text does not name (D3-6); the double leaves one rule
  unreached (D3-7).
- `ab5ca5f` - does what it says; the anchor is the acquisition, which a restarting host re-stamps and a revival does not
  (D3-5).
- `ef5f407` (driver side) - sound: a filter, not the fence; an early ask is one read; both callers pass the delay.
- `92a8a29` - true: no host passes zero (`Driver:710`, `:802`).
- `v6-void`, `v7-open`, `settle-early` - one line each, compile, and produce the failure their comment names;
  `v6-void` leans on the 15 s phase gate (7 s of slack).
