# P5.6 round 4 — the money-path patches of round 3, and the operator's switch (adversarial review, read-only)

Tree `C:\SourceCode-h`, branch `p5/review-fixes-r2`. Subject: `git diff de158c6...3a71a74` (the eighteen commits named in the
brief), my part only: the bet writer and the ledger's "outcome unknown" (A), the operator's switch outside the driver's loop (B),
the migrator's three sentences (C), and the tests of those commits (T). Nothing was built, run, edited or committed; no
`git fetch/pull/push`; no configuration or secret was opened (`deploy/compose.yml` was read for its service names and its
`depends_on`; nothing of it is quoted).

**The worktree moved while I read.** At my first command HEAD was `3a71a74`; later it was `4abfb31` ("Merge branch 'main' into
p5/review-fixes-r2", main = `5982fda`). Every file of my part is byte-identical in both (`git diff --stat 3a71a74 4abfb31 --
<paths>` shows only `CLAUDE.md`, five glossary lines). Line numbers below are of that tree. `git diff main...HEAD` no longer
means the reviewed diff: use the two commit ids.

Marks: **[READ]** = read in the tree at the cited line. **[INFERRED]** = follows from what was read, not executed.
**[knowledge]** = from memory of PostgreSQL / Npgsql / Docker, not executed here.

Short names: **LEDGER** = `backend/src/Platform.Infrastructure/Ledger/PostgresLedger.cs` · **ILEDGER** =
`backend/src/Platform.Core/Ledger/ILedger.cs` · **WRITER** = `backend/src/Platform.GameHost/Games/TaiXiu/BetWriter.cs` ·
**CMD** = `…/Games/TaiXiu/TaiXiuCommands.cs` · **VIEW** = `…/Games/TaiXiu/TaiXiuRoundView.cs` · **NARR** =
`…/Games/TaiXiu/TaiXiuNarrator.cs` · **WATCH** = `…/Games/TaiXiu/TaiXiuWatcher.cs` · **STORE** =
`backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs` · **SWITCH** = `…/Infrastructure/Games/GameSwitches.cs`
· **GCMD** = `…/Infrastructure/Games/GameCommands.cs` · **RECON** = `…/Infrastructure/Reconciliation/LedgerReconciler.cs` ·
**V012** = `…/Persistence/Sql/V012_game_switch.sql` · **RUNBOOK** = `docs/VAN-HANH.md` §15 (lines 1560-1604) · **DESIGN** =
`docs/THIET-KE-P5.md` · **ROLLOUT** = `deploy/scripts/rollout.sh`.

---

## Verdict

1. **Money: I could not break it.** No sequence found in which these patches create, lose or double-take a coin, and none in
   which a bet is in the round and its player is told it is not. `Cause` is true where it matters and the writer reads it the
   safe way; every resend now ends with its round, by a read that is sealed by row locks, not by timing.
2. **The switch's code holds; what is written around it does not, in two places (MEDIUM).** The post-deploy probe proposed in
   DESIGN §4.14 fails on every healthy production as written, and the runbook's "limits" name a rollback the gate refuses while
   leaving out the one state in which `game-switch close` answers `changed:true`, exit 0, and the game goes on.
3. **The rest is LOW**: a forgotten pause is "clean" to the reconciler for ever; the late-bet path can drop a refund notice;
   M3-4 was applied to one of the ways its read fails; the rename did not reach P6's frozen contract; and some tests prove less
   than their names.

## Findings

| Id | Sev | One line |
|---|---|---|
| M4-1 | MEDIUM | DESIGN §4.14: `lease.holder_host` is a container id, not `platform-gamehost-green-1`; the proposed probe's `test("gamehost")` fails on every healthy deploy |
| M4-2 | MEDIUM | RUNBOOK limits: the rollback it warns of is refused by the gate; the state that does occur (V012 applied, old game host driving: the first rollout, or one that stopped half-way) is not described — there `game-switch close` says `changed:true`, exit 0, and rounds keep opening; "stop its host" has no command |
| M4-3 | LOW | A game left closed for a day — or with no switch row — is reported by no check: the reconciler says "clean"; the only trace is one log line per host start |
| M4-4 | LOW | The late-bet answer (M3-2) re-subscribes the zone: the old watcher is disposed with what waited in it — a KEPT refund notice (E8-i) is lost for good; the bettor of a refunded round is told nothing |
| M4-5 | LOW | M3-4 covers the cancelled read only: the same read failing by 55P03 / 57014 / a lost connection still surfaces as `LedgerUnavailableException` — "was not applied" — for a key the call has just found applied |
| M4-6 | LOW | The rename stopped at this branch: `TableStoreContract.cs:82-86` (P6.0c, a FROZEN seam) defines `Unknown(bool CommitSent)` "as `LedgerOutcomeUnknownException.CommitSent`" — a member that no longer exists, and the two-valued flag M3-4 retired |
| M4-7 | LOW | Residue of M3-2: a resend answered `AlreadyApplied` across the close still goes out as frame 1000; and the fate read that gates every resend keeps the pool's 30 s command timeout ("answered at once" is 33 s on a dead connection) |
| M4-8 | LOW | Tests: the reworked race test no longer shows a two-sided race; `FOR UPDATE` of the switch, "BetTaken is not called", the worker's two wrappers and the runbook's own lines are pinned or run by nothing; the socket test's zone never subscribed |
| M4-9 | LOW | The migrator's three sentences are true against ROLLOUT as merged — with three caveats (postgres comes first; the message is unconditional; nothing has run it on real Compose yet); the test pins the text |
| M4-10 | LOW | Small: V012's migration id is dated tomorrow; `--healthcheck` anywhere in the arguments turns `game-switch` into a health probe (exit 0, nothing written); `docker exec`'s own exit 1 reads as "unknown game"; C-2 was queued as "starts paused" and V012 inserts Tài Xỉu OPEN; the probe is in no script |

---

## M4-1 [MEDIUM] The status example and the proposed probe assume a host name production does not have

**Where**
- DESIGN:989 — the example answer of `game-status`: `"holder_host":"platform-gamehost-green-1"`.
- DESIGN:999-1001 — "Thăm dò sau triển khai (đề xuất cho script triển khai)", line 2:
  `jq -e '.switch.open and .lease.held and (.lease.holder_host | test("gamehost"))' … || fail "the game is closed, or nobody drives it"`.
- `backend/src/Platform.GameHost/Games/TaiXiu/RoundDriver.cs`:221 — the lease's host is `Environment.MachineName` [READ].
- `deploy/` — no `hostname:` and no `container_name:` in any compose file or script (`grep -rn hostname deploy/`: nothing) [READ].
- [knowledge] Docker gives a container its short id (12 hex characters) as host name unless told otherwise. The repository's
  own round-2 review says the same of this row: `docs/soat/p5/r2-driver.md`:294, "`holder_host` = blue's container id".

**Sequence** — the lead copies the three probe lines into the deploy script, as the section invites. Every rollout: the new
colour takes the lease; `game-status` prints `"holder_host":"3f9c1a…"`; `test("gamehost")` is false (no hex string contains
"gamehost"); `jq -e` exits 1; the rollout ends in "the game is closed, or nobody drives it" — on a healthy game, after the
colour switch, at the point where nothing can be taken back. Put into ROLLOUT, staging (which runs the same script) shows it
first, and that is the only fence; put into `deploy.sh` alone, production is the first to run it.
The same line also fails a deploy made on purpose with the game paused (`.switch.open` false) — the use the switch was built
for ("trước một lần bảo trì"); that one is a decision, not a slip, and should be written as one.

**Why the tests miss it** — `GameSwitchTests.The_status_command_prints_one_line…` names its hosts itself (`"host-blue"`,
`GameSwitchTests.cs`:298); nothing runs `game-status` in a container, and the probe is text.

**Red test (in words)** — on staging, after a rollout: `docker exec <project>-worker-1 dotnet Platform.Worker.dll game-status
100`, and assert the probe's three `jq` lines exit 0 on it. Today line 2 exits 1.

**Fix direction** — drop the host-name test (`.lease.held and (.lease.offered | not)` says "somebody drives"), or compare
`holder_host` with `docker inspect -f '{{.Config.Hostname}}'` of the colour the state file names — which also proves it is
the NEW colour. Correct the example. Decide and write what the probe does when the switch is closed on purpose.

**Confidence** — high that the code writes `Environment.MachineName` and that nothing sets a host name; the value itself is
[INFERRED]: one `SELECT holder_host FROM game.lease` on staging settles it.

---

## M4-2 [MEDIUM] The runbook's limits describe a rollback that cannot be made, and leave out the state in which the switch does nothing

**Where**
- RUNBOOK:1601-1602 — "Lùi game host về bản cũ hơn (`tools/vps.sh rollback`) thì mã cũ không biết công tắc và mở ván bình
  thường: cần game đóng trong lúc đó thì phải dừng host của nó." The same in DESIGN:1007-1010.
- `tools/vps.sh`:256-258 — a rollback passes `--knows <the migrations the target commit has>`; `deploy/scripts/stage-gate.sh`:
  153-169 — "refused: production's database has applied migration(s) commit … does not know" [READ]. Once V012 is applied, no
  commit from before it can be rolled back to: the sentence warns of a path the tooling closes.
- ROLLOUT:52-63 (the migrator, alone), :69 (`api worker caddy`), :75 (`gamehost.sh deploy`) — between :52 and the end of :75
  the database HAS V012 and the game host that drives is the OLD one, which has no condition in its opening statement.
- GCMD:63-78 — the command answers from the row alone; SWITCH:124-159 — `game-status` reads the switch, the lease, the round:
  nothing in either says whether the lease's holder reads the switch.

**Sequence 1 — the first deploy, an operator in a hurry.** The rollout has passed line 69 (the new worker runs, so
`game-switch` exists) and is waiting on the new colour. Something looks wrong; the operator follows §15:
`docker exec platform-worker-1 dotnet Platform.Worker.dll game-switch 100 close --by hung` → `{"game":100,"changed":true,…}`,
exit 0. The old colour opens the next round, and the next. `game-status` shows `"switch":{"open":false…}` beside rounds whose
`sid` climbs. When the new colour takes the lease it honours the row: the game stops, after a deploy that reports success
(`verify-revision.sh` checks images, not the game) — and the reconciler is silent, because the switch is closed (M4-3).

**Sequence 2 — the rollout stops between the migrator and the colour switch** (the new colour never becomes healthy:
`gamehost.sh` removes it and leaves the old one, RUNBOOK's deploy section). Production now runs V012 + the new worker + the old
game host until a later deploy succeeds; `production.commit` says `unknown <commit>`; the rollback to the commit that was
running is refused (the gate above). In that state the switch does nothing, for as long as it lasts — and the page an
operator has open says so only under a heading about rollbacks.

**What softens it** — the page's own check ("chờ tới khi `game-status` cho `settled`/`voided` với `age_seconds` > 15",
RUNBOOK:1579-1580) does expose a pause that did not take: the round never ages. And in the case C-2 was raised for — the NEW
code misbehaving once it drives — the switch works, because the new colour is the one that reads it.

**What is missing at 3 a.m.**
- The sentence: "until the first rollout that carries V012 has finished its colour switch, the switch does nothing — the old
  game host does not read it; `changed:true` then only says the row changed."
- The command for "dừng host của nó": which container (the colour in `/home/deploy/deploy-state/platform-gamehost.env`), with
  what (`docker stop -t 90 …`, as `gamehost.sh`:146 does), and what it does to the open round (refunded unless within 8 s of
  its close) and to the players (sockets closed, nothing to reconnect to).
- That after this deploy there is no way back to the previous commit: the gate refuses it. The switch is the substitute; the
  page should say so instead of naming `tools/vps.sh rollback`.

**Red test (in words)** — `tools/test_worker_commands.py`-style: the runbook's rollback sentence names a command; a test that
runs `stage-gate.sh --knows <migrations of a pre-V012 commit>` against an `APPLIED_MIGRATIONS_CMD` that lists
`20261011000000_GameSwitch` and asserts "refused" documents the fact the sentence contradicts. For sequence 1: on staging with
`--upgrade-from`, close the switch after the migrator step and assert `game-status`' `round.sid` still climbs before the colour
switch and stops after it.

**Confidence** — high (all of it read).

---

## M4-3 [LOW] A forgotten pause, and a missing row, look healthy

**Where** — RECON:305-308: the "no round is live though a host holds the lease" check now also requires `sw.open` and a switch
changed more than 60 s ago; RECON:261-270 (a LIVE round past its schedule) is unchanged and needs a live round.
`RoundReconciliationTests.A_game_closed_by_its_switch_is_not_reported_for_having_no_round` (:457) pins it with the switch aged
a day: `report.IsClean`.

**Sequence** — an operator closes game 100 for "15 minutes" and goes home. Next day: every reconciliation run is clean; the
driver wrote one Information line when its wait began (`RoundDriver.cs`:924-934, 1105) and nothing since; a host restarted
meanwhile wrote it once more. Nothing periodic says the game is off. The same for a database whose row is gone (deleted by
the owner; a hand-made database): RECON's `EXISTS` is false ⇒ silent; the driver says it once per start, at Error (:928,
:1108); `game-switch 100 open` cannot repair it (exit 1, "a game gets its row from the migration", GCMD:63-68) and the
runbook has no line for that.

**Not broken** — closed while a round is live and stuck: RECON:261-270 fires (pinned:
`A_round_stuck_live_is_reported_under_a_closed_switch_too`). `changed_at` is the database's clock in both writers
(V012:30-31 `now()`; SWITCH:99 `clock_timestamp()`), compared with the reconciler's `now()`. A repeated `open` on an open game
does not move `changed_at` (SWITCH:89-93), so the grace cannot be renewed by repeating the command.

**Fix direction** — one line in the reconciliation's report for every closed switch — "game 100 is CLOSED by hung since … (23 h):
bảo trì 15 phút" — as a notice below a threshold and a violation above it (the owner picks the threshold); a game with a lease
row and no switch row is a violation at once.

---

## M4-4 [LOW] The late-bet answer re-subscribes the zone, and a refund notice that waited is lost for good

**Introduced by** `f98f09b` (M3-2): CMD:84-92 answers a bet learnt after its round with
`new TaiXiuSubscribeCommand(narrator).HandleAsync(request, …)`.

**Where**
- CMD:144 → NARR:181-194 `Watch`: a NEW watcher, `zone.Watch(watcher)`.
- `backend/src/Platform.GameHost/Realtime/SocketSession.cs`:1018-1026 — the zone's former watcher of the plugin is replaced and
  `Dispose()`d.
- WATCH:244-260 — `Dispose` clears `_waiting`: everything narrated and not yet taken, the KEPT frames included.
- NARR:812-840 `TellVoid` — a bettor whose zone is watching is REMOVED from the refund's `Owed` set (:829-832) and the notice is
  offered to its watcher, `kept: true` (:839). NARR:299-315 — a later snapshot adds the notice only for players still in `Owed`.
- The bet command runs on the socket's work loop and awaits its batch there (CMD:82-83); a watcher's frames are taken by a
  work item of the same loop (WATCH:363-376 → `SocketSession.cs`:1031-1032, taken at :822-826). So while a bet waits, NOTHING
  narrated reaches that zone: it all waits in the old watcher.

**Sequence** (a database outage across a close; or a stop with nobody to hand to)
1. T − 0.2 s: player P (zone watching, as every real client is: it sends 1005 after its minigame LogIn) bets on round R. The
   batch's COMMIT lands; its answer is lost. `mayBeApplied` is set. P's socket loop is held by the bet.
2. R is frozen and refunded (1 → 5 → 4) inside one read interval of the view; P's stake is back in its wallet.
3. The view reads R as `Voided`. The narrator (NARR:606-607 → 732-738 → `TellVoid`): P bet in R and its zone watches ⇒ P is
   taken out of `Owed`; the notice "Phiên #R đã bị huỷ… Tiền cược đã được hoàn lại." waits, kept, in P's watcher W1.
4. The same read cuts the writer's pause (WRITER:390-392); the fate read: round not open, the bet is in it ⇒ taken,
   `AfterItsRound`. CMD:91: a new watcher W2 replaces W1; W1 is disposed; the notice is gone.
5. The snapshot (asked): the round shown is refunded ⇒ no bet in it; `owes` is true but P is no longer in any `Owed` ⇒ no
   notice. P is told nothing: no "Đặt cược thành công!" (correctly), and no refund notice. Its balance went down and came back.

Which of steps 3 and 4 comes first is a race of two single reads (the narrator's `ReadPositionsAsync`, the writer's fate);
when the view sees `Voiding` in a read of its own first, step 4 runs before the notice is told and the notice then reaches W2.
No coin moves. Before M3-2 the late answer was frame 1000 with no re-subscription, and W1 kept its notice.

**Also by construction, not a defect** — the bettor's own 1004 + 1003 that waited in W1 are dropped too; any snapshot drops
them (`Shown`, WATCH:139-151). So a late bettor whose round CLOSED sees, when the narrator told the close first, a 1005 with
`gS` 3: the dice at once (about 6 s before the others), no "Trả Tiền Cân Cửa.", no "+N" (the client's `win_amount` is set by
1004 only — `TaiXiuGameView.ts` `updateResultMoney`/`showResult`, read in `C:\SourceCode\Client`). DESIGN §4.5 says "no toast";
it does not say "the dice early".

**Why the tests miss it** — `SocketProtocolTests.A_bet_found_taken_once_its_round_has_closed…` (:2690): its socket never sends
1005, so there is no former watcher, and its round closes — no refund.

**Red test (in words)** — the same socket test, with the zone subscribed first and the scripted round shown `Voided` (positions
holding the player); hold the fate hook until the narrator has told the void (a hook on `ReadPositions`), then answer "taken".
Expect, after the 1005, `[5,{"cmd":1,"mgs":"Phiên #1 đã bị huỷ…"}]`. Today: nothing follows the snapshot.

**Fix direction** — answer through the zone's EXISTING watcher when it has one (its snapshot, read "as asked"), so what is kept
stays kept; watch anew only when the zone does not watch. (For the narrator's owner: an ordinary 1005 sent while a kept notice
waits has the same shape; the late path makes the wait certain.)

---

## M4-5 [LOW] M3-4 was applied to one of the ways its read fails

**Introduced by** `4d681f4` — LEDGER:584-594 catches `OperationCanceledException` only.

**Where** — the claim found the key held by a COMMITTED transaction (`transactionId is null`, LEDGER:576-578);
`LoadAppliedAsync` (LEDGER:693-744) then fails with 55P03 (the runtime role's `lock_timeout` 5 s,
`V002_ledger_foundation.sql`:74), 57014 (`statement_timeout`), or a connection lost mid-read. None is caught at :589; all reach
`WithRetryAsync` (LEDGER:505-509) as transient ⇒ `LedgerUnavailableException`, whose message is "Ledger transaction '…' was not
applied: the database is unavailable" (ILEDGER:191-192) and which the writer counts as "applied nothing" (WRITER:421-422).

**Why it is the same finding** — round 3's M3-4: at this site "this call sent no COMMIT" was literally true and threw away the
one thing the ledger knew. The fix makes the cancellation say `KeyAppliedByAnotherAttempt`; a lock timeout or a dropped
connection at the same statement still says "not applied". And the caller's token is the rare way for this read to fail: for
the bet writer it is the host stopping; a 55P03 or a reset is what a database in trouble produces.

**Reachability** — as round 3 said of the original: by the writer's premise an attempt cannot meet an applied key without an
earlier attempt having been told `CommitUnanswered`, so `mayBeApplied` is already set and nothing is answered wrongly. The
safety is again the premise, not the signal — which is what M3-4 set out to end.

**Why the tests miss it** — `FailureSemanticsTests.Retry_cancelled_while_it_reads_what_another_attempt_applied…` (:112) holds
`ledger.entry` under ACCESS EXCLUSIVE and cancels the retry's token as soon as it is seen waiting, before the 5 s.

**Red test (in words)** — the same test through a pool whose `lock_timeout` is 1 s (`Options = "-c lock_timeout=1000"`, as the
"impatient" source of the class's first test, `FailureSemanticsTests.cs`:43) and no cancellation: expect
`LedgerOutcomeUnknownException { Cause: KeyAppliedByAnotherAttempt }`; today `LedgerUnavailableException`.

**Fix direction** — at LEDGER:589 catch what `WithRetryAsync` would call transient as well (`NpgsqlException` when
`IsTransient`, `TimeoutException`) and say `KeyAppliedByAnotherAttempt`. (CLAUDE.md §4: "vá một chỗ ⇒ quét mọi chỗ cùng hình dạng".)

---

## M4-6 [LOW] The flag lives on in P6's frozen contract

**Where** — `backend/src/Platform.Infrastructure/Tables/TableStoreContract.cs`:82-86 (came in with the merge `3196a82`; frozen by
`backend/tests/Platform.Architecture.Tests/FrozenSeams/TableStoreContract.frozen.txt`:18):

```
/// <param name="CommitSent">
/// As <see cref="LedgerOutcomeUnknownException.CommitSent"/>: true when THIS call sent a COMMIT that has no answer;
/// false says only that this call sent none — the key may still be applied by an earlier attempt.
public sealed record Unknown(bool CommitSent) : MoneyOutcome<TDone, TRefusal>;
```

`LedgerOutcomeUnknownException.CommitSent` does not exist on this branch (ILEDGER:171-185: `Cause`). The build does not notice
(no project generates documentation, so the `cref` is not bound: `backend/Directory.Build.props`, no
`GenerateDocumentationFile`) [READ]. `docs/THIET-KE-P6.md`:611 names `Unknown(CommitSent)` too (in the tree as merged at
`4abfb31`; the source file and its frozen copy are already there at `3a71a74`).

**Why it matters** — P6's store, not yet written, must fold three causes into this bool. Folding
`KeyAppliedByAnotherAttempt` into `false` rebuilds M3-4 one layer up, in the contract every card game's money goes through;
and the seam is frozen, so the natural fix needs the lead.

**Other callers of the ledger, as asked** — none reads `Cause` or read `CommitSent`: `PostgresIdentityService.cs`:594-606 (the
sign-up grant: the same key again, on the type alone), `RoundDriver.cs`:637-638 (`Passes`: a drain's turn taken again, on the
type alone). The harness transfer, the settlement and the void let the exception through to those two. The rename changed what
none of them does [READ: `grep` over `backend/src`, `e2e`, `tools`, `deploy`].

---

## M4-7 [LOW] What M3-2 and M3-3 left

**(a) Frame 1000 can still follow the close.** WRITER:280-288: the round is asked, answers "open", and the batch is POSTED;
STORE:702-704: the ledger says `AlreadyApplied` and the bets are read back; WRITER:344: `AfterItsRound: read` is false ⇒ CMD:94-105:
`BetTaken` and frame 1000. If the close commits between the ask and the read-back — five small statements — the player reads
"Đặt cược thành công!" a few milliseconds after the round closed. It lands on the right round (the client shows R for the 15 s
of its result) and always before that zone's 1004 + 1003, which wait behind the bet on the socket's loop: nothing is painted
wrongly. To land on R + 1 — round 3's harm — the post would have to take 15 s and still ANSWER: a database alive and that slow
(a dead connection ends in an exception, and the next attempt is the fate read). `BetTaken` then plants nothing (see A5). The
flag is decided by WHICH CALL answered, not by what the round was when the receipts were read: `ReadAppliedBatchAsync`
(STORE:872-894) could return the round's status in the same statement, as the fate read does.

**(b) The read that gates every resend is not bounded.** STORE:912 uses the pool's 30 s command timeout; the five single-row
statements of the driver's turn and the switch's read were given 2 s by `37e249c` (`BoundedStatements`). On a connection dead
without a reset the fate read costs 30 + 3 s — per try, with every bet of the host behind it — where the comment promises the
answer "when the round is SEEN to be sealed" (WRITER:55-57). It is one row by key and at most 256 by request id.

---

## M4-8 [LOW] Tests: what they do not prove

- **`TaiXiuRaceTests.A_thousand_rounds_raced_by_close_and_void…` — weakened in one respect** (`40fb2d4`/`4449e19`, the
  driver's commits; asked under T). Before: every round was due, both statements were eligible, 1,000 real races, and
  "both orders happened". Now (:58-88) a third is due (only the close can apply), a third is not (only the freeze), and a third
  is "on the edge" — but nothing asserts that the edge third ended BOTH ways, or that any round had the two statements
  overlapping: `closes >= Rounds/3 && voids >= Rounds/3` is satisfied by the two deterministic thirds alone. What still
  keeps a close and a freeze from both applying is the row lock and `status = 1`, re-checked after the wait; a mutation of
  either is caught only by an edge round that happens to straddle its close time, and the test cannot say whether one did.
  *Add:* count the edge rounds by outcome and require both; or one deterministic straddle (the close's claim held, the freeze's
  clock read before the close time).
- **`GameSwitchStore.SetAsync`'s `FOR UPDATE` (SWITCH:77)** — remove it and every test of `GameSwitchTests` passes: none runs two
  commands at once. Without it two operators closing together both write (`changed:true` twice; who and when are the second's)
  — "asked for the state the row already has, it changes NOTHING" is proved for one caller.
- **"`BetTaken` is not called for a late bet"** (the commit's stated reason) — [INFERRED] calling it before CMD:91 leaves the
  socket test green: its scripted position holds the same stake with a refund, so nothing is planted.
- **The worker's wrappers and the runbook's lines** — `GameSwitchCommand.RunAsync` / `GameStatusCommand.RunAsync` (the
  environment's configuration, "no logging provider: stdout carries the answer alone", `args[1..]`, the 30 s) are executed by no
  test, and no script runs either command (`tools/test_worker_commands.py`:85-88 accepts the runbook as the asker). The
  composition is `E2eMarkTestAccountCommand`'s, which the harness does run — so I expect it to work; but the first time the
  operator's exact line runs will be in production. One `game-status 100` in `stage.sh` proves the line, the label and the
  JSON together.
- **`LiveMigrationTests`:178** asserts that the message ENDS with the sentence: it pins the text. The sentence's truth is
  `tools/test_rollout.py`'s (the order of ROLLOUT's commands) and the staging drill's, not yet run (`docs/soat/p5/findings.md`:
  370). A rollout that went back to one `up` leaves this test green and the sentence false again.
- **Changed tests that were NOT weakened**: `Assert.Empty(Fates)` → `[false]` (the behaviour changed: one ask before the one
  resend, answered "open"); the two escrow assertions now `null` (stronger: "never there" ≠ "emptied"; all 19 callers assert a
  number or `null` explicitly, none maps a missing account to 0); `CommitSent` → `Cause` (stronger: each names one of three);
  `RoundReconciliationTests.PlayAsync` ageing the switch by a day (needed: the tests that expect a report would be silenced by
  the grace of a row their database made a second ago; the tests that expect silence would pass for the wrong reason).

---

## M4-9 [LOW] The migrator's three sentences (`a2f84b2`)

| Sentence | Against ROLLOUT / compose as merged |
|---|---|
| `LiveMigration.cs`:16-17 — "a failed migrator stops the rollout before ANY service is recreated (… runs it alone, first)" | True of everything that serves players: ROLLOUT:52 `up -d --no-build --no-deps migrator`, :57 `docker wait`, :58-63 `exit 1`, before :69. Not literally "ANY … first": ROLLOUT:41 brings `postgres` up before it, and that `up` recreates postgres when its definition changed |
| `LiveMigration.cs`:102 — "The services that were running go on running on the schema they know." | True under ROLLOUT. Unconditional in the message; under a plain `compose up` (compose.yml:27-29) the old api and worker are stopped first — which the third sentence says and this one does not. "The schema they know" includes the migrations applied before the one that gave way (the message says so two sentences earlier) |
| `Platform.Migrator/Program.cs`:12-13 — "stops the rollout before any service is recreated (rollout.sh reads this exit code); under a plain `compose up` it keeps the dependent services from starting" | True: :57 reads the container's own exit code; `depends_on … service_completed_successfully` |

Nothing has shown it on real Compose yet: `migrator-drill` and `--old-order` are "preconditions of deploy 2", not run
(`findings.md`:370). The test pins the wording (M4-8).

---

## M4-10 [LOW] Small

- **V012's id is in the future.** `20261011000000_GameSwitch`; the clock here is 2026-10-10 07:01 UTC. A migration written
  today on another branch with a true timestamp sorts BEFORE V012: on a fresh database it runs first (P6's own migration must
  insert a row into `game.game_switch` — "relation does not exist"); on production, where V012 is already applied, it runs
  after. CI catches the first case; the two orders differing between a fresh database and production is the trap.
- **`--healthcheck` anywhere.** `HostArguments.cs`:44: `game-switch 100 close --by hung --note --healthcheck` runs the health
  probe — exit 0, no JSON, nothing written. An absurd note; but exit 0 is "done" in the runbook.
- **Exit 1 has two meanings.** RUNBOOK:1597: "1 = game không có trong DB". [knowledge] `docker exec` itself exits 1 when the
  container is not running or does not exist (a worker being recreated by a deploy). The text on stderr differs; a script
  that branches on the code does not see it.
- **"Starts paused".** `findings.md`:76 queued C-2 as "operator pause (DB flag, starts paused), post-rollout probe, runbook
  page". Delivered: Tài Xỉu's row OPEN (V012:30-31; the game is live — DESIGN §4.14 argues it), new games closed; the probe as a
  proposal in a document (M4-1); the page. Stated for the lead to confirm, not as a defect.
- **What stderr carries on failure.** `DatabaseErrors.Describe` prints the exception's and its inner's message: a host and
  port ("Failed to connect to …:5432"), or the role's name in a 28P01. No password, no connection string. stdout stays empty.
- **One role.** `platform_app` — the api's, the worker's and the game host's — may UPDATE `open, changed_at, changed_by, note`
  (V012:36): a compromised api can close a game, re-open one an operator closed, sign either with any name, and set
  `changed_at` ahead of the clock (which silences RECON:305-308 for an OPEN game). It can neither add, remove nor rename a row
  (pinned, four statements). The design accepted one role; the fact, as asked.

---

## Every throw site of `LedgerOutcomeUnknownException` (merged tree; `git grep` over `backend/src`: no other)

| # | Site | When | Cause given | Is it true there? | What the writer concludes | Pinned |
|---|---|---|---|---|---|---|
| 1 | LEDGER:567-573 | the claim (`INSERT … ON CONFLICT DO NOTHING`) ended in `OperationCanceledException`, 55P03 or 57014 | `KeyHeldByAnotherAttempt` | "This call applied nothing": always. "Another attempt holds the key and has not ended": NOT always — the holder may have committed a moment before the throw; a token cancelled before the statement was sent, a 55P03 on the table itself, a `statement_timeout` say nothing of any holder; the key may be long applied. It is "this call did not get past its claim" | nothing new (WRITER:421-422) — correct for exactly that reason | 2 tests (`FailureSemanticsTests`:49, :95) |
| 2 | LEDGER:589-593 | the claim returned no row; reading what was applied was CANCELLED | `KeyAppliedByAnotherAttempt` | Yes. No row is returned only once the conflicting row is committed (READ COMMITTED; no BEFORE trigger on `ledger.transaction` — `V002`:417-418 is a deferred AFTER constraint trigger); "applied" may be with another intent, which the enum's text says | may be applied | 1 test (:112) |
| 2′ | — (LEDGER:505-509) | the same read failed by 55P03 / 57014 / I-O | *not this exception*: `LedgerUnavailableException` | No — M4-5 | applied nothing | none |
| 3 | LEDGER:708-718 | the claim conflicted and no committed row is found | `KeyAppliedByAnotherAttempt` | As far as anything can be said of a case that cannot happen: the conflict proved a committed holder | may be applied | 1 test (the seam) |
| 4 | LEDGER:642-647 | anything `CommitAsync` throws but an `LDG` | `CommitUnanswered` | Conservative: also when the COMMIT was answered with an error that rolled back (a class-23 at COMMIT), or never left | may be applied | 4 tests |

Beside them, unchanged: LEDGER:636-640 (`LDG` at COMMIT ⇒ invariant violation, rolled back); LEDGER:505-509 (transient before the
COMMIT ⇒ unavailable); a cancellation between the claim and the COMMIT reaches the caller raw. Nothing between the ledger and
the writer wraps the exception: LEDGER:257-269 unwraps `WorkFailedException` only; STORE:706-709 catches `NothingTakenException`
only; the store is registered undecorated (`TaiXiuServiceCollectionExtensions.cs`:21).

---

## The first deploy, step by step (ROLLOUT on this branch; production runs an older version)

| Step | ROLLOUT | Schema | api / worker | Game host that drives | The switch |
|---|---|---|---|---|---|
| 0 | :29-39 images built | old | old / old | old colour | no table |
| 1 | :41 `up --wait postgres` (recreated only if its definition moved) | old | old / old | old | — |
| 2 | :52-57 the migrator, alone: V011, then V012 — each its own transaction, each under `lock_timeout` 500 ms | V012: `CREATE TABLE`, one `INSERT` (100, open, 'migration V012'), two `GRANT`s. It asks for no lock on any relation the game uses (a new table; the history table's lock is EF's); the old versions never read it | old / old (no `game-switch`; the old reconciler) | old: opens rounds by its own statement, no condition | exists, OPEN, read by nobody |
| 2 fails | :58-63 `exit 1` | whatever was applied before the failing migration stays | as they were | as it was | — |
| 3 | :69 `up --no-deps --wait api worker caddy` | V012 | NEW / NEW: `game-switch`, `game-status`; the idle check now needs the switch open for 60 s (silent for the first minute after the migration) | **old** | **closing it changes the row and nothing else** (M4-2): `changed:true`, exit 0, rounds go on |
| 4 | :73 Caddy reload | | | | |
| 5 | :75 `gamehost.sh deploy`: the new colour up and healthy; the old colour drains with ITS code; the lease passes | V012 | NEW / NEW | old, then NEW | an OPEN round handed over is closed and settled without the switch being read (STORE: only `InsertRoundAsync`, :211, carries the condition). The new colour's first opening reads the row: open ⇒ the round opens. Closed during step 3-5 ⇒ the game stops here |
| 6 | :78 `verify-revision.sh` | | | NEW | images are checked; the game is not (no probe in any script) |

Rollback of the game host to before V012 with the switch closed: through `tools/vps.sh rollback` it is refused
(`stage-gate.sh`:153-169) — so the game is not "unexpectedly open" by that path; started by hand from an old image, or left
as in "step 2 passed, step 5 failed", it is, and the runbook says it under a heading about rollbacks only.

---

## What I tried and could not break

**A1 — `Cause`, and "held" read as "not applied".**
- *The other attempt commits between this attempt's wait and its throw* ⇒ "held" for a key that is applied: yes, it happens
  (table, row 1). The writer answers busy from it only if `mayBeApplied` is still null, i.e. if the attempt that committed was
  never told so. I could not make that: whatever `CommitAsync` throws is `LDG` (rolled back before the commit record) or
  `CommitUnanswered` (LEDGER:631-648); `WithRetryAsync` cannot retry past a COMMIT (LEDGER:494: a `PostgresException`, which a
  COMMIT never surfaces as); an attempt abandoned before its COMMIT can never commit, whatever its server session still does;
  attempts are awaited one after the other (WRITER:280-288) and the flag is never taken back (WRITER:263, assigned only at :296).
- *The un-wind of `await using` replacing the `CommitUnanswered` with an `NpgsqlException`* (which :505-509 would relabel
  "applied nothing"): round 3 read Npgsql 10.0.3's IL for this; the package is unchanged in the diff. Even then, since M3-3
  the paths that are not a stop end in a READ (the fate, or `AlreadyApplied`), which finds the bets whatever the flag says.
- *A false conflict*: no BEFORE trigger on `ledger.transaction` can drop the inserted row.
- *A caller that reads the enum the wrong way*: the only reader is WRITER:421-422, "anything but held".

**A2 — the round asked before every resend (M3-3).**
- *The read fails or is slow* ⇒ the batch is HELD: not posted (WRITER:280: the exception leaves `outcome` null), not dropped;
  asked again a pause later; its bettors — and every bet of the host behind it — read nothing until a read answers (M4-7b for
  how long that can be).
- *"Not open" on one snapshot, open on another*: one autocommit statement, one snapshot (STORE:912-920). It shows status ≠ 1
  only once the close's or a freeze's transaction committed — and that transaction took the round's row lock first
  (STORE:281-288 `FOR NO KEY UPDATE`; :390-400, :413-420 an `UPDATE`), which waits for every batch holding it `FOR SHARE`
  (STORE:723-724). [knowledge] a commit is visible to new snapshots before its locks are released. So "not open" implies every
  batch that could write has ended and is visible. A batch whose COMMIT is still in flight server-side holds the row: the
  round cannot have left "open", the read answers null, and the resend waits on the key (55P03 ⇒ "held").
- *A batch ended by the read that the resend would have applied*: none — a round that is not open takes no bet (STORE:724,
  `BetAdmission`; `V009`'s triggers behind it).
- *Past its close time, status still 1* ⇒ null ⇒ posted ⇒ the work refuses every bet: "Đã hết thời gian đặt cược." — true.
- *Told "not taken" without a read*: only WRITER:317-330 (a failure that will not pass, flag null) and the stop — both rest on
  the premise above.

**A3 — the late bet (M3-2), one bettor followed.** Bet at T − 0.2 s; COMMIT landed, answer lost at once; the round closes at T.
- Fate TAKEN, the narrator told the close first: the bettor's 1004 + 1003 are dropped with the old watcher; the client gets
  one frame, `[5,{cmd:1005, sid:R, gS:3, rmT≈14.7 s, …, gi:[{B:{tB:matched},S:{tB:matched}, b:{eid, v: stake − refund}}]}]`:
  dice at once, the stake that stayed in play under the right session, no toast, no "+N"; the balance by 310 (the stake gone
  at once, the payout at T + 9 s).
- Fate TAKEN, the bet command first: 1005 of R as last told (`gS` 1, `b.v` the whole stake), then — through the new watcher — the
  bettor's own 1004 ("Trả Tiền Cân Cửa.", "+gR") and 1003 (6 s of shaking, "+win"), if within a second of the close; a second
  1005 otherwise.
- Fate TAKEN, learnt 20-33 s late (a failed read; a dead connection): 1005 of R + 1, no bet in it — the truth; R's bet shows in
  the balance and the history only. No frame ever says "placed".
- Fate NOT taken: `[5,{cmd:1,mgs:"Hệ thống đang bận, vui lòng thử lại."}]` — true.
- Refunded round: M4-4.
- *The pause cut too early* (a stale view, a view showing a newer round): it only triggers the ask; an open round answers null
  and the batch is posted once, early (WRITER:285-288); `seenLeft` then stops any further cut (WRITER:379-383): no hot loop —
  pinned by two tests. The view cannot show an older round than the bet's (the bet took its round from the same view;
  VIEW:117-118 reads the newest by `sid`). The fate is not read "before the batch could have committed": locks, not timing (A2).

**A4** — `TaiXiuWorld.EscrowAsync` is `long?`: 19 callers, each `Assert.Equal(<number or null>, …)`; none adds, compares with
`>` or coalesces; `GameSwitchTests`:91 asserts 0 for a round with bets, settled. No production code reads it.

**A5 — `BetTaken` into a closed round.** One caller is left: CMD:97, for any receipt not marked `AfterItsRound` — reachable
after the close (a first attempt's answer that arrives late; M4-7a). I could not make it plant: NARR:348 writes only when the
player is unknown or its stake smaller, and positions read at or after a close (NARR:679, :860, :1039-1056) hold every bet that
committed before it with the player's FINAL stake — never smaller than a receipt's. Before the close is told it may plant a bare
stake, which the close's `Know` overwrites (`closed ||`, NARR:1049). The throw the author saw needs a store whose close read
lacks a bet whose receipt exists — a test double. For the narrator's owner: `Describe` (NARR:458) throws on that shape rather
than showing the stake; the guard is the invariant, not the code.

**B1 — V012.** Locks nothing the game uses; one transaction; forward-only (`Down` throws, as its neighbours). The row cannot be
missing after a migration (same transaction as the table), nor after a restore of a dump taken after it. Old versions never
touch the table. `SELECT … FOR UPDATE` by a role with column-level UPDATE: allowed [knowledge], and the store's tests run as
the runtime role.

**B3 — the two commands.** `--by` missing, blank, twice; `--note` twice; a value missing; an id that is not digits, is 0, has
a sign; `closed`/`shut`; an unknown flag: usage, exit 2, nothing written (GCMD:144-185; nine shapes pinned). A note that looks
like a flag is taken as the note, or leaves a word over ⇒ usage. An unquoted note of several words ⇒ usage. Unknown game ⇒
exit 1, nothing written (SWITCH:77-84: the transaction is rolled back). Already as asked ⇒ `changed:false`, `changed_at`
untouched (SWITCH:89-93), the new `--by`/`--note` discarded. A COMMIT that fails ⇒ exit 2, "NOT known to be closed". Two
operators: serialised by `FOR UPDATE`; the second reads the first's row. One line of JSON, non-ASCII as typed, newlines
escaped. `game-status`: ONE statement, one reading of the clock, autocommit — it cannot print a lease and a round that never
co-existed, and holds nothing the driver waits on (the driver's own reads take no row lock). One more round can open after
`changed:true` if the opening statement's snapshot preceded the close's commit — milliseconds, and the runbook's "settled,
`age_seconds` > 15" covers it.

**B4** — live-and-stuck under a closed switch: reported. Re-opened and still no round after 60 s: reported. The database's
clock on both sides.

**B5 — the runbook as typed.** `platform-worker-1` is right (compose.yml:11 `name: platform`, :166 `worker`); `dotnet
Platform.Worker.dll <command>` is the form of the container's own health check, exec form, no shell needed; the quoting of
`--note "bảo trì 15 phút"` is right in a shell on the VPS (through `ssh host docker exec …` from the workstation the note
splits ⇒ usage, exit 2, nothing written — it fails safe); the two log lines quoted are the driver's
(`RoundDriver.cs`:1105, :1111); "không có thông báo bảo trì nào" is there; how to see the pause took is there; resume and its
check are there. What is wrong or missing: M4-2, M4-10.

**C1** — M4-9.

## Seen in passing (the other reviewer's part)

- STORE:390-400 (`4449e19`): the freeze of a stop reads the clock ONCE, in a CTE, before its `UPDATE` waits for the batches
  that hold the row `FOR SHARE`. A share lock does not change the row, so nothing is re-evaluated after the wait: "not yet due"
  is judged before it, and `closed_at` is stamped with a time before bets that committed during it. Bounded by the role's
  5 s; at most one of the three still applies. The comment's "a round frozen here was frozen before its close time" is true of
  the reading, not of the write. [INFERRED]
