# P5.6 review round 1 - round driver, lease, recovery, shutdown (Tai Xiu)

Reviewer scope: `RoundDriver.cs`, `TaiXiuRoundView.cs`, `TaiXiuOptions.cs`, `TaiXiuServiceCollectionExtensions.cs`,
`TaiXiuMetrics.cs`, `TaiXiuLog.cs`, lease/step methods of `TaiXiuRoundStore.cs`, `V006_taixiu_rounds.sql`, `SocketDrain.cs`,
`RealtimeEndpoints.cs`, `Program.cs`, `BetWriter.cs` (stop path), `gamehost.sh`, `compose.yml`, and the tests
(`RoundDriverTests.cs`, `Platform.Ledger.Tests/TaiXiu/*`). Read only; nothing was built, run or modified.

Paths below are relative to `C:\SourceCode\backend\src\` unless they start with `tests\`, `deploy\` or `docs\`.
Short names: `RoundDriver.cs` = `Platform.GameHost\Games\TaiXiu\RoundDriver.cs`; `Store` =
`Platform.Infrastructure\Games\TaiXiu\TaiXiuRoundStore.cs`; `V006` = `Platform.Infrastructure\Persistence\Sql\V006_taixiu_rounds.sql`;
`SocketDrain.cs` = `Platform.GameHost\Realtime\SocketDrain.cs`.

**Verdict in one paragraph.** I found no way to create, lose or double-pay money, no way for two drivers to get a round
wrong, and no round that can never end: the database fence (holder + epoch + expiry on the DB clock, on every
transition), the status compare-and-set, the one-live-round index and the idempotency keys hold at every crash point I
walked. What I did find is on the edges the owner cares about in E7: three ways a round is **voided when it should have
been played, or played when it should have been voided** (all need a database fault or a stall at the wrong second), one
supervision gap that can stop the game silently, and a handful of low-severity items. No CRITICAL, no HIGH; 4 MEDIUM, 4 LOW.

---

## Findings

### D-1 [MEDIUM] One failed query aborts the whole drain: the lease is neither offered nor kept alive, so a deploy can void a round

**Where**
- `RoundDriver.cs:121-155` - `DrainAsync` has no retry and no `finally`: any exception from lines 129, 133 (413/415), 136,
  143 or 154 leaves it at once.
- `RoundDriver.cs:123`, `168-173` - the first thing the drain does is stop BOTH loops for good (`_stopped = 1`): from here
  nothing renews the lease until the hand-over loop at `:143`.
- `SocketDrain.cs:164-169` - the exception is logged ("Drain participant RoundDriver failed; the drain goes on") and that
  is all. `RoundDriver.cs:157-166` (`DisposeAsync`) releases or offers nothing.
- `Store:48-49` - another host can take the lease only when it is expired, offered, or its own.
- Contrast: the same error in normal operation is retried one second later (`RoundDriver.cs:199-214`).

**Scenario (production timings: lifetime 10 s, renew 2 s, acquire 1 s)**
1. 12:00:00.0 round #812 opens, `closes_at` 12:00:50.0. Blue holds the lease. Green is healthy and asks every second
   (refused: not expired, not offered, other host).
2. 12:00:41.0 blue's keep-alive renews: `expires_at` = 12:00:51.0.
3. 12:00:42.5 `gamehost.sh:136` sends SIGTERM to blue. `DrainAsync` stops both loops, then `ReadLatestRoundAsync`
   (`:129`) fails once - any transient: connection reset, 57014, 55P03, pool timeout.
4. `DrainAsync` throws. Lease row: holder blue, `offered = false`, expires 12:00:51.0. Blue lives on for its socket window
   but its driver is stopped and nothing retries.
5. 12:00:50.0 `closes_at` passes. Nobody closes: blue does not drive, green has no lease.
6. 12:00:51-52 green's `TryAcquireLeaseAsync` succeeds (expired). `RecoverAsync` (`RoundDriver.cs:319-321`): open and past
   its close => freeze => void. Every stake refunded, players get the "server incident" notice. **A round voided by a
   blue/green switch**, which E7 says never happens.

The exposed window is every drain whose round closes within the lease's remaining life (8-10 s) plus green's 1 s poll.
Variants:
- **Guard path**: the drain is inside the last 5 s and `CloseAsync` (`:413`) or `ReadRoundAsync` (`:415`) throws. The close
  is by construction inside the gap, so the void is certain, not ~15 %.
- **Full stop** (no other host): one failed renew probe out of ~15 (`:143`, every 200 ms for 3 s) skips `EndRoundAsync`
  (`:153-154`). The open round stays open past its close, a closed round's winners stay unpaid, until some host starts
  again. V7 ("no live round left") is broken with only the generic Error line as a trace.

**Why the tests miss it.** `RoundDriverTests.cs:180-248` drain against a healthy store only. `SocketProtocolTests`
(`FailingParticipant`, `tests\Platform.GameHost.Tests\SocketProtocolTests.cs:2396-2400`) proves the drain "goes on" after
a participant fails - it does not ask what became of the round.

**Proof sketch.** Wrap the store in a decorator that throws `TimeoutException` once from `ReadLatestRoundAsync` after
`Arm()`. Start blue and green, wait for round 1 open, arm, call `blue.DrainAsync` (expect it to throw today). Assert
(a) green holds the lease within ~2 x Acquire, not after blue's lifetime; (b) with `closes_at` placed inside blue's
remaining lifetime, round 1 ends `Settled`. Today (a) fails and (b) ends `Voided`.

**Suggested fix direction.** Treat a transient failure inside the drain as the step loop does: retry until the drain's
token ends. Keep the keep-alive running until the lease is handed over or the round is ended (stop only the step loop
first), so the drain never works on leftover lease time.

**Confidence.** High on the mechanism (read line by line; nothing else offers or renews). The trigger is a database error
in a window of a few statements, so it is rare - hence MEDIUM, although the outcome is the one the owner ruled out.

---

### D-2 [MEDIUM] The self-fence throws away a lease the database still honours, without trying to renew it: a 4-10 s database outage or process stall across the close voids the round, and which outcome you get is a race

**Where**
- `RoundDriver.cs:275-283` - the self-fence check comes BEFORE the renewal attempt and drops `_lease` when the last
  successful renewal is >= 6 s old. Three renew periods are exactly 6 s, so it is "two strikes and out": after two failed
  renewals the third tick drops the lease without a third attempt - even when the database has been healthy again for
  two seconds.
- `Store:49` - the same host re-acquires at once (`holder_host = $2`) under a new epoch, although the old one had up to
  4 s left.
- `RoundDriver.cs:244`, `319-321` - every acquisition runs `RecoverAsync`; an open round past its close is frozen and
  voided. `FreezeForVoidAsync` has no time condition (`Store:286-288`).
- The comment at `RoundDriver.cs:8-11` says the self-fence "only spares it the futile attempts" because "the database
  refuses it anyway". Between 6 s and 10 s that is false: the database would accept.
- Design: `docs\THIET-KE-P5.md:635` (section 6, "DB slow or down": the round stays as it is, the client's clock stands at
  00, and it goes on from the same place when the database returns) and `:443-444` ("there is no time threshold here ... a
  driver holding the lease closes, even late").

**Scenario A - database outage**
1. 20:00:00 round #500 opens, `closes_at` 20:00:50.0. One host (normal operation).
2. 20:00:43.0 last successful renewal; the DB lease is valid until 20:00:53.0.
3. 20:00:43.5-20:00:50.5 PostgreSQL is unreachable for 7 s (restart, `rollout.sh:38` recreating `postgres` after a settings
   change, an I/O stall).
4. 20:00:45.0 and 47.0 renewals fail. 20:00:49.0: 6.0 s since the last success => `_lease = null`, "not renewed in time".
5. 20:00:51.2 next step-loop turn after the database is back: `TryAcquireLeaseAsync` succeeds through `holder_host`,
   `RecoverAsync` sees an open round past its close => freeze => void. All bets refunded.
6. Had the driver kept the lease (valid until :53.0), the same turn would have closed the round 1.2 s late - which is what
   happens when the outage is a little shorter, and what section 6 promises for every outage.

An outage of about 4 s is enough when it swallows two renewal attempts and the step loop's 1 s retries up to the third
tick. A shorter one that swallows two renewals but ends before the step loop's next retry only costs a needless new epoch
(the step loop closes the round late under the old lease first).

**Scenario B - process stall with a healthy database.** The process is frozen for 7 s across `closes_at` (CPU starvation,
a cgroup freeze, a long GC). On wake-up both loops' timers fire together:
- step loop first: `Lease` still set => `CloseAsync` under the old epoch => accepted => the round is played, late;
- keep loop first: 7 s >= 6 s => lease dropped without a renewal attempt => re-acquire => `RecoverAsync` => void.

Same situation, two outcomes, decided by thread scheduling.

**Why the tests miss it.** No test exercises the `Lapsed` or `Lost` branches of `KeepAsync` at all (the only keep-alive
test, `RoundDriverTests.cs:255-268`, slows a settlement on a healthy lease). The self-fence has never been mutated: by
`CLAUDE.md` section 4 it is so far a decoration.

**Proof sketch.** Decorator store that throws on every call for `SelfFence + 0.3 s` (< `Lifetime`), starting so that the
window covers `closes_at`; one driver. Assert the round ends `Settled` (late close, section 6). Today it ends `Voided`.

**Suggested fix direction.** On the self-fence, stop stepping but keep the lease object and keep trying to renew; drop it
only when the database says it is gone (`RenewLeaseAsync` returns false). Then "missed close" means what the design
says: the lease really lapsed. Whether an outage LONGER than the lease should void (table 4.8) or resume (section 6) is
the owner's call - the two sections disagree; the 4-10 s band is wrong under both readings.

**Confidence.** High on the mechanism. Medium on severity: the harm is a refund, not money lost, and E7 accepts voids on
a missed close - but the threshold is undocumented, contradicts section 6, and Scenario B is nondeterministic.

---

### D-3 [MEDIUM] The E7 recovery decision is a one-shot held in memory: if `RecoverAsync` fails once, the round whose close was missed is rolled late and paid instead of voided

**Where**
- `RoundDriver.cs:240-244` - `_lease` is published BEFORE `RecoverAsync` runs, and `RecoverAsync` is called from this one
  place only.
- `RoundDriver.cs:199-214` - an exception from `RecoverAsync` (its read at `:319` or its freeze at `:321`) is logged as a
  failed turn; the loop waits 1 s.
- `RoundDriver.cs:233`, `248`, `344-357` - the next turn finds a lease, skips recovery, and `StepAsync` treats "open and
  past its close" as "close it now". `Store:185-190` accepts: status 1, due, lease held.
- Second trigger: `RoundDriver.cs:130-133` - a drain that finds an open round past its close (`ClosesAt - now` negative,
  so `< HandOverGuard`) closes it too.

**Scenario**
1. 21:10:00 round #900 opens, `closes_at` 21:10:50. 21:10:20 the host dies (OOM kill, VPS reboot).
2. 21:11:05.00 it is back: `TryAcquireLeaseAsync` succeeds (same host), `_lease` is set.
3. 21:11:05.01 `RecoverAsync`'s `ReadLatestRoundAsync` throws once - the database is still settling after the same
   incident (57P03, connection reset, statement timeout).
4. 21:11:06 next turn: lease held => `StepAsync` => open, past close => `CloseAsync` succeeds. Dice are rolled 16 s after
   betting closed, 1003/1004 go out, the round is settled 6.5 s later.
5. E7 / table 4.8 (`docs\THIET-KE-P5.md:438`) says: no driver was there at the close => void, refund, notice. The log
   holds "could not reach the database" then "round #900 closed"; nothing says recovery was skipped.

No money is wrong (bets were frozen at `closes_at` by the DB clock), but the owner's rule is silently not applied - in
exactly the situation (a host coming back from an incident) where a transient error is most likely.

**Why the tests miss it.** `RoundDriverTests.cs:74-96` covers the happy path; the mutation "recovery plays the missed
round late" is the same wrong outcome, reached there by deleting the freeze, not by a failure inside it.

**Proof sketch.** Same set-up as the missed-close test, but the second driver's store throws once from the first
`ReadLatestRoundAsync` after `TryAcquireLeaseAsync` returned a lease. Assert `Voided`, dice null, bettor refunded.
Today: `Settled` with dice.

**Suggested fix direction.** Make the decision survive a retry: do not publish the lease (or keep a "recovered for this
epoch" flag checked at the top of every turn) until recovery has completed. Better, move it into the database: stamp the
lease's acquisition time on the DB clock and let the close statement refuse - and freeze - when the lease was acquired
after `closes_at`. That also removes the host clock from the decision (D-5).

**Confidence.** High on the mechanism; the trigger is rare.

---

### D-4 [MEDIUM] Nothing supervises the driver's two loops (nor the view's, nor the bet writer's): if one ends early the game stops with no log and no metric, and the reconciler can stay green

**Where**
- `RoundDriver.cs:109-110` - the two tasks are stored and only awaited at shutdown (`:175-183`).
- Lines that run outside any catch-all: `RoundDriver.cs:279-280` (keep loop: the "lapsed" log and counter) and `:201-213`
  (step loop: its own catch block).
- A transition that is refused logs nothing and returns `Recheck` = 100 ms (`RoundDriver.cs:357`, `373`, `383`, `394`).
- Same shape: `TaiXiuRoundView.cs:76-116` (log lines inside the catch at `:92-102`), `BetWriter.cs:126-166`.
- Precedent: P4 supervises such loops and fails the host when one ends (`Platform.Infrastructure\Hosting\BackgroundLoops.cs:14-24`,
  `docs\THIET-KE-P4.md:415-420`).
- `Platform.Infrastructure\Reconciliation\LedgerReconciler.cs:161-170` - `GameKeepsItsSchedule` only looks at LIVE rounds
  past their schedule.

**Scenario** (fault injection, as P4.6 rounds 7-10 used: a log or metric line that throws)
- **Keep loop dies** at `:279`: `_lease` was already set to null at `:277`, the step loop re-acquires, nobody renews.
  Ten seconds later every step is refused by the fence. The step loop spins at 10 reads/s forever with `Lease` non-null;
  no log, no metric. With one colour running the game is stopped until someone restarts the container.
- **Step loop dies** in its catch block: the keep loop renews forever. The lease is held by a host that never steps, so
  no other host can ever take it (`Store:48-49`). If it died between rounds (latest round settled) there is no live
  round, and the reconciler reports clean.

**Why the tests miss it.** No test makes a loop end early; the P4 tests for this class cover the bus and the sweep only.

**Proof sketch.** A logger that throws on the "not renewed in time" line plus a store that fails renewals for
`SelfFence`; then let the store recover. Assert that rounds keep completing, or that the host is told (service faulted).
Today the test times out with the driver's log empty after the throw.

**Suggested fix direction.** Supervise the loops as P4 does (first loop to end while not stopping => fail the service =>
host restarts and recovers by table 4.8), and add a "no round opened for N minutes" check to the reconciler or a
last-transition gauge to the metrics line.

**Confidence.** High that the gap exists; the trigger is hypothetical today (the JSON logger does not throw). Reported
because the project's own rule treats this class as real and the consequence is the most serious one in this review.

---

### D-5 [LOW] Settlement, the next opening and the recovery decision run on the host clock with nothing in the database behind them; the design says the database clock decides

**Where**
- `RoundDriver.cs:333`, `360-366` - settle when `host now >= closed_at + 6.5 s`; `Store:321-325` has no time condition
  (the close has one, `Store:188`).
- `RoundDriver.cs:341-342` - next round at `host now >= closed_at + paying`; `Store:129-136` has no time condition.
- `RoundDriver.cs:319` - "missed close" is `host now >= closes_at`, read after an awaited query.
- `docs\THIET-KE-P5.md:718` (R9): "every time decision rests on the DB clock ... if host and DB move to two machines the
  decisions stay right". `:660` (V12): settlement COMMIT >= `settle_at`.
- `tests\Platform.GameHost.Tests\RoundDriverTests.cs:49` asserts `settled_at >= closed_at + 6.0 s`, not 6.5 s.

**Scenario.** Host clock 1 s ahead of the database's (different machines, or a broken time sync): the round settles at
`closed_at + 5.5 s`; the lobby balance moves about half a second before the client finishes its 6 s shake - the result
is revealed early. At the 240 ms skew seen in the test rig (`docs\NHAT-KY.md:355`) the margin of 0.5 s is half spent.

**Why it is LOW.** In production the host and PostgreSQL are containers on one kernel: same clock, no skew. This is
latent, plus a design claim that is not true and a test bound weaker than V12.

**Proof sketch.** Give the driver a `TimeProvider` whose `GetUtcNow` runs 1 s ahead; real database. Assert
`settled_at >= closed_at + 6.5 s`. Today: 5.5 s.

**Suggested fix direction.** Add `closed_at + interval <= clock_timestamp()` to the settle transition (and the paying
time to the open), returning false when not yet due - the pattern the close already uses. Raise the test's bound.

**Confidence.** High.

---

### D-6 [LOW] The drain's last log lines can say the opposite of what happened, and a drain that ended nothing leaves no Error

**Where / scenario**
- `RoundDriver.cs:143-148` - `RenewLeaseAsync` returns false both when the lease was taken and when it merely expired
  (`Store:932-933`). An expiry during a full stop logs "handed over to another host" at Information and returns without
  ending the round.
- `RoundDriver.cs:136`, `153-154` - when `OfferLeaseAsync` returns false (lease already lost) the driver logs "nobody took
  lease epoch N; ending the round before the host exits", then `EndRoundAsync` does nothing: every statement is fenced.
- `RoundDriver.cs:415-418` - the guard's close gives up after 5 s of refusals without a line, and the drain then OFFERS
  the lease with the round still open and past its close - the one thing the guard exists to prevent.
- `RoundDriver.cs:431-447` - `EndRoundAsync` logs only successes; a round left live is silent.

All of these need the lease to be lost mid-drain, so they are rare; but these lines are what an operator reads after a
deploy that voided a round.

**Suggested fix direction.** Tell "taken" from "expired" (read the lease row, or return the reason), and end the drain
with one line stating the round's final status - Error when a live round remains.

**Confidence.** High.

---

### D-7 [LOW] The driver's and keep-alive's queries have no budget of their own: one hung renewal outlasts the self-fence and the lease

**Where**
- `RoundDriver.cs:288` and every store call in the file pass only the stop token. The 5 s budget of `DatabaseWork` is not
  used here.
- `Platform.Infrastructure\Persistence\DatabaseServiceCollectionExtensions.cs:21` + `deploy\compose.yml:23` - Npgsql
  defaults: command timeout 30 s, connect/pool wait 15 s. Role limits: `lock_timeout` 5 s, `statement_timeout` 30 s
  (`V002_ledger_foundation.sql:73-75`).
- `RoundDriver.cs:275` - the self-fence is only evaluated between renewals.

**Scenario.** A renewal sent on a connection that died without a reset waits up to 30 s. During that time the self-fence
(6 s) is never checked, `Lease` stays published long after the DB lease expired at 10 s, and the step loop keeps issuing
steps the fence refuses. Correctness holds (the fence is the real guard); the cost is up to ~20 s of extra standstill
after the database is back, and the documented promise ("stops acting before the lease can lapse", `RoundDriver.cs:8-11`)
is not kept.

**Suggested fix direction.** Bound each renewal (a linked timeout of about one renew period) so the keep loop always
comes back to its own clock.

**Confidence.** Medium (depends on how the connection fails).

---

### D-8 [LOW] Two places where the code does what a project rule or its own comment says it does not

- `Store:162-167` - after the COMMIT of the new round, `OpenAsync` still holds its connection and asks the pool for a
  second one (`EnsureAccountAsync`), then a third (`ReadRoundAsync`). `CLAUDE.md` section 3.3 forbids exactly this shape
  after a commit. Here it cannot deadlock the pool (one caller per host), but a failure there makes `OpenAsync` throw
  for a round that IS open: the turn is logged as failed and the "opened" line and counter (`RoundDriver.cs:397-398`) are
  skipped.
- `BetWriter.cs:111`, `153-165`, `180-198` - at dispose the batch in flight is cancelled through the stop token, not
  awaited. A batch still in its resend loop after an unknown outcome (`:180-185`) is answered busy although its first
  attempt may have committed; one whose COMMIT fails at that moment is logged as "failed" under a comment saying
  "nothing was applied" (`:189-190`). `docs\THIET-KE-P5.md:463` says the writer "stops only after the batch in flight
  has a known outcome". Harmless in practice (the sockets are gone; bets that went in are in the database and will be
  settled), but the comment and the design line are both untrue.

**Confidence.** High.

---

## Suspicions (unproven)

- **A successor slower than 3 s voids (or settles early) on a switch.** `HandOverWait` is 3 s against a production
  `Acquire` of 1 s; two slow or failed polls on green and blue takes the "nobody" path (`RoundDriver.cs:153-154`). All
  hand-over tests run with `Acquire` 200 ms (`RoundDriverTests.cs:23-24`), a 15x margin instead of 3x; no test runs a
  hand-over on production timings. I could not construct a reason for green to miss three polls on a healthy database.
- **The guard path lives on leftover lease time.** It needs `Lifetime - Renew` (8 s) > `HandOverGuard` (5 s) + the
  close's duration; nothing asserts that relation, and the tests' lifetime already had to be raised once
  (`RoundDriverTests.cs:18-22`). Covered by the fix for D-1.
- **A narrator later than 0.5 s reveals the result early.** Settlement is anchored to `closed_at + 6.5 s`; a host whose
  view/narrator needs more than 0.5 s to tell 1003 (the view shares a 2-permit background lane with the sweep, the
  lobby resync and the narrator's own reads - `DatabaseGate.cs:16`, `TaiXiuRoundView.cs:82`) has its clients still
  shaking when the balance moves. Needs the P5.5 lag numbers; belongs to the narrator review.
- **A graceful self-restart is harsher than `kill -9`.** A background service that fails stops the host (P4 choice); the
  drain finds no successor and voids the open round at once, where a crash would have resumed it if back before the
  close. Follows from section 4.8 step 3 as written; worth the owner's eye.
- **A cancelled acquisition can still be applied.** SIGTERM while `TryAcquireLeaseAsync` is in flight
  (`RoundDriver.cs:235`): the UPDATE may commit while the caller gets a cancellation; `_lease` stays null, the drain
  returns at `:124-127`, and the row is held un-offered for 10 s. Needs a free lease at that instant - very narrow.
- **Uniqueness of the host name is assumed, not checked.** `holder_host` is `Environment.MachineName`
  (`RoundDriver.cs:73`) = the container id today (`deploy\compose.yml` sets no `hostname:`). Two live colours with one
  name would steal the lease from each other every few seconds, each time running recovery.
- **Migrations and PostgreSQL recreation run with the game live** (`deploy\scripts\rollout.sh:38`); a long lock on
  `game.round` / `game.lease` or a restart feeds D-2.

---

## Checked and found sound

- **Every transition is fenced** by holder id + epoch + expiry on the DB clock: `Store:925-929`, used by open (`:134`),
  close claim (`:189`) and close write (`:253`), freeze (`:288`), settle/void (`:324`). Proven for a lost lease by
  `tests\Platform.Ledger.Tests\TaiXiu\TaiXiuRoundStoreTests.cs:69-87`.
- **Acquisition is one atomic UPDATE**; two hosts racing on a free lease: the second re-checks the row and gets nothing
  (`Store:45-50`). Renew and offer are conditional on the same row predicate (`Store:70-72`, `:86`, `:932-933`).
- **A stale driver waking up** (GC pause, partition, frozen VM with a jumped clock) cannot act: its statements name an
  epoch or an expiry the database no longer accepts. A statement that passed the fence and commits after a successor
  took over is still one valid, exactly-once transition - I walked close, freeze, settle, void and open for that case.
- **Close is never early**: `closes_at <= clock_timestamp()` (`Store:188`); bets need `clock_timestamp() < closes_at`
  under `FOR SHARE` (`Store:524`).
- **Close and freeze exclude each other**: both require status 1 (`Store:253`, `:288`), the trigger refuses the rest
  (`V006:100-105`); `TaiXiuRaceTests.cs:30` races 1,000 rounds.
- **A round with dice is never voided**: trigger (`V006:100-102`); the driver freezes only open rounds
  (`RoundDriver.cs:319`, `:431`).
- **One live round**: `V006:91` + `ON CONFLICT DO NOTHING` (`Store:135`); the live round is always the newest by `sid`,
  so `ReadLatestRoundAsync` (`Store:96-101`) cannot miss it.
- **Settle and void pay exactly once**: status compare-and-set inside the ledger transaction (`Store:364-371`), one key
  per round (`Store:350`), "already applied" answers true without running the work
  (`Platform.Infrastructure\Ledger\PostgresLedger.cs:558-576`), COMMIT never cancelled (`:609`).
- **Crash points**: before the open commits (nothing exists; reopened); during betting (resumed - `RoundDriverTests.cs:56-71`);
  at the close (committed => settled, not committed => table 4.8); between close and settle (settled -
  `RoundDriverTests.cs:99-117`); inside settle/void (rolled back or already applied - `TaiXiuRoundStoreTests.cs:560-608`);
  in status 5 (`RoundDriver.cs:375-383` finishes the refund); after settle (next round opens at `closed_at + paying`).
- **A slow step cannot lose the lease under itself**: independent keep-alive (`RoundDriver.cs:107-112`, `257-311`), test
  at `RoundDriverTests.cs:255-268`.
- **Hand-over on a healthy database**: guard at `RoundDriver.cs:130-134`, offered lease takeable at once (`Store:49`), a
  successor before the close resumes (`RoundDriver.cs:319`); races between blue's freeze and green's take end
  consistently either way (fence + keys).
- **`StopAsync` / `DrainAsync` twice**: not a production path (`Program.cs:20` is the only stop). If it happened:
  `StopDrivingAsync` is idempotent (`RoundDriver.cs:170`), every database step is fenced or idempotent - duplicate log
  lines and counters at worst.
- **`DisposeAsync` up to three times** for the driver (three registrations, `TaiXiuServiceCollectionExtensions.cs:31-39`):
  guarded (`RoundDriver.cs:159`); same for the view (`TaiXiuRoundView.cs:62`) and the bet writer (`BetWriter.cs:104`).
  No path cancels or reads a disposed token source.
- **V15 - no cancellation callback of ours can throw**: the driver, the view and the bet writer register none and use no
  timers of their own; there is no `CancellationToken.Register`, `CancelAfter` or `async void` anywhere in
  `Platform.GameHost` (grep). The drain's timer-fired share
  (`SocketDrain.cs:119-120`) only reaches framework and Npgsql registrations; a participant left alone keeps a token
  that is already cancelled, so the disposed sources are never registered on.
- **The step loop's waits are never negative or unbounded** (`RoundDriver.cs:249`, `342`, `347`, `363`); it cannot end on
  a bad `Task.Delay`.
- **Start-up**: `StartAsync` only starts the loops (`RoundDriver.cs:107-112`, `TaiXiuRoundView.cs:47-51`); a database down
  at start is logged and retried, never fatal. A bet before the view's first read gets the quick "betting closed"
  refusal (`TaiXiuRoundView.cs:44-45`).
- **Options**: paying >= 7 s > 6.5 s settle delay (`TaiXiuOptions.cs:40`, `RoundDriver.cs:40`), same bounds as the table's
  checks (`V006:75-77`); minimum stake capped at 2^53-1 on both sides; an invalid value kills the host at start.
- **Budgets line up**: `stop_grace_period` 90 s > `ShutdownTimeout` 75 s > participants' share 60 s
  (`deploy\compose.yml:43`, `SocketDrain.cs:34`, `:42`); the old colour is stopped, not restarted (`restart: unless-stopped`
  + `docker stop`, `gamehost.sh:136`).
- **Pool headroom**: sockets are capped at 24 + 2 queries (`DatabaseGate.cs:13`, `:16`) under a pool of 40, so the driver
  and keep-alive are not starved by a reconnect storm.
