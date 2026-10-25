# P5.6 round 2 — the money-path patches of Tài Xỉu (adversarial review of the fixes, read-only)

Reviewed by reading only (plus read-only `git log/show/grep` in `C:\SourceCode-d`, branch `p5/review-fixes`): nothing was
built, run or modified. Every claim cites `file:line` in the patched tree; proof sketches are tests to write, not tests I
ran. Statements about PostgreSQL / Npgsql / EF Core internals (lock modes, the unique-index wait of `ON CONFLICT`, one
transaction for all pending migrations) are from knowledge of those systems, not from an execution here — each is marked.

**Verdict.** I found no way for the patched code to create, lose or double-pay a coin, to end a round with money in its
escrow, or to refuse a statement the running system legitimately issues. No CRITICAL, no HIGH. One MEDIUM — the M-4 fix
traded a wrong answer for a loop without an end, and widened the trade to cases where the old answer was right — and six
LOW (one of them a deploy-time deadlock of V009 against a close in flight). The larger part of the result is the list of
what was attacked and held.

Short names: **STORE** = `backend\src\Platform.Infrastructure\Games\TaiXiu\TaiXiuRoundStore.cs` ·
**V009** = `backend\src\Platform.Infrastructure\Persistence\Sql\V009_taixiu_position_guards.sql` ·
**V010** = `…\Sql\V010_taixiu_lease_acquired_at.sql` · **V006** = `…\Sql\V006_taixiu_rounds.sql` ·
**LEDGER** = `backend\src\Platform.Infrastructure\Ledger\PostgresLedger.cs` ·
**ILEDGER** = `backend\src\Platform.Core\Ledger\ILedger.cs` ·
**WRITER** = `backend\src\Platform.GameHost\Games\TaiXiu\BetWriter.cs` ·
**DRIVER** = `backend\src\Platform.GameHost\Games\TaiXiu\RoundDriver.cs` ·
**RECON** = `backend\src\Platform.Infrastructure\Reconciliation\LedgerReconciler.cs` ·
**SOCKET** = `backend\src\Platform.GameHost\Realtime\SocketSession.cs`.

---

## Findings

### M2-1 [MEDIUM] The bet writer now resends a batch for ever after ANY earlier resend — also when no attempt could have applied it — and one such batch stops all betting on the host

**Introduced by** `e44796a` (M-4).

**Where**
- WRITER:218-227 — `catch (Exception ex) when (Unknown(ex))` sets `unknown`. `Unknown` (WRITER:288-289) is
  `LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseErrors.IsTransient(ex)`.
- WRITER:228-237 — `catch (Exception ex) when (unknown is not null)`: every later failure of whatever kind → Error line,
  pause, `continue`. No count, no deadline. WRITER:61-62: pauses 0.5/1/2/4/8 s, the last repeats.
- WRITER:206-207 — "Once set the batch MAY BE APPLIED". Not so for two of the three classes that set it:
  ILEDGER:9 — `LedgerUnavailableException` = "this call applied nothing"; LEDGER:487-491 — raised before COMMIT was sent.
  Only `LedgerOutcomeUnknownException` (LEDGER:549-556, 606-623) can hide a commit.
- ILEDGER:16-21 — for "anything else": "Stop retrying … Nothing here is retried in a loop, so an error that can never
  pass stops and shows instead of being resent forever." `CLAUDE.md`:158-161 names this exact shape as a past defect
  ("Vòng 2 cho lỗi lạ là 'gửi lại' ⇒ lặp vô hạn").
- WRITER:164-183 — one batch in flight; everything else waits behind it. WRITER:55, 103-109 — 10,000 bets may wait, the
  next is answered busy at once.
- `backend\src\Platform.GameHost\Games\TaiXiu\TaiXiuCommands.cs`:66-67 — the bet command awaits its placement;
  SOCKET:343-352 — a socket has ONE work loop, and kicks, balance pushes and narration go through it (SOCKET:417-427).

**Scenario** (no money moves in it)
1. Batch K, three bets of round R. Attempt 1 fails with something that passes and applied nothing: a lock timeout on an
   account row a slow settlement holds, the pool exhausted, a connection reset before COMMIT → `LedgerUnavailableException`.
   `unknown` is set.
2. Attempt 2 fails with a failure that does not pass (a defect in a later change, a privilege or column missing while a
   migration runs beside the old binary, a constraint the batch violates). Before the patch: `Failed` → the three bets
   answered busy — the TRUE answer, nothing was ever applied — and the next batch goes on. After it: resent every ≤ 8 s
   for as long as the process lives.
3. Every later bet of this host queues behind K. Each of those players gets no answer to `1000`; their socket's work loop
   is parked on that bet, so the same socket shows no round frames and no balance, and a kick waits too. A player who
   reconnects and bets again parks the new socket. After 10,000 parked bets new ones read "busy" at once. The rounds go on
   (the driver is another service); this host takes no bet until it is restarted.
4. What the numbers say: nothing. `taixiu.bets` and `taixiu.bet.confirm` count answers, and there are none;
   `taixiu.batch.duration` is recorded when a batch ends (WRITER:244, 253); there is no gauge of the queue and no counter
   of resends. The loop is alive, so the supervision of `d1f3a8e` sees nothing. One Error line per attempt is the only sign.
The same holds for step 1 = a genuinely unknown COMMIT (M-4's own case): the patch's answer there is defensible, but its
bound is still "never".

**What I checked trying to refute it**
- I looked for a non-passing failure today's code can raise on a second attempt and found none without a defect or an
  environment fault: `GAM03/GAM04` cannot reach a batch (it holds the round FOR SHARE with status 1, STORE:625-626);
  the balance and stake CHECKs need more than 2^53 coins in one round; players without a main account, a missing round,
  an idempotency conflict are broken invariants. Every database class that passes is in `IsTransient` (LEDGER:511-513).
  So the exposure is "two faults in a row" — the same odds round 1 gave M-4 itself — with a blast radius that is now the
  whole host's betting instead of one player's possible second bet. Hence MEDIUM, as round 1 rated the latent M-1.
- The commit body states the trade ("A failure that never passes is then resent … it is a bug either way"). It does not
  state that the flag is also set by failures that are known to have applied nothing, where "busy" was correct.
- No bet is answered twice and none is lost by this path (`TrySetResult`, WRITER:292-298); at stop every parked bet is
  answered (WRITER:146-149, 185-197, 267-278).
- A second effect of the wide flag, at stop: a batch whose only failures were "nothing applied" — or whose FIRST attempt
  was cancelled while it waited to claim its key (LEDGER:549-556 turns that cancellation into
  `LedgerOutcomeUnknownException`) — is answered `Unknown`, with the Error line "Its bets may be in the round" and the
  `unknown` tag. A false alarm on an ordinary stop; the fake of the test that pins "busy" throws a bare
  `OperationCanceledException` (`backend\tests\Platform.GameHost.Tests\BetWriterTests.cs`:276-294), which the real ledger
  does not do at that statement.

**Why the patch's tests miss it** — BetWriterTests:128-146 is `[unknown, another failure]` and then success: three sends.
No test has a first failure of the "nothing applied" kind, none has a failure that repeats, none places a second bet
behind a batch that is being resent.

**Proof sketch** — `HeldLedger` (BetWriterTests:422-480) with a failure factory instead of a queue: first
`new LedgerUnavailableException(key, new TimeoutException())`, then `InvalidOperationException` every time; a
`FakeTimeProvider` for the pauses. Place bet 1, then bet 2. Assert: bet 1 is answered busy after its second attempt and
bet 2 is posted in its own batch. Today neither task completes until the writer is disposed.

**Fix direction**
- Set the "may be applied" state only on `LedgerOutcomeUnknownException`. After failures that applied nothing the batch
  ends on a non-passing failure exactly as before the patch.
- For a batch that may be applied, give the loop an end that is still truthful. Once its round is no longer open the
  batch's fate is sealed in the database (a batch writes only under the round's share lock, and the close waited for
  it): a read of `game.bet` by `request_id` — what `ReadAppliedBatchAsync` does (STORE:774-796) — answers each bet taken
  or not without posting anything. So: resend while the round is open, then read; never "busy" from a guess, never a
  loop past the round.
- A counter of resends and the age of the batch in flight, so a stuck writer shows in the metrics line.

**Confidence** — high that the code behaves as described (three catch blocks read in full); the trigger needs a second,
non-passing failure, which I could not produce from today's code.

---

### M2-2 [LOW] V009 takes its table locks in the opposite order of a close in flight: applied beside the running game it can deadlock with the round's close

**Introduced by** `48c4004` (V009); the window is wider with `4a9210c`'s V010 in the same migrator run.

**Where**
- V009:66-84 then 114-116, 140-142 — `CREATE TRIGGER` on `game.round_player` first, then on `game.bet` (each takes SHARE
  ROW EXCLUSIVE on its table, held to the end of the migration's transaction — PostgreSQL behaviour, not run here).
- STORE:251-266 then 268-288 — the close writes `game.bet` first (ROW EXCLUSIVE), then `game.round_player`. The binary in
  production does the same (`git show 78df044:backend/src/Platform.Infrastructure/Games/TaiXiu/TaiXiuRoundStore.cs`, its
  CloseAsync).
- V010:15 — `ALTER TABLE game.lease ADD COLUMN` (ACCESS EXCLUSIVE); STORE:225-232 — the close's first statement reads
  `game.lease` (ACCESS SHARE, held to its end). `backend\src\Platform.Migrator\Program.cs`:33 — one `MigrateAsync` for
  both; EF Core 9+ runs all pending migrations in one transaction (from memory of EF, see Suspicions).
- `docs\NHAT-KY.md`:136 — production deploys run the migrator while the old colour still drives rounds.

**Scenario A (V009 alone)** — the old host closes round R: it has updated `game.bet` (holds ROW EXCLUSIVE on it) and is
still in that statement. The migration takes SHARE ROW EXCLUSIVE on `game.round_player` (nobody holds it: batches wait on
the round row) and then asks for `game.bet` — waits for the close. The close finishes its statement and asks for
`game.round_player` — waits for the migration. PostgreSQL ends one of them after `deadlock_timeout`: the migrator
(exit ≠ 0, the deploy stops before any service is replaced) or the close (40P01; the driver repeats it a second later,
DRIVER:424-438).
**Scenario B (with V010)** — the close has claimed the round (ACCESS SHARE on `game.lease`) and is reading its bets; the
migration creates V009's triggers (the close holds only ACCESS SHARE on `game.bet`), then asks for ACCESS EXCLUSIVE on
`game.lease` — waits for the close; the close asks for ROW EXCLUSIVE on `game.bet` — waits for the migration.

**What I checked** — only the close is exposed: a batch writes positions then bets (STORE:689-735), the order V009 uses;
settle, void, freeze and open write neither table. No coin and no round is at stake: the loser is rolled back whole and
both steps are repeatable. Odds per deploy = (time a close spends between its claim and its second UPDATE) / (round
length): about 1 in 10^4 on an idle production round of a few bets, about 1 in 100 with a round of 46,000 bets.
An order inside V009 alone cannot be right for both the close (bets → positions) and a batch (positions → bets).

**Why the tests miss it** — `Rounds_that_existed_before_the_migration_are_guarded_by_it`
(`backend\tests\Platform.Ledger.Tests\Security\RoundBypassTests.cs`:256) migrates a database nobody writes to.

**Proof sketch** — a database migrated through V008 with an open, due round holding bets. Transaction C (runtime role):
the close's claim, then its `UPDATE game.bet`; start `MigrateAsync`; when `pg_locks` shows it waiting on `game.bet`, send
C's `UPDATE game.round_player`. Assert neither session ends with 40P01. Today one does.

**Fix direction** — make the migration wait at ONE lock every writer of these tables takes first, before it holds
anything: a first statement `LOCK TABLE game.round IN EXCLUSIVE MODE` (readers go on; a batch, a close, a settlement and
an open all touch `game.round` before any other game table) — or give the migrator a `lock_timeout` and a retry on
40P01/55P03. Write the choice into `docs/VAN-HANH.md`: a migration applied beside the running game is now the normal case.

**Confidence** — medium-high: the two write orders are read directly; the lock modes and the single transaction are from
knowledge of PostgreSQL and EF Core, not from a run.

---

### M2-3 [LOW] A settlement asked before it is due on the database's clock is a whole ledger transaction — every player's account locked, then rolled back — repeated every 100 ms

**Introduced by** `db3182c` (the time condition), carried by `6780275` (9 s).

**Where** — STORE:395 (all positions read), :416 (all main accounts looked up), :443-460 (the ledger transaction; the
time condition is in the transition, its first statement inside the work, :396-401); LEDGER:580-584 (every account locked
BEFORE the work runs); DRIVER:612-626 (false → `Recheck`), DRIVER:94 (100 ms).

**Scenario** — the database is on another machine (the premise of R9 and of this fix) and the game host's clock runs
1.5 s ahead. Round R closes with 20,000 players. From "close + 7.5 s" on its own clock the driver asks 15 times before
the database agrees; each time the store reads 20,000 positions, finds 20,000 accounts, claims the key, locks 20,000
account rows (a tuple lock is a page write), learns "not yet" and rolls back. For 1.5 s per round the players' accounts
are locked more than they are free, and every other money operation of theirs waits behind it. With the clock 5 minutes
ahead it is the whole 9 s of every round. Nothing is wrong with the money; the fix for a skewed clock is expensive
exactly when the clock is skewed.

**What I checked** — with one clock (host and PostgreSQL on one VPS, today) the first attempt passes: the driver reads its
clock before the store's statements run (DRIVER:591-592, 613-620). The close's and the open's "not yet" are one cheap
statement each (STORE:225-241, 152-185).

**Why the tests miss it** — `A_host_whose_clock_runs_ahead…`
(`backend\tests\Platform.GameHost.Tests\RoundDriverTests.cs`:344) asserts the times, on a round that needs few locks.

**Proof sketch** — a store over a counting data source; a closed round with 1,000 positions; `SettleAsync(after: 30 s)`;
assert no row of `ledger.account` was locked (`pg_stat_database.xact_rollback` unchanged, or a statement counter).

**Fix direction** — ask the due time first with a statement that locks nothing (the transition keeps its own condition:
the pre-check is a filter, not the fence), or let the store answer "due in N ms" so the driver sleeps instead of polling.

**Confidence** — high for the statement order; the cost figures are estimates.

---

### M2-4 [LOW] The opening's paying-time rule is skipped when the open is issued while the last round's settlement is in flight (latent: no production caller does)

**Introduced by** `db3182c`.

**Where** — STORE:160-167: the rule refuses only when the newest round's status IS 3 in the statement's snapshot. A
newest round still seen as closed (2) passes the rule and is left to `uq_round_live` (V006:91) through
`ON CONFLICT DO NOTHING` (STORE:168).

**Scenario** (store API, one valid lease, as round 1's M-1)
1. Round R closed at T, paying 15 s. Its settlement starts at T + 9 s and takes 400 ms; its UPDATE to status 3 is not
   committed yet.
2. `OpenAsync` is called at T + 9.1 s. Its snapshot shows R with status 2: the rule's `NOT EXISTS` is true. The conflict
   check on `uq_round_live` finds R's entry being removed by a transaction in progress and WAITS for it (PostgreSQL waits
   for an in-progress conflicting tuple before deciding; not run here).
3. The settlement commits. No live round is left: the INSERT goes through. Round R + 1 exists with `opens_at = T + 9.1 s`
   — 5.9 s inside the paying time the client is counting down, and with 0.3 s of its betting time already gone
   (`clock.at` was read before the wait, STORE:154-157).

**What I checked** — the driver never opens while it reads a closed round (DRIVER:593-602), and a second driver that
settles first gets `AlreadyApplied` and then reads "settled"; the drain opens nothing. So it is the store that allows it,
not today's callers — the same standing as M-1 had.

**Why the tests miss it** — `The_next_round_does_not_open_inside_the_paying_time_of_a_settled_one`
(`backend\tests\Platform.Ledger.Tests\TaiXiu\TaiXiuRoundStoreTests.cs`:690, added by `db3182c`) opens after the
settlement returned.

**Proof sketch** — close R; as the owner `BEGIN; UPDATE game.round SET status = 3, settled_at = clock_timestamp() WHERE id = R`
(uncommitted); start `OpenAsync` (it must block); `COMMIT`; assert it answers null. Today it answers a round whose
`opens_at < closed_at + pay_ms`.

**Fix direction** — let the rule refuse a live newest round itself: `… WHERE last.status IN (1, 2, 5) OR (last.status = 3
AND clock.at < …)`. Same answer in every other case (the unique index stays as the backstop), and the race is gone.

**Confidence** — medium-high (the SQL is read directly; the wait of the unique check is from knowledge of PostgreSQL).

---

### M2-5 [LOW] `RoundPositionsEqualTheirBets` is blind to bets without their refund in a round with dice — three-valued logic again

**Introduced by** `b7f2a25`.

**Where** — RECON:212-226: `… OR p.refund <> b.refund`, with `b.refund = sum(bet.refund)`. The comment says "its refund
once both are stored".

**Scenario** — a settled round; position A refund 3,000; its bets: #1 refund NULL (should be 3,000), #2 refund NULL.
`sum` is NULL, `3000 <> NULL` is not true: clean. Or #1 = 3,000 and #2 NULL (should be 0): the sum skips the NULL and
matches: clean. No other check reads `game.bet.refund`; the first to notice is a player — cmd 1007 throws
"Round … has dice and a bet without its refund" (STORE:933). Settlement pays from the positions, so no coin is involved;
reachable by hand as the owner with the triggers off, or by a regression in the close.

**Why the tests miss it** — `A_position_that_is_not_the_sum_of_its_bets_is_reported (amount, refund)`
(`backend\tests\Platform.Ledger.Tests\Reconciliation\RoundReconciliationTests.cs`:303) rewrites a value, never to NULL.

**Proof sketch** — as the owner (replica role) `UPDATE game.bet SET refund = NULL WHERE round_id = <settled>`; assert a
violation. Today the report is clean.

**Fix direction** — for rounds in status 2 or 3, a bet with `refund IS NULL` is a violation on its own
(`bool_or(bet.refund IS NULL)` in the aggregate), as `a3efa3e` did for positions.

**Confidence** — high.

---

### M2-6 [LOW] M-8 is half closed: the open still does fallible work after its COMMIT, and an error there reports a failed open for a round that exists

**Introduced by** `94cc19a` (what it left).

**Where** — STORE:130-140: `InsertRoundAsync` commits and returns; then `EnsureAccountAsync` runs on a new connection and
may throw or wait (`CLAUDE.md`:156-157 forbids both after a COMMIT, not only "while holding the first connection").

**Scenario** — the pool is busy for longer than its timeout, or the database restarts, right after the round's COMMIT:
`OpenAsync` throws. The driver logs a failed turn (DRIVER:424-438); the next turn finds the round open and goes on. The
line "round #N opened" and `taixiu.round.transitions{open}` never appear for that round (DRIVER:644-655). No money: the
first batch or the settlement opens the escrow (STORE:579, 425), and the reconciler tolerates a round without one
(RECON:117-128).

**Why the tests miss it** — `A_round_opens_on_a_pool_of_one_connection` proves the connection is released, not what a
failure of the step after the COMMIT answers.

**Fix direction** — drop the step (two later callers already ensure the account), or make it best-effort: caught, logged,
and the opened round returned.

**Confidence** — high.

---

### M2-7 [LOW] Three new tests hold a real-time margin that a loaded CI machine can miss

- BetWriterTests:154-179 (`A_writer_that_stops_while_a_batch_may_be_applied…`, `e44796a`): the writer must be disposed
  inside the 0.5 s pause before the second attempt, counted from a log line the test polls for every 5 ms. A stall of
  half a second between the two and the second attempt answers "taken": `Assert.Equal(BetPlacement.Unknown, placed)` red.
  A `FakeTimeProvider` for the writer removes the race.
- `backend\tests\Platform.GameHost.Tests\RoundDriverTests.cs`:313-334 (`A_round_is_settled_nine_seconds…`, `6780275`):
  "a step later at most" is 2 s of real time for a ledger transaction on a machine running the whole suite.
- `backend\tests\Platform.Ledger.Tests\Reconciliation\RoundReconciliationTests.cs`:433-443
  (`A_game_between_two_rounds_is_given_the_paying_time_and_the_grace`, `8af0189`): "67 s ago" against 75 s leaves 8 s
  between the round's end and the reconciler's snapshot.
None can pass for a wrong reason; each can fail for one. This repository has already paid for such margins
(BetWriterTests:349-352: "2 runs in 1,100").

**Confidence** — medium (no run; the margins are read from the tests).

---

## Suspicions (unproven)

- **One transaction for V009 + V010.** Scenario B of M2-2 rests on EF Core 10 applying all pending migrations in one
  transaction (its behaviour since 9.0, as I remember it). If each migration has its own, only scenario A remains.
- **The drain's zero-delay settlement commits while this host's sockets are still open.** `SocketDrain` runs its
  participants — the driver's `EndRoundAsync`, DRIVER:702 — BEFORE it closes the sockets
  (`backend\src\Platform.GameHost\Realtime\SocketDrain.cs`:103-104). The comments of `db3182c`/`6780275` say "the host is
  going, its sockets with it"; for up to the closing window they are not gone, and a lobby balance pushed in it precedes
  the reveal (V12). The design approves "settle now" for a stop with no successor (THIET-KE-P5 §4.8), so this is the
  wording and the driver reviewer's to weigh — more so if a healthy successor can miss the 3 s hand-over wait.
- **The cost of four more full scans.** `RoundPositionsEqualTheirBets` aggregates every bet ever placed,
  `RoundPaidEachPlayerItsOutcome` every settle/void entry, `RoundOutcomeFollowsItsDice` every position (RECON:176-253),
  at each run, as the runtime role under `statement_timeout = 30 s` (`V002_ledger_foundation.sql`:75). A timeout is "could
  not run", never a false "clean" — the right way to fail — but with months of rounds the reconciler stops answering
  before anybody planned its checkpoints (the class remark at RECON:18-20 already says they are needed).
- **`GameKeepsItsSchedule` (idle) in the instant between a host taking the lease and opening its first round** after the
  game was down for more than paying + 60 s: lease held, newest round long ended, none open (RECON:271-286;
  DRIVER:456-470 then 593-597). Two round trips wide; a reconciler snapshot inside it reports a game that is starting.
- **`BetPlacement.Unknown` is told to the player with the busy wording** ("Hệ thống đang bận, vui lòng thử lại",
  TaiXiuCommands:72) — an invitation to bet again on a bet that may be in the round. It reaches nobody as long as the
  writer is disposed only after the sockets are closed (it is, by the host's order today). Nothing pins that order.
- **The replayed-statement test reads `pg_stat_activity.query`**, cut at `track_activity_query_size` (1,024 bytes by
  default). The statement is about half of that now; grown past it the test fails with a syntax error rather than pass.

---

## Checked and found sound

**M-1 (`8d6ceb3`)**
- The read inside the transaction sees the round's final positions: READ COMMITTED (LEDGER:539-541), a new statement
  after the transition's row lock (STORE:451-468); every batch that could write held the round FOR SHARE and the
  close/freeze waited for it (STORE:625-626, 225-232, 325-330).
- An account the transaction did not lock can only abort it — never be skipped, never paid from the older list:
  STORE:500-505, 544 → rollback → false (STORE:476-479). The exception is not a `PostgresException`, so the ledger
  neither retries nor relabels it (LEDGER:215-225, 464-492).
- No key reuse with another intent: key and intent are constants per round and kind (STORE:437-439) and the hash covers
  neither postings nor the lock list (`backend\src\Platform.Core\Ledger\IntentHash.cs`:53-64). A retry after an applied
  attempt is `AlreadyApplied` → true; nothing is paid twice.
- "False, and the next call pays" ends at the second call: after the freeze the positions cannot change, so the next
  pre-read is complete. The drain's single attempt reads after its own freeze (DRIVER:687-706).
- The "nobody bet" statement: one statement, `NOT EXISTS` in the snapshot that shows status 2/5, which also shows every
  position committed before the freeze (STORE:403-413). Replayed against a frozen round with positions with delay 0
  (`backend\tests\Platform.Ledger.Tests\TaiXiu\TaiXiuRaceTests.cs`:237-266): only the positions refuse it.
- A player without a main account is raised before the transaction and cannot read as "not done" (STORE:417-423).
- No new deadlock: settlement locks accounts ascending, then the round row; a late batch does the same; both need the
  round's escrow account first (STORE:431, 592).

**V009 (`48c4004`)**
- The only writers of the two tables are the batch and the close (STORE:253, 270, 691, 721; grep of `backend/src`,
  `deploy`, `tools`). The batch writes with status 1 under its own share lock (STORE:625-626 → V009:48-60); the close
  writes bets, positions, then the round (STORE:251-310); the production binary uses the same order.
- The trigger's FOR SHARE inside a transaction that already holds the row FOR SHARE (batch) or FOR NO KEY UPDATE (close)
  takes nothing new; settlement, void, freeze and open write neither table, so no trigger fires in them.
- A close retried after a COMMIT without an answer finds status 2 in its claim and writes nothing (STORE:225-241). A
  close that loses its lease at the last statement returns false and its outcome rows roll back with it
  (STORE:290-309); the next closer finds NULL outcomes.
- `GAM03`/`GAM04` are neither retryable nor transient (LEDGER:495-513): from a batch they reach the writer as the raw
  `PostgresException` (LEDGER:223-227, 249-253) — "this call stopped, nothing applied" (the statement aborted its
  transaction) — and from the close they reach the driver, which repeats the close each second (DRIVER:424-438). The
  round stands open, its escrow full, and `GameKeepsItsSchedule` reports it; a restart of the host turns it into a
  missed close and refunds it (STORE:343-355). As V009's header says; reachable only by a write outside the store.
- Functions: `SECURITY INVOKER`, `search_path = pg_catalog, pg_temp`, every relation schema-qualified (V009:41-63,
  91-112, 119-138); FOR SHARE needs an UPDATE privilege on `game.round`, which the runtime role has (V006:201).
- Rows that exist when V009 arrives: open rounds go on (outcome NULL), closed ones are only settled (no write to either
  table). The restore drill loads data before it creates triggers (`deploy\scripts\restore-drill.sh`:137).
- `Down` throws, as every game and ledger migration does. The two existing tests that changed kept their assertions
  (they switch the triggers off to build the state the brake exists for).

**Reconciler (`a3efa3e`, `b7f2a25`, `8af0189`)**
- `RoundOutcomeFollowsItsDice` is the rule the game applies, digit for digit: `> 10` (`Games.TaiXiu\Dice.cs`:27),
  `⌊m × bp / 10,000⌋` and `2m − rake` (`Games.TaiXiu\RoundRules.cs`:146-150, 167-168); numeric, `div` truncates a
  non-negative product. A side nobody bet against gives m = 0 → 0 / 0. Rules unchanged since `fc64a5f`, so the rounds
  production already settled reconcile.
- `RoundMatchedIsEachSidesStake`: 0 for a round or a side without positions, and silent while an outcome is missing
  (RECON:195-209). `RoundPaidEachPlayerItsOutcome`: a zero credit has no entry and compares as 0; only main accounts,
  only settle and void transactions (RECON:232-253), so a round id equal to a player id does not collide.
- All checks share one REPEATABLE READ snapshot (RECON:297-350): a round being closed or settled is seen before or
  after, never half-way.
- The idle check is silent for a live newest round (both stamps NULL), before the first round, and when no host holds
  the lease (RECON:271-286). `RoundOutcomeReturnsItsStakes` now counts a missing outcome on its own (RECON:132-145).

**M-8 (`94cc19a`)** — the round is read back in its own transaction before the COMMIT; one connection at a time
(STORE:147-206). See M2-6 for the step that remains.

**M-9 (`d999cb8`)** — one row per login id (the key), so `Dictionary.Add` cannot meet a duplicate (STORE:641-658); an
ended or deleted login is absent → `SessionEnded` for that bet only (`Games.TaiXiu\BetAdmission.cs`:72-76); the account
whose status is read is the login's player, which the rule now requires to be the bettor; the same login in several bets
is asked once. On the wire both ids are the session's own (TaiXiuCommands:66).

**M-4 (`e44796a`) — besides M2-1**
- Each bet is answered once (WRITER:292-298). At stop: cancel, then the queue closed, then the loop awaited, then the
  queue drained (WRITER:128-153); the batch in flight is answered by `PostAsync` (unknown) or by the loop's catch (busy),
  the second answer a no-op. I found no path that throws out of `DisposeAsync`; a second disposal returns at once.
- A first attempt cancelled by the stop applied nothing: a COMMIT is never sent with the caller's token (LEDGER:606-609).
- `Unknown` reaches the player as the approved busy text of E8-h (TaiXiuCommands:68-73, THIET-KE-P5:839) and the meter as
  its own tag (`TaiXiuMetrics.cs`:53-64); no script reads the changed log lines.

**Times (`db3182c`, `6780275`, money side)**
- `settled_at ≥ closed_at + after` by construction: one statement, `clock_timestamp()` in both places, the condition in
  both paths (STORE:396-401, 407-412, 451-460). A void passes zero, and `closed_at` is set for status 5 (V006:79).
  Milliseconds as bigint × `interval '1 millisecond'` are exact.
- The open: first round ever and a voided last round open at once; a live last round is stopped by the unique index;
  `clock_timestamp()` sits in a CTE the planner cannot inline, so `opens_at`/`closes_at` come from one reading and
  `ck_round_closes_at` holds (STORE:154-168).
- `MinimumPayingSeconds = 10` (`TaiXiuOptions.cs`:36, 48): production runs the default 15 and nothing under `deploy/`
  sets the key. A stored `pay_ms` below 10 (none in production) only makes that one round's successor open at the
  settlement instead of inside it. Readers of `pay_ms`: the open's rule, DRIVER:601, RECON:262, 283, the narration.
- A settlement found applied answers true whatever the delay or the lease — the key was applied by a call that passed
  both.

---

## Verdict per commit

| Commit | Verdict |
|---|---|
| `8d6ceb3` M-1 | sound |
| `48c4004` M-2 / V009 | sound in operation; M2-2 (LOW, deploy-time deadlock with a close) |
| `a3efa3e` M-5 | sound |
| `b7f2a25` M-3 | sound; M2-5 (LOW, a NULL bet refund is not seen) |
| `8af0189` M-6 | sound (a two-round-trip false positive under Suspicions; a test margin in M2-7) |
| `94cc19a` M-8 | M2-6 (LOW, half closed) |
| `d999cb8` M-9 | sound |
| `e44796a` M-4 | **M2-1 (MEDIUM)**; a test margin in M2-7 |
| `e7054f0` tests | sound |
| `37772fe` comments | sound |
| `db3182c` (money side) | M2-3 (LOW), M2-4 (LOW, latent) |
| `6780275` (money side) | sound; a test margin in M2-7 |
