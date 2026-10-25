# P5.6 review round 5 - the patches of round 4, part 1 (Tai Xiu: the lease's stamp, the hand-over's wait, the operator's switch)

Scope: `git diff 9551b9a 9af6492` in `C:\SourceCode-h` (branch `p5/review-fixes-r4`, HEAD `9af6492` at my first and at my
last command; the tree was clean both times). The fourteen commits `f6cea90` ... `c82bd16` and nothing else.
Read only: nothing built, run, queried or measured; no configuration file opened (`deploy/compose.yml` was read for
its `healthcheck:` lines and service names only; nothing of it is quoted). Every statement is marked READ (I read the
line), INFERRED (follows from what I read plus something I did not run) or [knowledge] (PostgreSQL / Npgsql / .NET as I
know them, not executed here).

`Driver` = `backend/src/Platform.GameHost/Games/TaiXiu/RoundDriver.cs`; `Store` =
`backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs`; `Switches` =
`backend/src/Platform.Infrastructure/Games/GameSwitches.cs`; `Commands` =
`backend/src/Platform.Infrastructure/Games/GameCommands.cs`; `Recon` =
`backend/src/Platform.Infrastructure/Reconciliation/LedgerReconciler.cs`; `Double` =
`backend/tests/Platform.GameHost.Tests/ScriptedGame.cs`; DESIGN = `docs/THIET-KE-P5.md`; RUNBOOK = `docs/VAN-HANH.md`.
T = a round's `closes_at`. Vietnamese is quoted from the two documents without its diacritics.

## Verdict

1. **D4-1's fix holds.** I could not find a sequence in which keeping the stamp makes a driver count as present at a
   close time it was not there for; the fix adds exactly one case (an acquisition applied and not heard, asked again
   inside the lease's lifetime) and in it the holder did hold the lease, in the database, from the stamp on. No
   CRITICAL, no HIGH. No coin, no settlement time and no exit code a script reads is touched by the fourteen commits.
2. **One MEDIUM, in M4-2's patch:** `switch_unknown_to_driver` is a fact about the newest ROUND, told as a fact about
   the DRIVER. It stays `true` - with "the host that drives does not know the switch ... the game goes on: finish the
   rollout" - for the whole pause AFTER the rollout the runbook tells the operator to finish, and the probe proposed in
   the design fails that correct deploy.
3. **Four LOW:** the hand-over's wait after a stall with a query in flight (one poll left to a successor), the
   boundary of D4-1 at "expired" (a renewal and a re-acquisition of the same lapsed lease end the round opposite ways),
   three places where a test proves less than its name, and the sentences these patches made false and left.

## Findings

| id | severity | one line |
|---|---|---|
| D5-1 | MEDIUM | M4-2: `switch_unknown_to_driver` = "closed AND the newest round opened after `changed_at`" does not look at who drives. After the new colour takes over and stops the game (what the runbook says to do), `game-status` and `game-switch close` still say `true` + "does not know the switch ... the game goes on", until somebody OPENS the game; the same for a round whose opening was in flight (D4-4), for the whole pause. The design's probe line 3 fails on that deploy. In `game-status`, `false` also means "cannot tell yet" and nothing says so |
| D5-2 | LOW | D4-3: "time the host did not run counts 0.4 s" is true only BETWEEN turns. A stall while a turn's query is out counts in full (`worked` is wall time), and the floor of three turns leaves a successor one poll (0.2 s) after it; it was at least 1.4 s. DESIGN:570 says "slept or did not run" without the limit |
| D5-3 | LOW | D4-1's boundary, by decision: a lapsed lease its holder RENEWS keeps the stamp (round closed late, played); the same lapsed lease its holder RE-ACQUIRES (the first ask was not heard) is stamped anew (round refunded). Same process, same outage, opposite ends; DESIGN 4.8 promises the first for "one colour, nobody else asked" |
| D5-4 | LOW | Tests: `GameSwitchStore.Quick` is pinned by nothing (a bound of 14 s passes "give up after their own two seconds"); no test has two acquisitions of one holder in flight (the author's own gap - worked out below, test in words); the new straddle test holds a margin of 3 s of real time ("Run it again") |
| D5-5 | LOW | Sentences these patches made false and left in the tree: `load-verdict.py:403`, `load-taixiu.sh:33`, RUNBOOK:1196 (a healthy switch that took the D4-1 road is judged RED: epoch +2), `Recon:288` and DESIGN:937 ("at most ten seconds"), `HostArguments.cs:41`, the journal's lesson on the flag |

---

### D5-1 [MEDIUM] The flag says "the driver does not know the switch" of a driver that knows it - for as long as the game stays closed

**Where** (`858292b`)
- `Switches:33` - `SwitchUnknownToDriver => !Switch.Open && Round is { OpenedAfterSwitchChanged: true }`;
  `Switches:184` - `r.opens_at > s.changed_at`, `r` being the game's NEWEST round (`Switches:191`). Nothing of the lease
  enters it: not the holder, not its stamp. READ.
- `Commands:161-170` - the warning: "round #N opened after the switch was closed: the host that drives game 100 does not
  know the switch - an older game host, a rollout that has not finished. The game goes on until a host that knows the
  switch drives it: finish the rollout." READ.
- RUNBOOK:1652-1658 - how to see the state ("`switch_unknown_to_driver`:true") and what to do: "hoan tat lan trien khai
  ... Mau moi biet cong tac, va vi dong cong tac da dong san, game tu dung o ranh gioi van ke tiep". READ.
- DESIGN:1123 - the proposed probe, line 3: `if .switch.open then ... else (.switch_unknown_to_driver | not) end`;
  DESIGN:1134-1135 - "mien la host dang lai biet cong tac (`switch_unknown_to_driver` = false; sau mot lan trien khai
  tron ven thi mau moi luon biet)". READ. (Not in any script yet; `findings.md`, M4-1, asks tooling to script it.)

**Sequence A - M4-2's own sequence, carried to its end.**
1. The first rollout with V012 has passed `up api worker` (the commands exist) and not yet the colour switch. The old
   colour drives round #R.
2. Operator: `game-switch 100 close --by hung` -> `changed:true`, `switch_unknown_to_driver:false`,
   `tell_after_seconds:N`; `changed_at` = t0.
3. The old colour settles #R and opens #R+1 at t1 > t0. `game-status`: `true` + the warning. Right, so far. The
   operator does what the page says and lets the rollout finish.
4. `gamehost.sh deploy`: the new colour takes the lease, closes and settles #R+1, and is refused its opening by the
   switch; its log says "Tai Xiu: paused - the game's switch was closed by hung at ..." (`Driver:1151`). The game
   stands still, as asked.
5. Operator checks: `game-status 100` -> `"round":{"sid":R+1,"status":"settled",...}`,
   `"switch_unknown_to_driver":true`, and the same warning. The host that drives DOES know the switch, the rollout HAS
   finished, the game does NOT go on. `game-switch 100 close` asked again prints the same. Nothing changes it while
   the game is closed: no round opens (so #R+1 stays the newest) and a repeated close does not move `changed_at`
   (`Switches:122-127`). Only `open` ends it.
6. With the three probe lines in the deploy script: line 3 is false -> `fail "game 100 is ... closed and its driver
   does not know the switch"`, at every one of its retries, after the colour switch - on the deploy that did the right
   thing.

**Sequence B - D4-4's opening in flight.** A healthy stack, no old host anywhere. The window is from the UPDATE's
reading of the clock (`Switches:133`) to its COMMIT being visible (`Switches:154`); this patch put one more statement
inside it (the status read, `Switches:153`). An opening whose snapshot falls there sees the switch open and stamps
`opens_at` after `changed_at`. About (1-5 ms) / (65 s) per close on a database that answers; (the stall) / (65 s) when
COMMITs stall - 6 % for the 4 s stall of D4-1 - and a game is closed when something is wrong. From then on, for the
whole pause: `true` and "an older game host, a rollout that has not finished". The page's remedy is then a deploy that
changes nothing (`gamehost.sh:175`, "gamehost: unchanged"), harmless - and the warning is still there after it. The
code's comment and the runbook call this "a window of milliseconds"; the window is milliseconds, the wrong word lasts
as long as the game is closed. (INFERRED: READ COMMITTED, a statement's snapshot precedes its `clock_timestamp()`.)

**And the other value.** `game-status` prints `switch_unknown_to_driver:false` and no `tell_after_seconds`
(`Commands:153`): read ten seconds after a close on a stack whose old host drives, `false` means "cannot tell yet" and
reads "the driver knows". `game-switch close` gives the number; the JSON of neither says "not yet" in a value a script
can branch on.

**Why the tests miss it.** `GameSwitchTests.cs:382` reads the status while the round "opened by a host that does not
know the switch" is still taking bets, and ends by opening the switch. No test lets a holder that knows the switch
take the lease, end that round and be refused its opening.

**Red test (in words).** `GameSwitchTests`: close; open a round with the helper of `:479`; another holder takes the
lease (offer + acquire), closes and settles the round, `OpenAsync` answers null (the switch); then `game-status`.
Expect `switch_unknown_to_driver:false`, no `warning`. Today: `true` and "the game goes on".

**Fix direction.** Let the evidence expire: true only while (the newest round opened after `changed_at`) AND (that
round is live OR the next one could still open by the schedule - `NextMayOpenInSeconds` + the driver's turn has not
passed). A round that ended and that no round followed within its schedule is the proof that whoever drives honours
the switch; one rule covers A and B and needs nothing of the lease. (Or tie it to the holder: `AND r.opens_at >=
l.acquired_at` - opened under the present holder; D4-1 made the stamp "since when this holder has it".) Make "cannot
tell yet" a value (null until `tell_after_seconds`) in both commands. Then DESIGN:1134-1135 is true as written.

**Confidence.** High on the reading (one expression, one column comparison); not run.

---

### D5-2 [LOW] The cap of D3-3 (a) now holds only while the drain sleeps; with a query out, a host that did not run has "waited"

**Where** (`b9c584d`) `Driver:505` (`TurnBegan`, before the turn's first query); `Driver:1105-1107` - `worked` is the
wall time from there to the count: the queries, and whatever kept the process from running between an answer's arrival
and its continuation; `Driver:184` (three turns). DESIGN:570: "phan host chi ngu hoac khong chay (giua hai luot) tinh
khong qua 0,4 s". READ. The driver cannot tell a database that took 3 s from a host that did not run for 3 s with the
answer already in its socket; the patch counts both in full.

**The sequence.** A colour switch, the round more than 5 s from its close. Blue's offer is applied at t0; green's
next ask is due within its second. The machine (both colours on it) does not run for 3 s, beginning while blue's
renewal is out and before green's ask. On return: blue's turn counts 3 s (turns = 2); 0.2 s later the third turn is
answered "still yours" -> "nobody took lease epoch N" -> `EndRoundAsync` freezes the open round (not due:
`FreezeForVoidAsync`) and it is refunded. Before this patch that turn counted 0.4 s and blue went on asking for 2.6 s
more - thirteen turns.

**Refuting myself.** Green's timer is overdue when the machine returns and its one statement normally lands inside
the 0.2 s. A stall of blue alone leaves green asking through it: it takes the lease during the stall. A slow
DATABASE is the case the patch was written for, and there the author's argument holds (see "could not break", 2).
So: a stall that begins in the few milliseconds a renewal is out, and a successor more than 0.2 s late after it.
It falls under the design's second accepted way ("mau moi khong hoi nhan trong 3 s", DESIGN:1173) - with the 3 s
down to one poll in this corner.

**Why the tests miss it.** `RoundDriverDrainDecisionTests.cs:204` jumps the clock while the drain SLEEPS;
`:226` delays a renewal 3.2 s and has the successor ask 0.1 s after the answer - inside the poll. (Its scenario cannot
happen with production's timings as written: a renewal is cut at 2 s; a turn of two queries reaches 4 s.)

**Red test (in words).** `:226` with `AskAs("host-green")` 0.3 s after the slow answer instead of 0.1 s: today "nobody
took", `FreezeForVoid` applied. Which answer is wanted is the lead's.

**Fix direction.** After a turn that counted more than two polls, require the answered turns after it to span one
acquisition period (`LeaseTiming.Acquire`, 1 s) before "nobody took": one second, not thirteen turns. The pinned
53.3 / 56.5 / 59.7 s do not move (on a slow database the turns are 3.2 s apart already). Or write the limit at
DESIGN:570.

---

### D5-3 [LOW] Up to a lifetime the acquisition is now as the renewal; past it they still disagree

**Where** (`f6cea90`) `Store:78` - `... AND l.expires_at > clock.at THEN l.acquired_at ELSE clock.at`; `Store:95-101` -
the renewal: "EXPIRED OR NOT ... the driver that was there goes on as the driver that was there"; DESIGN:755-756 -
one colour running, the lease lapsed, nobody else asked: the first renewal answered revives it "va van phai dong trong
luc do duoc dong tre, khong huy". READ.

**The sequence** (one colour; two faults, or one long one).
1. A game host starts (a restart of its container, round #S open, T ahead). Its ask is applied at s1 < T and not
   heard - the trigger of D4-1.
2. The database gives no answer for more than 10 s - the trigger of D2-S1. T passes.
3. First answer at s1 + 11 s: the row names this holder, expired -> stamped anew, after T -> `AbsentAtClose` -> the
   round is frozen and refunded (pinned: `TaiXiuRoundStoreTests.cs:323`, `RoundDriverClockTests.cs:138`).
The same process and the same outage with the first answer HEARD: its renewals fail, the first one answered revives
the lease under the same epoch and stamp, the round is closed late and played (pinned:
`Two_dead_connections_in_a_row...`). What decides is whether one answer arrived.

At exactly "a lifetime" the outcome also turns on a clock read before a lock wait (table below, interleaving b3): a
window of about one drain turn (0.2 s), bounded by the statement's 2 s.

**Refuting myself.** It is the lead's decision as written ("and has not expired"), told in the commit and pinned on
purpose; the direction is the safe one (a refund); with a second colour asking, a lapse of 10 s refunds the round
either way. Reported because the brief asked whether the fix "only makes acquisition consistent with renewal": it
does, up to the lifetime. A row that still names this holder id was taken by nobody else - which is all the renewal's
rule asks.

**Fix direction.** Either drop the expiry condition (then the two ways of getting one's own lapsed lease back agree,
and the third test of each pair changes its expectation), or one sentence in DESIGN 4.8, where the one-colour case
promises "closed late, not voided". The lead's.

---

### D5-4 [LOW] Tests of these commits that prove less than they say

1. **The switch reads' bound** (`45b00a8`). `BoundedStatementsTests.cs:82-123`, `:175-180`: a statement must end as an
   `NpgsqlException` around a `TimeoutException`, on a pool whose SERVER ends statements at 15 s (`:32`). `:91` pins
   `TaiXiuRoundStore.QuickStatement` = 2 s; `GameSwitchStore.Quick` (`Switches:77`) is a constant of its own, pinned
   by nothing. Surviving mutation: `Quick = TimeSpan.FromSeconds(14)` - both switch reads end by their own timeout
   before the server's 57014; green. "After their own two seconds" is "before fifteen" for the two reads this commit
   added (round 4: "within thirty"). One constant for both stores - or the switch's made visible and pinned as the
   store's is - closes it.
2. **Two acquisitions of one holder in flight** (`f6cea90`; the author: "by reading, NOT tested"). I get the author's
   answer by reading too - see the table, interleavings b1-b3 - but it rests on PostgreSQL's re-check of an UPDATE's
   target row with the CTE's row carried over, not read again [knowledge]. **Test in words** (PostgreSQL): green's
   acquisition made by hand on an owner connection in an open transaction (the store's statement, same holder id);
   the store's `TryAcquireLeaseAsync` for the same holder id started and seen blocked on it
   (`Backends.WaitForBlockedAsync`); the round's `closes_at` set between the two; commit. Expect: the second returns
   epoch + 2 of blue's, `acquired_at` = the first's, `FreezeMissedCloseAsync` refuses, `CloseAsync` applies. And the
   mirror with the round already past its close when the second is asked: it returns null AT ONCE (not blocked), and
   the row after the commit is the first's alone.
3. **The straddle** (`991d24b`). `TaiXiuRaceTests.cs:118-166` builds what the thousand rounds only hoped for, and what
   it asserts is real. It has 3 s of real time (`CloseInAsync(..., 3 s)`) to open a pool, lock a row and see a backend
   blocked; past that it fails with "Run it again" (`:146`). Honest, and the one test of these commits that can be red
   on a busy machine by design - on the VPS that runs CI beside staging.

Not found: an assertion of these commits that passes with its patched line reverted, beyond 1. The five changed
assertions (`QuickStatement + ConnectTimeout < SelfFence` -> exact sums 5, 7, 9; "eight turns / 16.8 s" -> "two turns
after the first / 4.2 s"; the two key lists; the probe "anywhere" -> refused; "clean while closed" + the notice) lost
nothing they rightly held, with one reading: what "eight turns" held against a host that did not run is held now for
the sleep only (D5-2).

---

### D5-5 [LOW] What these patches made false and left

- **The load tooling** (the author handed it over; it is still false in this tree). `deploy/scripts/load-verdict.py:
  400-404`: epoch not up by exactly one -> RED, "its acquisition time cannot tell", because "the acquisition time is
  the LAST acquisition's". `load-taixiu.sh:33`: "leaseAcquiredAtMs (when the lease was taken under that epoch)".
  RUNBOOK:1194-1196 the same. After D4-1 a switch that took the D4-1 road (first ask applied, not heard; second
  heard) ends with epoch + 2 and a stamp that IS the first acquisition's: the game did right, the verdict is RED. It
  fails safe; its reason is wrong. No false GREEN: with epoch + 1 there was one acquisition and the stamp is its own.
- **"At most a lease's lifetime, ten seconds"** (`Recon:285-288`, DESIGN:935-937). True of ONE unheard ask. A chain
  of them - each applied, none heard: COMMITs that take 2 to 4 s for a while - keeps the stamp from the first for as
  long as the chain lasts, each ask extending the lease it does not know it has. What follows is not an error: the
  idle check then reports a game that IS standing still, which before D4-1 it never did (the stamp moved every ask).
  And a diagnostic worth one line in the runbook: epoch climbing with `held_seconds` GROWING = acquisitions applied
  and not heard; epoch climbing with `held_seconds` reset = restarts (DESIGN:1107 says only the second).
- `backend/src/Platform.Infrastructure/Hosting/HostArguments.cs:41`: "as a command's own 'arguments I refuse'" - the
  game commands' is 4 since `58aed76`.
- `docs/NHAT-KY.md`, the entry's lesson: "`switch_unknown_to_driver` dung tru mot khoang vai mili-giay" - see D5-1.

---

## D4-1: who asks -> epoch, stamp, the round

One caller: `Driver:724`, reached only with `Lease` null (`Driver:722`). The holder id: `Driver:219`,
`Guid.NewGuid()` in a field initialiser of the driver, a singleton of the host
(`TaiXiuServiceCollectionExtensions.cs:36-45`); no constructor takes one; the only other `Guid.NewGuid()` near a
lease is the Double's `AskAs` (`Double:190`). READ. Two processes cannot share one.

| # | Who asks | The row it meets | Open round | Epoch | Stamp | The round |
|---|---|---|---|---|---|---|
| 1 | the SAME holder id (its first ask applied, not heard) | names it, unexpired | T between the first stamp and now | +1 | KEPT (the first ask's) | missed-close freeze refused, close applies: closed late, played |
| 2 | the same holder id | names it, EXPIRED | past T | +1 | new | close refused, frozen as missed: refunded (D5-3) |
| 3 | another holder id, same host (restarted container) | names the dead process, unexpired or not, offered or not | past T | +1 (host arm) | new | refunded |
| 3' | the same | the same | not yet due | +1 | new, <= T | goes on; closed at its time by the new process |
| 4 | another host | unexpired, not offered | any | - | - | refused; nothing changes |
| 5 | another host | unexpired, OFFERED, no open round past its close at the reading | open, not due | +1 | new = the reading, <= T | handed over; closed at its time |
| 6 | another host | unexpired, offered, an open round past its close | past T | - | - | refused; the old holder closes; then taken (round closed: settled only) |
| 7 | another host | expired | past T / not due | +1 | new | refunded / closed at its time |
| 8 | any | never taken (`holder_id` NULL, `expires_at` -infinity) | - | 1 | new (NULL = $3 is not true: ELSE) | - |

Interleavings under READ COMMITTED (G = green's holder; A1, A2 = its first and second ask, with clock readings c1 <
c2; blue = the old holder, epoch 7, its lease on offer; "visible" = committed). INFERRED from the statement and
[knowledge]: an UPDATE evaluates its WHERE on the visible row first and waits only for a row that passed; after the
wait it re-checks WHERE and recomputes SET on the new row version, with the `clock` row it already has (a CTE in FROM
is carried as a copied row, not scanned again).

| | State when A2 arrives | What A2 does | The row afterwards |
|---|---|---|---|
| a | A1 committed, unheard | alone, at once | c2 < c1+10: (G, 9, stamp c1, expires c2+10). c2 >= c1+10: (G, 9, stamp c2, c2+10) |
| b1 | A1 applied, COMMIT stalled; visible row = blue's, offered, unexpired; no open round past its close at c2 | passes on the visible row, waits for A1; re-checked on A1's row with c2: host arm true; c1+10 > c2 -> KEEP | (G, 9, stamp c1, expires c2+10), written at real time <= c2 + 2 s (its client gives up then; the cancel reaches a server that is alive) |
| b2 | the same, but an open round is past its close at c2 | fails its WHERE on the visible row: no row, AT ONCE, no wait | A1's alone once it commits: (G, 8, c1, c1+10); the next ask is "a" |
| b3 | the same, blue's visible lease expired at c2 (its renewals waited behind A1 for 10 s) | passes by the expired arm, waits; re-checked with c2 | KEEP iff c2 < c1+10: a window as wide as c1 minus blue's last renewal (one drain turn, ~0.2 s) in which a lease that became visible already expired keeps its stamp; else new stamp |
| c | A2 waits, its client gives up, the cancel arrives | cancelled, nothing applied | A1's alone |

- **An expiry in the past?** `expires_at` = the reading + 10 s, written after a wait of at most 2 s (the client's
  cancel) or 5 s (the role's `lock_timeout`, `V002_ledger_foundation.sql:74`, when no cancel arrives): no - at least
  5 s are left. Only a COMMIT that stalls 10 s makes a row VISIBLE already expired; it is then free for any host, and
  its own holder's next ask stamps it anew (2 above).
- **Kept "unexpired" by a stale clock?** Only b3: by at most the wait, only between one holder's own two statements.
- **Stamp without epoch?** Never: both are written by this one statement (`Store:77-79`); the renewal and the offer
  write neither (`Store:107-108`, `:125`).

## What I tried and could not break

**1. D4-1.**
- (a) The holder id - above.
- (b) "The process did not drive for 9 s, comes back, re-acquires with the stamp kept." It does not re-acquire: a
  process that holds a `Lease` object renews (`Driver:778`), and `Lease` goes null only in `GiveUp` (`Driver:646`),
  after a renewal the database REFUSED (`:508`, `:788`) or a standing read that names another holder or epoch (`:394`).
  A renewal never moved the stamp, before or after. So the fix adds one case and one only: `Lease` null AND the row
  naming this holder id, unexpired - an acquisition applied and not heard. In it the holder had the lease, in the
  database, from the stamp on; nobody else could close. The same "present" a self-fenced driver has always had.
- (c) Same host, another holder id: stamped anew (pinned on both sides). The dead process's unheard acquisition is
  the row it finds. A zombie statement of the dead process landing AFTER the new one's would put the dead holder back
  with an older reading; the new process loses the lease, takes it back by the host arm, stamp new: a refund at
  worst, and the same before the fix.
- (d), (e) A draining holder never asks: the step loop has ended before the drain's first turn (`Driver:328`,
  `:449-461`; a drain whose wait for it ran out throws at `:336` before any turn), and only the step loop acquires.
  For its own acquisition to un-offer its lease, a statement sent BEFORE the lease was heard of would have to be
  applied AFTER a later one of the same process was answered; both go for the same row lock in the order they
  arrived, so that needs the network to reorder two connections of one container. I could not build it.
- (f) Readers of (epoch, stamp): `PresentAtClose` / `AbsentAtClose` (`Store:1269-1272`) - asked under the epoch the
  driver holds (the second), the stamp the first's: right. The close's last statement (`Store:362-381`) fences the
  epoch; the stamp cannot have moved without it. `GameStanding.OnlyARefundIsLeft` (`TaiXiuRecords.cs:70-71`) - the old
  colour's last line now says "goes on there" of a round that does go on. The reconciler's idle check, `game-status`'
  `held_seconds`, the load tooling: D5-5. The first ask's lease object does not exist in the process; whatever is
  sent under the older epoch is refused (pinned, `TaiXiuRoundStoreTests.cs:289`).
- With D4-3: blue's turns cannot count while green's applied-and-uncommitted acquisition holds the row - each turn
  begins with a renewal, which waits behind it and runs out of its budget (`Unanswered`, the count starts again).
- A chain of unheard asks through which nobody drives and no other host can take the lease: the game stands for as
  long as COMMITs take longer than the statement's 2 s - as it did before the fix (the accepted D2-S2); the round
  past T is then closed however late, as under a self-fenced driver.

**2. D4-3.** Only answers count: a renewal refused ends the drain (`Driver:508-512`), anything thrown starts the count
again (`:523-531`), and `WaitedOut` is reached only after the renewal, the read, the offer and - for a round past its
close - a close the database refused (`:619-626`). A successor barred by `NoCloseOverdue` while the count completes:
only with the host's clock more than 5 s behind the database's, as in round 4; the end is then a close here, not a
refund. On a database whose COMMITs stall, blue's renewal holds the row for most of each turn and green's waiting ask
gets it at every commit: green is served first. At 1.9 s a statement (scripted model: a close 6, a settlement 12): the
stop that meets the round 7.9 s before its close reaches "nobody took" at ~38.7 s and its settlement would end at
~61.5 s: cut at 60 s; the round is left CLOSED, the last line is the Error "the drain ran out of its time", and it is
settled by the next host that takes the lease (a settlement asks no presence) - at a full stop that is whenever a host
starts again, stakes in escrow until then. The commit says so ("slower than that leaves the round closed"); the pinned
cases have 0.3 s to spare at 1.5 s. Left to nobody: no. The hole is D5-2.

**3. M4-2.** The status read takes no row lock and nothing but ACCESS SHARE on `game.lease` and `game.round`; the
`FOR UPDATE` is on the switch's row, which the opening statement (`Store:227`), the driver's read (`Switches:90`) and
the reconciler read without a lock: the driver waits on nothing of it. Two operators serialise (pinned: remove `FOR
UPDATE` and the second's UPDATE overwrites, `Before != After`, red). A status read that fails rolls the write back
and the command says "NOT known to be closed", exit 4: true. `tell_after_seconds` by status: open -> `closes_at` +
pay, closed / settled -> `closed_at` + pay, refunded or no round -> 0, + 2 s; an old host more than 2 s late (a close
or a settlement that drags) is read `false` at that instant - the page's other rule ("settled, age > 15") still holds
the operator. What is wrong is what the flag MEANS: D5-1.

**4. M4-3.** The notice: one Warning a game a run in the worker's log (JSON console; every 5 minutes,
`ReconciliationOptions.cs:9`), and on stderr of the one-shot (`load-taixiu.sh:250` appends it to the run's log);
exit code and stdout line unchanged (`load-taixiu.sh:254-259` reads both). Nothing pages for it, as nothing pages for
a violation: alerts are P7 (DESIGN 4.13). The missing switch row: Error every run and `reconcile` exits 1 - the load
tooling reads "false", which is right; only game 100 has a lease row (`V006:41`), and `V012` inserts its switch in the
transaction that makes the table, so a migrated database cannot be in that state. `format()` takes the operator's
name and note as arguments, not as its format.

**5. M4-10.** `deploy/compose.yml`: api (`:137`), game host (`:45`, both colours) and worker (`:178`) each ask
`--healthcheck` alone; postgres `pg_isready`; the migrator has none. `HostArguments` is used by the WORKER only
(`Platform.Worker/Program.cs:24`); the api and the game host still take the probe from anywhere among their arguments
(`HealthProbe.cs:14`, `Platform.Api/Program.cs:6`, `Platform.GameHost/Program.cs:5`) - unchanged, and they have no
commands. No script runs `game-switch` or `game-status` (`grep` over `deploy/`, `e2e/`, `tools/`: the label table of
`tools/test_worker_commands.py` only); `e2e/run.sh:167, 248` read the stdout of two other commands; `reconcile` keeps
0 / 1 / 2 and its caller reads the words too. Nothing reads a stale code. (The lead's staging drill prints the codes
and asserts none: "an unknown game" will print 3.)

**6. M4-5, D4-7, D4-2, D4-5, M4-8.** `KeyAppliedByAnotherAttempt` for a key that is not applied: the catch
(`PostgresLedger.cs:589`) is inside `transactionId is null` (`:576`) - the claim's `INSERT ... ON CONFLICT DO NOTHING`
returned no row, which it does only for a conflicting row that is committed (it waits for one in progress, and that
wait's failures are the "held" of `:567-573`); no path enters it otherwise. It is the rule for every failure the
ledger calls transient; a failure that is not (a permission, an internal error) still leaves raw - and the writer's
premise covers that one as round 4 said. D4-7: HTTP 503, `{"status":1,"data":{"message":<busy>}}`, the detail in the
log only; never 500 or 503 in the body; an unknown token is still status 500 in HTTP 200. D4-2: the three sums are
pinned exactly (5, 7, 9), which holds more than the `<` it replaced; the two scripted tests end the dead call
themselves, so they pin the driver's side of the arithmetic, not Npgsql's.

**7. T-10.** `Double:451-487`: counted in once (`Wait`'s constructor, before the first await), out once (`Over`,
an interlocked exchange) - by the token's callback or by the wait's end, whichever is first, and the end counts out
BEFORE it gives the registration up. A token cancelled before the registration: the callback runs in `UnsafeRegister`,
the delay is born cancelled, the `finally` is a no-op. Counted out twice: not possible. The other direction - the
stage moving the clock while a loop works - needs `Asleep + Waiting` to reach the number of loops with one of them
running: a loop counted out and not yet asleep makes the sum one short, and nothing else adds to either counter (a
budget's timer carries a `CancellationTokenSource`, not a `Task`: `StagedClock.cs:49`; a `Delays` wait is the loop's
own). `Dead` calls: counted out under the gate, the list cleared. I found no second window, and nothing of the
driver's in this race.

## Suspicions I could not settle by reading

1. That a CTE's row is carried, not read again, when an UPDATE re-checks a row that changed under it (interleavings
   b1, b3). The test of D5-4, 2 settles it.
2. How long a COMMIT of `game.game_switch` takes on the VPS while a deploy builds images on the same disk: it sizes
   sequence B of D5-1.
3. How fast a successor's ask lands after the whole machine returns from a stall (D5-2): a `docker pause` of both
   colours and postgres for 3 s during the wait, on staging, would say.
