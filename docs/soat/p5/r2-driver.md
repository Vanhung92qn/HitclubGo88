# P5.6 review round 2 - the patches to the round driver, its lease, recovery and shutdown (Tai Xiu)

Scope: commits `4a9210c` `e65513c` `dff89b6` `7178d1f` `40d072e` `d1f3a8e` `db3182c` `6780275` `44e583b` `70f69ad` of
`671ede9..6780275`, read in the tree `C:\SourceCode-d` (branch `p5/review-fixes`; the branch moved to `290de16` while I
read - a merge of main and a docs/scripts follow-up; none of the files of this share changed after `6780275`, so the
line numbers below hold). Read only: nothing built, run or modified.

Paths are relative to `C:\SourceCode-d\backend\src\` unless they start with `tests\`, `deploy\` or `docs\`.
`Driver` = `Platform.GameHost\Games\TaiXiu\RoundDriver.cs`; `Store` = `Platform.Infrastructure\Games\TaiXiu\TaiXiuRoundStore.cs`.

**Verdict in one paragraph.** The database side of the patches is sound: I found no way for a host that was not present
to close a round, no way for a lease to come back to an old holder by renewal once anybody took it, no round that
neither the close nor the missed-close freeze can end, and the first deploy of V010 over a running game is clean (walk
below). The step loop's new behaviour (self-fence without dropping, renewal after expiry, 9 s settlement on the
database's clock) does what the lead decided. What is left is where round 1's bugs were: **the drain**. It now retries
single failures, but it still draws conclusions from a database that does not answer - "nobody took the lease" after 3 s
of silence, and "hand over" decided once on a read that retries make stale - and each ends in the outcome the owner
ruled out (a round voided, or settled before the reveal, by a blue/green switch). Both need a database outage of
several seconds inside a window of a few seconds of a deploy. One same-shape gap of D-4 is still open (the narrator's
loop, round 1's N-10). No CRITICAL, no HIGH; 2 MEDIUM, 5 LOW.

---

## Findings

### D2-1 [MEDIUM] The drain reads three seconds of database silence as "nobody took the lease": a blue/green switch voids an open round - or settles a closed one at once, before the reveal - with the successor alive

**Where** (introduced by `7178d1f`, D-1)
- `Driver:299-311` - after the offer, the wait for a successor is `while (elapsed < HandOverWait)`: wall time.
- `Driver:340-348` - a renewal that fails (or runs out of its 2 s budget) makes `TakenAsync` answer `false`. The
  comment says "says nothing either way ... the next poll asks again" - but the loop at `:304` does not ask again
  once 3 s have passed, whatever was or was not answered in them.
- `Driver:319-320` - then "nobody took lease epoch N" and `EndRoundAsync`.
- `Driver:689-690` - `EndRoundAsync` waits for the database through `AnsweredAsync` and then freezes the open round
  for void under the lease this host STILL holds (the keeper kept it alive - that is D-1's other half);
  `Driver:702` settles a closed round with a delay of zero.
- The successor could not take the lease during the same silence: its `TryAcquireLeaseAsync` failed too
  (`Driver:460`, retried every `AfterFailure` = 1 s, `Driver:438`).

**Scenario (production timings; fail-fast outage: connections refused or reset - a PostgreSQL crash-restart, "the
database system is starting up")**
1. 12:00:20.00 SIGTERM to blue (deploy). Round #812 open, `closes_at` 12:00:50. Green healthy; its last ask for the
   lease was 12:00:19.60 (refused), the next is 12:00:20.60.
2. 12:00:20.02 blue's read: 30 s left, outside the guard. 20.03 `OfferLeaseAsync` = true: `offered = true`.
3. 12:00:20.10 - 12:00:25.00 the database refuses connections.
4. 20.23, 20.43 ... 23.03: every `TakenAsync` fails at once -> `false`. 20.60, 21.6, 22.6, 23.6, 24.6: green's
   `TryAcquireLeaseAsync` fails.
5. 12:00:23.03 blue: 3 s elapsed -> "nobody took lease epoch N; ending the round". `EndRoundAsync` ->
   `AnsweredAsync(ReadLatestRoundAsync)` fails at 23.03 and 24.03.
6. 12:00:25.03 blue's read answers: Open. 25.04 `FreezeForVoidAsync` - blue's lease is valid (last renewed 19-20 s,
   lifetime 10 s) -> status 5. 25.05 `VoidAsync`: every stake refunded, the "server incident" notice goes out.
7. 12:00:25.60 green takes the offered lease and opens #813.

Round #812 had 25 s of betting left, a healthy successor one second away, and the old driver alive: voided by a deploy.
Had green's retry landed before blue's (their 1 s retry clocks are independent: about one run in two), green takes
the lease first, blue's freeze is fenced, and the round goes on.

**Variant - a closed round.** #812 closed at 12:00:18, SIGTERM at 12:00:20, the database away 20.1 - 23.2: step 6 is
`SettleAsync(lease, id, TimeSpan.Zero)` at about 12:00:23.3 - 5.3 s after the close instead of 9 s. Green's lobby
push is live (new sockets land on green from the start of the drain), so the players already on green see their
balance move before their dice are revealed (6.2-6.9 s measured): what `6780275` exists to prevent. The drain's zero
is meant for "the host is going, and its sockets with it" - not for a switch whose successor could not answer.

**Refuting myself.** (a) A database that HANGS instead of refusing: blue's polls each take the 2 s budget, green's
acquisition was already sent and is executed first when the database wakes - green usually wins. The void needs a
fail-fast outage. (b) An outage longer than blue's remaining lease (~8 s): blue's freeze is fenced (expired), nothing
is ended, green takes the lease - the round goes on if that is before `closes_at`. So the bad band is roughly 3-8 s
of refused connections that starts within the second after the offer. (c) `rollout.sh` restarts PostgreSQL only
before the gamehost step, so the trigger is an independent fault, not the deploy itself.

**Why the tests miss it.** `RoundDriverDrainTests.A_drain_with_nobody_to_take_over_still_refunds_the_round_when_a_renewal_fails_meanwhile`
(`tests\Platform.GameHost.Tests\RoundDriverDrainTests.cs:125-161`) fails ONE renewal with no successor present; no
test has a successor and a database that is away for the length of the wait.

**Proof sketch.** Blue and green on `LeaseTiming.Production`, both behind `HookedRounds` sharing one `away` flag that
throws `TimeoutException` on every call. Drain blue 20 s before the close; set `away` in blue's hook right after
`StoreCall.OfferLease` passed; clear it 4 s later for blue, 300 ms after that for green. Assert the round ends
`Settled` and blue's log has no "nobody took". Today: `Voided`.

**Fix direction.** "Nobody took it" must be something the database SAID: count only polls that were answered
("still mine") towards `HandOverWait`, or require the last N answered polls to span it. A poll that failed extends
the wait (the drain's token still bounds it).

**Confidence.** High on the mechanism (every line read; nothing re-checks before `:320` except the fence, which
passes). The trigger is a multi-second outage in a one-second window of a deploy: rare - MEDIUM, as round 1 rated
D-1, although the outcome is the one E7 rules out.

---

### D2-2 [MEDIUM] The drain decides "hand over, or close first" once, on one read, and its give-up clock runs through an outage: with the database away across the close time, a deploy turns "closed late" into "voided"

**Where** (`7178d1f` for the retries; `e65513c` for the revival that `:313` now meets; `40d072e` for the order at `:670-679`)
- `Driver:292-297` - the guard ("never offer inside the last 5 s of betting") is evaluated once, right after the first
  read.
- `Driver:299` - the offer that follows is asked again every second for as long as it fails (`AnsweredAsync`,
  `Driver:387-405`), with no second look at the round or the clock. `Store:88-94`: an offer has no condition on the
  round.
- `Driver:667-679` - in the guard path, `trying` is taken once; the retries inside `AnsweredAsync` are not bounded by
  it, but the first ANSWERED refusal after them is: `elapsed >= HandOverGuard` -> "could not be closed ... the drain
  goes on with it open".
- `Driver:313-320` - an offer refused because the lease lapsed -> `TakenAsync` renews it (D-2: an expired, untaken
  lease is revived) -> "not taken" -> `EndRoundAsync` -> `FreezeForVoidAsync`.
- `Store:230`, `:350` - a successor that takes the lease after `closes_at` cannot close; it freezes the round as missed.
- The step loop in the same situation closes late (`Driver:604-610`): that is the lead's rule, and
  `RoundDriverLeaseTests.A_database_away_across_the_close_time...` proves it - for a driver that is not draining.

**Scenario A - the offer lands after the close (outage 8 s, shorter than a lease)**
1. 21:00:43.0 SIGTERM to blue; round #900 closes 21:00:50.0. Read answers: 7 s left -> hand over. Blue's last
   renewal: 21:00:42.5 (lease good until 21:00:52.5).
2. 21:00:43.1 - 21:00:51.0 the database is away. The offer fails at 43.1, 44.1 ... 50.1. Blue's step loop is stopped
   (the drain stopped it first, `Driver:187`): nobody closes at 21:00:50.
3. 21:00:51.1 the offer answers: true (lease still good) - an open round, 1.1 s past its close, is offered.
4. 21:00:51.6 green takes it: `acquired_at` 21:00:51.6 > `closes_at`. Its turn: `FreezeMissedCloseAsync` = true ->
   void. Blue logs "handed over".
   (Lease already lapsed at step 3 instead: the offer answers false, `TakenAsync` revives the lease, "nobody took
   it", and blue freezes and voids the round itself.)

Without the SIGTERM the same 8 s outage ends with the round closed about 2 s late and paid (the stepper waits behind
its self-fence for the keeper's next answered renewal, then closes). With it: voided - by a blue/green switch, with
the driver that was present at the close alive the whole time.

**Scenario B - the guard path, outage longer than a lease.** SIGTERM 3 s before the close; the drain waits for the
close; the database is away from T-1 to T+10. First answered attempt at T+10: lease expired -> freeze and close both
false -> round still open -> `elapsed(trying)` = 10 s >= 5 s -> given up -> offer false -> renewal revives the lease ->
"nobody took it" -> `FreezeForVoidAsync` -> void (or green took the expired lease a moment earlier: void as well).
Only if the keeper's renewal (every 2-4 s) happens to land before the drain's retry (every 1 s) is the round closed.
The step loop, not draining, waits behind its self-fence for exactly that renewal, and closes late every time.

**Refuting myself.** A single failed offer costs 1 s and stays outside the danger zone: the guard has 5 s of slack and
green needs about 1 s. The offer must be delayed until about one second before the close or later, so the outage has
to last >= ~4 s and cover the end of betting. Scenario A with the outage ending before the close can still be saved
by green's poll falling before `closes_at`.

**Why the tests miss it.** `A_drain_whose_first_read_fails...` fails one read 8 s before the close;
`A_drain_in_the_last_seconds_of_betting_still_closes_the_round_when_the_close_fails_once` fails one close; none keeps
the database away across the close time during a drain. `A_drain_that_gave_up_closing_a_round_in_its_last_seconds_says_so`
pins the give-up itself (with nobody to take over).

**Proof sketch.** As D2-1's rig; drain blue 7 s before the close; `away` from right after blue's first
`ReadLatestRound` until 1 s after `closes_at`; assert `Settled`, same dice source, `closed_at > closes_at`. Today:
`Voided`.

**Fix direction.** Make the drain's first part a loop on fresh facts, as the step loop is: after every query that had
to be asked again, read the round again; while it is open and `closes_at` is less than the guard away (or past), this
host closes it - under a lease it first renews if it lapsed - and only then offers. Measure the guard's give-up from
the first ANSWERED refusal, not from the close time.

**Confidence.** High on the mechanism. Trigger: an outage of 4-10 s across a close during a drain - rare; MEDIUM.

---

### D2-3 [LOW] D-4 stopped one loop short: the narrator's loop has the same shape and is still unsupervised (round 1's N-10, still open in this tree) - and its disposal still rethrows

**Where** (`d1f3a8e` converted the driver, the round view and the bet writer; `CLAUDE.md` section 4: "patch one place =>
sweep every place of the same shape")
- `Platform.GameHost\Games\TaiXiu\TaiXiuNarrator.cs:31` - still a plain `IHostedService`.
- `TaiXiuNarrator.cs:61-65` - the loop's task is stored and only awaited at disposal.
- `TaiXiuNarrator.cs:272-285` - two log lines inside the loop's own catch block: the exact shape D-4 names.
- `TaiXiuNarrator.cs:79-82` - `await loop;` without `SuppressThrowing`: a loop that faulted makes the host's disposal
  throw - the thing `d1f3a8e` fixed for the other three, with a mutation for each.

**Scenario** (the same injected fault as D-4's tests: a log line that throws). 20:00:00 a step of the narrator fails
and the line about it throws. From then on no socket of this host receives 1002/1003/1004/1008 or a snapshot built
from new narration: every player of the (single) serving colour looks at a table that stands still, while the round
driver, the view and the bet writer go on - rounds open, close and settle in the database, the reconciler is green,
nothing is logged. Until somebody restarts the container. At that shutdown `DisposeAsync` rethrows the old fault.

**Why the tests miss it.** `TaiXiuLoopSupervisionTests` has one test per converted service; none for the narrator.

**Fix direction.** The same four lines as the round view (`TaiXiuRoundView.cs:53-59`, `:76-81`, `:88`).

**Confidence.** High that the gap exists; the trigger is hypothetical today, exactly as D-4's was. Not new: round 1's
narrator review reported it as N-10 [LOW] (`r1-narrator.md:322-341`, which also named the round view's loop - that half
`d1f3a8e` fixed). Kept at LOW and listed here because `d1f3a8e` says "No second mechanism" and lists Tai Xiu's loops
without this one, and because the rethrow at disposal (`:81`) is the exact defect its three mutations
("the ... disposal rethrows its loop's fault") were written for. If the narrator's patches live on another branch, drop this.

---

### D2-4 [LOW] `EndRoundAsync`: a freeze whose answer was lost is asked again, answers "not done", and the refund is skipped - the round is left frozen with the stakes in escrow and the host gone

**Where** (`7178d1f`) `Driver:689-706`. `round` is replaced by a fresh read only when `FreezeForVoidAsync` answers true
(`:690-694`). Under `AnsweredAsync` a first attempt that committed and lost its answer (connection reset after the
server's commit - an autocommit UPDATE, `Store:322-334`) is asked again and answers false (status is 5 now); `round`
stays the stale `Open` record and neither case of the `switch` matches. `CloseWhenDueAsync` handles the same shape
correctly (`:670`: it reads the round after every refusal).

**Scenario.** `docker compose stop` for maintenance at 02:00:00, round open with bets. 02:00:03.1 the freeze commits,
its answer is lost; 02:00:04.1 the retry answers false; `EndRoundAsync` returns having refunded nothing. The last
line says "drain done with round #N still Voiding" (Error - correct), the host exits. The stakes stay in escrow for
the whole maintenance; the next host to start refunds them (`Driver:629-637`). V7 ("no live round left") does not hold.

**Fix direction.** Read the round again after the freeze whatever it answered. **Confidence.** High; needs an answer
lost on one statement - rare.

---

### D2-5 [LOW] An offer refused because the lease had lapsed is followed by a renewal and then by the end of the round - the lease is never offered, the successor never asked

**Where** (`7178d1f` + `e65513c`) `Driver:299`, `:313-320`. `OfferLeaseAsync` needs an unexpired lease (`Store:1059`).
When it answers false and the renewal then succeeds, the lease is this host's again, not offered, and the code falls
straight through to "nobody took it" and `EndRoundAsync` - with no offer and no wait. Right for a full stop (the test
`A_drain_whose_lease_had_lapsed_untaken_renews_it_and_still_ends_the_round` pins it); wrong on a switch: reviving the
lease is also what stops the successor from taking it (an expired lease was free to take).

**Scenario.** The database comes back at 12:00:00.0 after 12 s away; blue's lease lapsed at 11:59:58. SIGTERM at
12:00:00.2, before green's next ask (12:00:00.7) and before the keeper's next attempt. Offer: false. Renewal: true.
"Nobody took lease epoch N" - the open round is voided, a closed one settled at once; green takes the lease 0.5 s
later. **Fix direction.** After a renewal that revived the lease, offer again and wait as usual. **Confidence.**
High on the code; the window is under a second - LOW.

---

### D2-6 [LOW] The drain's last line trusts the lease in memory: it can say "nobody took" and report an Error for a round a successor is driving; its own read has no budget

**Where** (`40d072e`, `7178d1f`)
- `Driver:313` + `:347` - offer refused because the lease was TAKEN, and the renewal that should say so fails once:
  `TakenAsync` answers false -> "nobody took lease epoch N; ending the round" (`:319`) -> every statement fenced ->
  `SayHowTheRoundWasLeftAsync` finds `Lease == lease` (`:230`) -> "drain done with round #N still Open: lease epoch N
  is still this host's" at Error. The lease is green's and the round is fine. This is the D-6 line that the patch set
  out to remove, behind one failed query.
- `Driver:305-311`, `:689-702` - the lease stays offered while `EndRoundAsync` runs; a successor that takes it between
  the freeze and the void makes the void answer false, and the last line is the same false Error ("still Voiding").
- `Driver:218` - the read behind the last line takes the drain's token only: with a database that hangs it waits for
  the command timeout (30 s) while the keeper keeps an un-offered lease alive; and with the drain's own token ended it
  logs "could not be read: no answer within the database budget" (`DatabaseWork.Describe`) - the wrong reason.

**Fix direction.** Before the last line (and before "nobody took"), ask the database whose the lease is until it
answers or the token ends; bound that read like a renewal. **Confidence.** High.

---

### D2-7 [LOW] Three tests prove less than their commits say

- **D-7's budget is proved against a hook that honours the token** (`tests\Platform.GameHost.Tests\RoundDriverLeaseTests.cs:116-129`,
  `A_renewal_that_never_answers...`: `Task.Delay(Timeout.InfiniteTimeSpan, token)`), not against Npgsql on a
  connection that died without a reset - the case the commit and the comment at `Driver:21-27` name. Npgsql ends a
  cancelled command only after its cancel request and its Cancellation Timeout (default 2 s; the connection string
  in `deploy\compose.yml:23` does not set it): "an attempt every 2 x Renew = 4 s at the latest" is not shown, and is
  probably ~6 s. Harmless since D-2 (an expired, untaken lease is renewed), but the arithmetic in the comment is a
  claim without a check.
- **`A_driver_whose_lease_keeper_ends_tells_its_host` passes on another line than the one it names.** The line "was
  taken by another host" is written by `GiveUp` INSIDE the keeper's try (`Driver:524`), so its exception is caught
  at `:533`; the keeper ends only because the line written there - "could not reach the database: {reason}" - repeats
  the thrown message, which contains the same words, and throws again. The test is still red without supervision, but
  (1) it depends on the log throttle being open (`:536`): any earlier failure line within 10 s and the keeper survives;
  (2) it shows that a fault thrown by the keeper's "lost/handed over/resumed" lines or counters is swallowed and
  reported as "could not reach the database". The keeper's lines that really are outside every catch (`:544-545`)
  have no test.
- **Stale words:** `tests\Platform.GameHost.Tests\RoundDriverTests.cs:15` still says "paying 7 s, the shortest the client allows"
  (it is 10 s since `6780275`).

No assertion was weakened: the class split `44e583b` is a pure move (I compared the old file with the three new ones
line by line: only `private` -> `public` and one comment block differ; 18 methods before, 18 after), and the three
changed store tests (`A_holder_that_lost_the_lease...` reordered, `An_expired_lease_is_free...` replaced by two,
the tail of the M-10 race test) drop only guarantees the lead's decisions removed.

---

## Suspicions (unproven)

- **A standby that takes an expired lease from a live driver.** `Store:51` lets any host take a lease the moment it
  expires; `e65513c` lets its holder revive it "as long as nobody took it". With one colour that is the lead's rule.
  While two colours run (a deploy), an outage longer than the lease across a close ends in a race between blue's
  keeper (every 2-4 s) and green's ask (every 1 s): green usually wins, was "not present", and voids - "a switch never
  voids" and "a database away means closed late" both lose to "nobody else took it". Needs the owner's reading of
  which rule wins; I could not build it without an outage >= 10 s inside the deploy window.
- **Renewals that land but answer after their budget.** With the database answering a trivial UPDATE in 2-3 s, every
  renewal is "failed" for the keeper (`Driver:555-560`) while the row's expiry keeps moving: the stepper is fenced
  for good (`:473`), the lease never expires, no other host can take it. Before `dff89b6` the game crawled; now it
  stands, with one Warning and a throttled line. Self-heals when the database is quick again.
- **V010 behind a long reader, on the first deploy.** `ALTER TABLE game.lease ADD COLUMN` needs ACCESS EXCLUSIVE; the
  migrator sets no `lock_timeout` (`Platform.Migrator\Program.cs`; only `RuntimeRolePassword.cs:70` has one). Behind
  `backup.sh`'s `pg_dump` (ACCESS SHARE on every table for the whole dump) it waits, and every statement that reads
  `game.lease` - renewals, every fence - queues behind it. On the FIRST deploy the driver that stalls is the OLD
  binary, which drops its lease after 6 s and voids a round whose close it crossed (round 1's D-2). Not checked: how
  long a dump takes, whether anything keeps deploys and backups apart.
- **V009 is enforced on the old binary** from the migrator's run until the old colour is drained (tens of seconds).
  I read V009 only far enough to see that a close writes its outcome while the round is still open, as the old code
  does too; the other reviewer owns it.
- **A loop fault is now a full stop of a single-host game.** Since `d1f3a8e` a fault in the round VIEW or the BET
  WRITER (not only the driver) stops the host; its drain finds no successor, refunds an open round or settles a
  closed one at once, and the container restarts. It follows from the lead's rule for a full stop; the trigger set is
  wider than before.
- **A successor slower than `HandOverWait`** (round 1) stands: `70f69ad` measured 1.04-1.09 s of the 3 s on an idle
  test machine, not on a colour that just took 20,000 reconnecting sockets' worth of work.
- **An acquisition cancelled by SIGTERM that was applied** (round 1) stands: `Driver:265` cancels the step loop; a
  lease taken at that instant is held un-offered for 10 s (`Driver:190` sees no lease).

---

## The first production deploy of V010, step by step

Start: binary O (pre-patch) is the serving colour "blue". Lease row: `holder_host` = blue's container id,
`holder_id` = H_O, `epoch` = N, `expires_at` = now + 8..10 s, `offered` = false. A round is open.

1. **`rollout.sh`: the migrator.** V009 (functions and triggers), then V010:
   `ALTER TABLE game.lease ADD COLUMN acquired_at timestamptz NOT NULL DEFAULT '-infinity'` + the column grant
   (`Persistence\Sql\V010_taixiu_lease_acquired_at.sql:15-17`). Metadata only; it waits for transactions that read
   `game.lease` (a close or a settlement in flight: milliseconds to ~1 s) and blue's statements queue behind it for
   that long. The row keeps holder, epoch and expiry; `acquired_at` = `-infinity`. Binary O never names the column:
   its acquisition, renewal, offer and fences run unchanged.
2. **api and worker are recreated.** No effect on the lease.
3. **`gamehost.sh`: green starts with binary N.** Its driver asks once a second (`Store:47-51`): not expired, not
   offered, another host -> no row updated, `acquired_at` untouched. Green becomes healthy.
4. **`docker stop` blue.** Binary O's drain (its code, not this patch set's): both loops stopped, one read, then:
   - **Close far away (>= 5 s).** Blue offers. Green's next ask, <= 1 s later, succeeds: `holder_id` = H_N,
     `epoch` = N+1, **`acquired_at` = now** - before `closes_at`. Blue's next renewal finds another epoch: "handed
     over". At `closes_at` green asks for the missed-close freeze (false: `acquired_at <= closes_at`, `Store:350`),
     then closes (`Store:230` passes), settles 9 s after the close on the database's clock, and opens the next round
     the round's own `pay_ms` (15 s) after it. Not voided.
   - **Close seconds away (< 5 s).** Blue waits and closes with O's own statement (no `acquired_at` condition), then
     offers. Green takes the lease after `closes_at` - "not present" - but the round is closed: settle and void carry
     no presence condition (`Store:396-401`). Green settles at close + 9 s (blue would have at + 6.5 s). Not voided.
   - **Closed, waiting for settlement.** Offered, taken, settled by green at close + 9 s.
   - **One query of blue's drain fails** (round 1's D-1, still in binary O this one last time): the lease is neither
     offered nor renewed; green takes it when it expires. Before `closes_at`: the round goes on. After: green's lease
     says "not present" and the round is refunded - the old bug's outcome, now decided by the database.
5. **Who can hold `-infinity` under binary N?** Nobody. Every acquisition of N stamps `acquired_at` (`Store:48`), and
   a renewal needs the holder id and epoch only an acquisition of the same process gives (`Store:1056`). The default
   is only ever "held" by binary O, which does not read it. The V010 comment ("its holder counts as present") is
   true and never exercised by new code.
6. **Rollback to O after N held the lease.** O takes an offered lease without stamping; the row keeps N's old
   `acquired_at`; O does not read it. The next acquisition by N stamps again. Compatible both ways.

Not walked: V009 against binary O's statements during steps 1-4 (other reviewer), and step 1 behind a long reader
(Suspicions).

---

## Checked and found sound

- **A renewal never gives a lease back once anybody took it**: every acquisition bumps the epoch and sets the holder
  (`Store:47-49`); a renewal matches holder AND epoch (`Store:1056`); after B took it and died, A's renewal still
  finds B's epoch - A can only acquire anew, with a new `acquired_at`.
- **The holder id is per process**: `Driver:107` (`Guid.NewGuid()` per driver instance); a restarted container gets a
  new one and acquires through `holder_host` (`Store:51`) under a new epoch and a new `acquired_at`.
- **Renewal against acquisition on an expired lease** is one row, two conditional UPDATEs: whichever commits first
  makes the other re-check and fail (`Store:70-82`, `:45-53`).
- **For one round and one lease exactly one of close / missed-close freeze can apply**: complementary conditions on a
  NOT NULL column (`Store:1050`, `:1053`), equality counts as present; the freeze needs no due-check because
  `acquired_at > closes_at` implies the database's clock passed `closes_at`.
- **Every transition is still fenced by holder + epoch + unexpired**: open `Store:159`; close claim `:230` and close
  write `:294`; freeze `:329`; missed-close freeze `:350`; settle and void, with and without bets, `:399`; offer
  `:91`/`:1059`. An expired lease lets nothing through until renewed (`Store:1042`), tested by
  `An_expired_lease_nobody_took_does_nothing_until_its_holder_renews_it_under_the_same_epoch`.
- **A stale stepper cannot act**: it holds a copy of the lease (`Driver:458`, `:480`); the fence refuses, the keeper
  drops it on the first refused renewal (`Driver:522-525`, `:363-368`).
- **No step before a renewal after a stall**: `Driver:473-478` + `:485`; `_renewedAt` moves only on an acquisition
  (`:465`) or an answered renewal (`:516`); a renewal that timed out but landed is counted as failed (conservative).
- **The two loops cannot disagree for good on a database that answers within the budget**: the keeper's next answered
  renewal resets the clock and the fence flag (`Driver:516-520`).
- **Hand-over without faults never leaves a round nobody may close**: the offer is made >= 5 s before the close
  (`Driver:293`), blue gives up 3 s later (`:304`), so a take after `closes_at` cannot happen while blue is still
  waiting; inside the guard blue closes first (`:296`) and the successor only settles.
- **The settle delay**: the driver's wait and the database's condition use the same value (`Driver:613`, `:620`;
  `Store:400`); no hot loop on one machine (the host's "now" is read before the statement runs on the same clock);
  the zero delay is reached only through `EndRoundAsync` (`Driver:702`).
- **The next opening**: held to the last settled round's own `pay_ms` on the database's clock (`Store:160-167`); a
  voided round delays nothing; a late settlement lets the next round open at once; a round stored with 7-9 s of
  paying just opens its successor right after its settlement.
- **Static initialisation order**: `RevealMargin` (`Driver:76`) before `SettleDelay` (`:79`), same file;
  `TaiXiuOptions.MinimumPayingSeconds` = 10 (`TaiXiuOptions.cs:36`); no deployed configuration sets a paying time
  (grep over `deploy\`).
- **`RenewWithinBudgetAsync` against `DatabaseWork.BoundedAsync`** (`Driver:555-560`, `Platform.GameHost\Realtime\DatabaseWork.cs:29-33`):
  same two sources, same order of disposal, awaited inside the usings; no `Register`, `CancelAfter` or `async void`
  of our own in the file; a budget that fires is an `OperationCanceledException` that both catches treat as a failed
  attempt (`Driver:533`, `:340` through `DatabaseWork.IsTransient`), never as a lost lease.
- **The drain respects its token**: every wait and every retry takes it (`Driver:306`, `:395`, `:403`, `:662`, `:682`);
  a participant left alone keeps a token already cancelled (`Platform.GameHost\Realtime\SocketDrain.cs:119-120`).
- **Nothing of the drain repeats a step that is not idempotent**: offer, close, freezes are compare-and-set; settle
  and void keep their key (`Store:437`); dice of a failed close were never stored.
- **Supervision does not cry wolf at shutdown**: the steps' stop is always cancelled before the keeper's
  (`Driver:278-281`), the view's and writer's stop before their loop can end (`TaiXiuRoundView.cs:75`,
  `BetWriter.cs:137-138`); `BackgroundLoops.SuperviseAsync` then awaits all loops and completes
  (`Platform.Infrastructure\Hosting\BackgroundLoops.cs:14-24`).
- **`StopAsync` cancels nothing the drain needs**: all three overrides do nothing (`Driver:176`,
  `TaiXiuRoundView.cs:62`, `BetWriter.cs:122`); the base `StopAsync` is never called, so `ServicesStopConcurrently`
  cannot stop the keeper under the drain; the keeper ends in the drain's `finally` (`Driver:202-205`).
- **Disposal**: once per object (`Driver:246`, `TaiXiuRoundView.cs:70`, `BetWriter.cs:130`); the two stops are
  cancelled once each behind flags (`Driver:263`, `:279`), so the drain's `finally` and a concurrent disposal do not
  cancel a disposed source.
- **Startup**: the loops start in `StartAsync` (`Driver:164-173`), nothing they throw can leave it (async methods);
  `ExecuteAsync` only hands the host the supervised task (`:258`).
- **Migration plumbing**: id after V009's (`Persistence\Migrations\20261009230000_TaiXiuLeaseAcquiredAt.cs`), script
  embedded by the project's glob (`Platform.Infrastructure.csproj:28`), no code reads `acquired_at` into .NET (grep) -
  `-infinity` never meets a `DateTime`.

---

## One line per commit

- `4a9210c` (D-3, V010) - sound. The decision is two columns compared in the statement; no holder of new code can
  carry `-infinity`; the first deploy is clean.
- `e65513c` (D-2) - sound in the step loop. Its "revive an expired lease" is what D2-2 and D2-5 meet in the drain.
- `dff89b6` (D-7) - sound as code, identical in shape to `DatabaseWork`; its test and its comment claim more than is
  shown for a real dead connection (D2-7).
- `7178d1f` (D-1) - fixes the single failed query; D2-1, D2-2, D2-4 and D2-5 are inside it: the drain still concludes
  from a database that does not answer, and from a read it does not repeat.
- `40d072e` (D-6) - the lines are right when the database answers; one failed renewal brings back the wrong
  "nobody took" and a false Error (D2-6).
- `d1f3a8e` (D-4) - sound for the three services it names; the narrator, same shape (N-10 of round 1), is still
  open in this tree (D2-3); the keeper's test passes on a different line than it says (D2-7).
- `db3182c` (D-5, clock) - sound.
- `6780275` (D-5, 9 s) - sound; one consequence to know, as decided: the client's own balance request at the reveal
  now always reads the old balance, so the visible balance depends on the push alone - which a draining colour does
  not send.
- `44e583b` (test split) - a pure move, verified line by line.
- `70f69ad` (hand-over on production timings) - has teeth; its bounds are real-time, and fail red, not green, on a
  slow machine.
