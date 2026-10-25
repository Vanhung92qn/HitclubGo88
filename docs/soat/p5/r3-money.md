# P5.6 round 3 — the money-path patches of round 2 (adversarial review, read-only)

Tree `C:\SourceCode-h`, branch `p5/review-fixes-r2` at `a64f366`. Nothing was built, run against a database, or modified; no
`git fetch/pull/push`. Every claim cites `file:line` in that tree.

**How internals were checked.** No EF Core / Npgsql sources are on this machine, only the assemblies in the NuGet cache
(`~/.nuget/packages/…`). I read their IL (call sequences, string literals, exception regions) with a throw-away
`System.Reflection.Metadata` script — statements marked **[IL]** come from that: `Microsoft.EntityFrameworkCore.Relational
10.0.12`, `Npgsql.EntityFrameworkCore.PostgreSQL 10.0.3`, `Npgsql 10.0.3`. Statements marked **[knowledge]** are from memory
of PostgreSQL or Docker Compose and were not executed.

**Verdict.** I found no way for these patches to create, lose or double-take a coin, and no path on which a bet is taken
and its player told it was not. `CommitSent` is sound as the writer reads it. One HIGH, in the deploy path around the new
migrator (not in the migrator's SQL behaviour, which holds); the rest is LOW.

Short names: **STORE** = `backend\src\Platform.Infrastructure\Games\TaiXiu\TaiXiuRoundStore.cs` ·
**LEDGER** = `backend\src\Platform.Infrastructure\Ledger\PostgresLedger.cs` ·
**ILEDGER** = `backend\src\Platform.Core\Ledger\ILedger.cs` ·
**WRITER** = `backend\src\Platform.GameHost\Games\TaiXiu\BetWriter.cs` ·
**LIVE** = `backend\src\Platform.Infrastructure\Persistence\LiveMigration.cs` ·
**RECON** = `backend\src\Platform.Infrastructure\Reconciliation\LedgerReconciler.cs` ·
**DRIVER** = `backend\src\Platform.GameHost\Games\TaiXiu\RoundDriver.cs`.

---

## Findings

### M3-1 [HIGH] A migrator that gives up leaves `api` and `worker` stopped — while its own message says the running services go on; and every second it spends giving way is a second without REST and without the outbox relay

**Introduced by** `37b558b` — the designed non-zero exit, the 90 s loop in front of it, and the sentence. The mechanism
underneath (one `compose up` for the migrator and its dependents) predates it; before this commit a migrator that exited
non-zero was a defect, now it is an ordinary outcome with a runbook.

**Where**
- LIVE:79-102 — up to `Attempts = 60` (LIVE:63), `Pause` 1 s (LIVE:57), each lock wait ≤ 500 ms (LIVE:54); then
  LIVE:89-95 throws, ending with *"The services that were running go on running on the schema they know."*
  `backend\src\Platform.Migrator\Program.cs`:35 — unhandled ⇒ exit ≠ 0.
- `deploy\scripts\rollout.sh`:38 — ONE `up -d --no-build --wait postgres migrator api worker caddy`, under `set -euo
  pipefail` (:13).
- `deploy\compose.yml`:27-29 — `x-app` (`api` :120, `worker` :166) `depends_on: migrator: condition:
  service_completed_successfully`; :14 `restart: unless-stopped`.
- Migrations live in `Platform.Infrastructure`, an input of `api`, `worker` and `migrator` alike
  (`docs\VAN-HANH.md`:88-91): **whenever a migration is pending, `api` and `worker` get new tags in that same `up`.**
- `docs\VAN-HANH.md`:190-196 — says the rollout stops before `gamehost.sh`, then a ⚠: "not verified … Compose may already
  have stopped their old containers". The commit message says the same. The exception message does not hedge.
- `docs\THIET-KE-P4.md`:924 — the repo's own V10 measurement: an api-only deploy, "chỉ `api` được build và tạo lại (41 s đi,
  rồi về)". The api IS gone while the rest of that `up` (the migrator's run included) happens.

**What Compose has already done when the migrator's exit code becomes known** [knowledge: Docker Compose v2 — `up` is a
create phase then a start phase; convergence recreates a changed service by creating the new container under a temporary
name, STOPPING and REMOVING the old one, renaming; `depends_on` conditions are waited for only in the start phase]:

| Service | Before the migrator has even started |
|---|---|
| `postgres` | untouched |
| `migrator` | old (exited) container removed, new one created — then started |
| `api` | **old container stopped (SIGTERM, 10 s grace) and removed**; new one created, NOT started |
| `worker` | **the same** |
| `caddy` | untouched: keeps proxying — REST answers 502, the sockets to the game host are unaffected |
| `gamehost-*` | not part of this `up` (profiles; `gamehost.sh`:131 uses `--no-deps`) |

**Scenario** (a deploy with one pending migration; something holds a lock it needs — a `backup.sh` in flight holds
ACCESS SHARE on every table incl. `__EFMigrationsHistory`, a `psql` left in a transaction, an autovacuum on a large table)
1. t = 0: create phase. Old `api` and `worker` are stopped and removed.
2. t ≈ 2 s … 91 s: the migrator gives way 60 times. `rollout.sh` prints nothing (the Warning lines are in the migrator
   container's log). All that time: no login and no REST (502), no outbox relay ⇒ no balance pushed after a settlement
   (`backend\src\Platform.Worker\Program.cs`:28-32), no reconciler (:34). The old game host runs its rounds and takes bets;
   the money is right.
3. t ≈ 91 s: exit ≠ 0 ⇒ `service "migrator" didn't complete successfully` ⇒ `rollout.sh` stops. `api` and `worker` stay in
   state **Created**: `restart: unless-stopped` never starts a container that has not run. Nothing brings them back until
   a deploy goes through.
4. The way back: `production.commit` is `unknown <commit>` (`tools\vps.sh`:110-113). If an earlier migration of the same
   deploy committed (LIVE:91: "those before it are"), a rollback to the previous commit is REFUSED by `stage-gate.sh
   --knows` (`deploy\scripts\stage-gate.sh`:153; `docs\VAN-HANH.md`:131-133). Only a forward deploy that succeeds restores
   REST — and the operator has just read that the services go on running.
Even when the migrator succeeds after k give-ways, the REST/worker outage of that deploy is k × ~1.5 s longer, unseen.

**Refuting myself.** (a) If Compose did NOT stop the old containers first, the finding falls — but then the old `worker`'s
reconciler (one REPEATABLE READ transaction over every game and ledger table, RECON:305-358) holds ACCESS SHARE on
`game.lease` and the rest for its whole run, every 5 minutes, and a migration that needs ACCESS EXCLUSIVE gives way for
that long: either branch needs a look. (b) Probability today is low: backups are run by hand (no caller of `backup.sh`
under `deploy/`, `tools/`), the database is small. The severity is the consequence: a deploy left half-done with the
written assurance of the opposite.

**Why the patch's tests miss it** — `LiveMigrationTests` call `LiveMigration.ApplyAsync` in-process; the commit says
`Program.cs`:35 and the rollout are not covered.

**Proof sketch** — on staging: hold `LOCK TABLE "__EFMigrationsHistory" IN ACCESS SHARE MODE` in a `psql` transaction;
roll out a commit with a pending migration; during and after: `docker compose ps -a` (expect `api`, `worker` Created) and
`curl /health/version` (expect 502).

**Fix direction**
- Run the migrator to its end BEFORE anything is recreated: `up -d --wait postgres`; then the migrator alone, taking ITS
  exit code (`compose run --rm --no-deps migrator`, or `up --no-deps migrator` + `docker wait`); only then
  `up … api worker caddy`. Then the sentence in LIVE:94 is true.
- On failure, `rollout.sh` prints the migrator's log. One lock for `backup.sh` and a deploy that has migrations.
- Until then: take the sentence out of LIVE:94 and out of the commit's claim; make the ⚠ of VAN-HANH the headline.

**Confidence** — high for what the repository's files do; medium-high for Compose's order (knowledge, consistent with
the V10 number).

---

### M3-2 [LOW] A bet the fate read finds taken is told with the frame of a fresh acceptance — always after its round closed, often after the dice and the settlement, and after one more failed read in the NEXT round

**Introduced by** `5bbd74c` (it makes this the designed path; a resend found `AlreadyApplied` after the close had the same
shape before).

**Where**
- WRITER:242 — the fate is asked only at the next attempt; WRITER:75-76, 315 and
  `backend\src\Platform.GameHost\Realtime\RetryJitter.cs`:17 — the pause before it is up to 8 s × [0.5, 1.5) = 12 s.
- `backend\src\Platform.GameHost\Games\TaiXiu\TaiXiuCommands.cs`:82-95 — any `Receipt` ⇒ `TaiXiuFrames.BetAccepted(side, tB,
  tEB, tU)`: frame 1000, which carries no session (`docs\HOP-DONG-TAI-XIU.md`:168, 176-180).
- Client (read in `C:\SourceCode\Client`, not in this worktree): `TaiXiuMessageHandler.ts`:87-94 →
  `TaiXiuGameView.ts`:792-794 — toast "Đặt cược thành công!", sets the my-bet label and the side totals of the session
  it is SHOWING; no check of phase or session.

**Scenario** (production timings: close T, reveal ≈ T + 6.2–6.9 s, settlement T + 9 s, next round T + 15 s)
1. A batch's COMMIT has no answer and did land; its resends fail until the round closes at T.
2. The next attempt comes 0–12 s after T, reads the fate: taken. The player gets "Đặt cược thành công!" and totals
   redrawn — after betting closed, possibly after the dice are shown and after that very bet was paid.
3. If that first read fails once (a pool wait, a reset), the next comes up to 12 s later — as late as T + 24 s, by when
   round R + 1 (open from T + 15 s) is taking bets. The frame paints "my bet 50,000 on Tài" in a round where the player
   has none.
With a paying time of 10–12 s (allowed: `TaiXiuOptions.cs`:36) step 2 alone can cross into R + 1.
No coin moves; the narrator's own state is unaffected (`TaiXiuNarrator.cs`:340-351 ignores an older round).

**Why the tests miss it** — they assert the placement the writer returns, not which frame it becomes nor when.

**Fix direction** — once the round is no longer the one taking bets, do not answer a taken bet with 1000: push the zone
its snapshot (it carries the stake under the right session) or nothing (the balance arrives by 310). And ask the fate
when the round is seen to leave "open", not at the end of a pause.

**Confidence** — high for the server path and the client lines; the times are arithmetic.

---

### M3-3 [LOW] "Ends with its round" was given to one branch only: a batch nothing of which can be applied is still posted for ever while its failures "pass" — also after its round is over

**Introduced by** `5bbd74c` ("as before", by its own words): WRITER:244-255, 279-284.

**Scenario** — player X's main account row is held by a session outside the runtime role's timeouts (they are set for
`platform_app` only, `V002_ledger_foundation.sql`:73-75) — an operator's `SELECT … FOR UPDATE` left open. Batch K holds a
bet of X: every attempt ends in 55P03 at `ledger.lock_accounts` (LEDGER:584) → `LedgerUnavailableException` → pause →
again. The round ends; K is still posted (each attempt also runs `FindAccountsAsync` and `EnsureAccountAsync`, STORE:608,
616); every bet of the host waits behind K, round after round, until the queue of 10,000 answers busy. The commit built
the tool that ends it truthfully: `mayBeApplied` null ⇒ nothing applied and no COMMIT in flight; round no longer open ⇒
nothing can apply it ⇒ "busy" from one read. It is visible now (`taixiu.batch.resends` / `age`), which round 2 asked for;
the Warning's text "has no known outcome yet" (WRITER:339) is wrong for this class — nothing was applied.

**Fix direction** — ask the round's status before every resend, whatever the flag: not open and never a COMMIT without an
answer ⇒ busy; not open and one ⇒ the fate read.

**Confidence** — high that the loop has no end; the trigger needs a lock no runtime session can hold that long.

---

### M3-4 [LOW] `CommitSent: false` is pinned at one of its three sites — and at one of the other two it labels a key the ledger KNOWS is applied

**Introduced by** `5bbd74c`.
- LEDGER:555 (claim given up) — pinned: `backend\tests\Platform.Ledger.Tests\Security\FailureSemanticsTests.cs`:49, :95;
  mutation c12 names exactly these two.
- LEDGER:569 (reading the applied transaction cancelled) and LEDGER:689-690 (conflict, no committed row found) — no test
  asserts the flag at either (the only two `Assert.False(…CommitSent)` in the tree are the ones above). By reading:
  dropping the argument at both (the default is `true`, ILEDGER:150) leaves every test green; the commit's "false at the
  three places" is proved at one. The unpinned direction is the conservative one, so nothing breaks.
- The point of substance: at LEDGER:569 the comment says "Applied, by another attempt". `false` is literally true ("this
  call sent none") and discards what the ledger knows. The writer's rule (WRITER:248) would read it as "nothing of the
  batch can be applied" and answer busy at a stop. Unreachable today — see the table — because the writer cannot be at
  LEDGER:564 without having seen `CommitSent: true` first. The safety is the writer's premise, not the signal.

**Fix direction** — pin both sites (a `LoadApplied` held behind a lock and cancelled; the unreachable one by a fault
point), and let LEDGER:569 say what it knows (`true`, or a distinct "applied by another attempt").

---

### M3-5 [LOW] Documents and comments that say other than the code
- `docs\THIET-KE-P5.md`:364-365, :371, :741 — the criterion is written as "ván còn nhận cược / hết nhận cược". The code's
  is the STATUS (STORE:870: status 1 ⇒ null). A round past `closes_at` and still status 1 has stopped taking bets and is
  NOT sealed: a batch that passed `FOR SHARE` a moment before may still commit, and the close has not locked the row
  yet. The code is right; an implementation from the document answers "not taken" for a bet that lands.
- LIVE:60 "a minute and a half at the worst" — each lock wait is ≤ 500 ms and a migration may pass several before it
  gives way: 60 × (k × 0.5 + 1) s. LIVE:48-50 "never … statements of a script do": a statement may wait just under
  500 ms for an unrelated lock, succeed, and the next one too — the game's transaction has then waited past 0.5 s and
  can be the victim. (It is retried; no coin.)
- `docs\THIET-KE-P5.md`:697-699 (§4.13) lists five round checks; the reconciler runs nine (RECON:337-355), M2-5's clause
  among them.
- ILEDGER:146-149 names two of the three `false` sites.

### M3-6 [LOW] Tests: what they do not pin
- **"ONE statement, one snapshot"** of the fate read — the property STORE:841-847 argues for. Every fate test reads after
  everything has ended (`TaiXiuRaceTests.cs`:159-208, `TaiXiuRoundStoreTests.cs`:510, :538, `BetWriterFateTests.cs`): a
  store that read the bets first and the status after passes them all. No such mutation among c1–c13.
- **`BetWriterFateTests` makes the tidy interleaving only**: the lost answer is manufactured at the store's edge AFTER
  the post has fully returned, or without any post (`BetWriterFateTests.cs`:45-58) — never a COMMIT in flight. The
  dangerous one is exercised at the store level alone, for `FreezeForVoidAsync` alone (`TaiXiuRaceTests.cs`:181), with
  the batch held before its COMMIT is sent; not for the close's claim, not for `FreezeMissedCloseAsync`, never with the
  writer on top. The lock argument is the same for all three (below), so this is coverage, not a hole.
- **`TaiXiuWorld.EscrowAsync` is `FindBalanceAsync(…) ?? 0`** (`backend\tests\Platform.Ledger.Tests\TaiXiu\TaiXiuWorld.cs`:
  172-173). Since `170b25c` "no escrow account" is a legitimate state, so every `Assert.Equal(0, EscrowAsync(…))` after a
  settlement no longer tells "emptied" from "never there" — the shape of round 1's C-3.
- `Program.cs`:35 and the rollout have no test (the commit says so) — M3-1 lives there.

---

## Suspicions (unproven)

- **Compose's order** (M3-1) is knowledge plus the V10 number, not a run. One `docker compose ps -a` on staging settles it.
- **A COMMIT answered "ROLLBACK".** [IL] Npgsql 10.0.3 `NpgsqlTransaction.Commit` writes the COMMIT, expects
  CommandComplete and ReadyForQuery, and checks no command tag. [knowledge] PostgreSQL answers COMMIT in an aborted
  transaction block with the tag ROLLBACK and no error. So "COMMIT sent and answered" is not "committed" for a
  transaction that was already aborted. Unreachable in `PostOnceAsync`: after the caller's work two ledger statements
  always run (LEDGER:600-604) and fail with 25P02 first. A future path that sends COMMIT straight after caller code would
  report `Applied` for a rollback.
- **The settlement's look filters the clock, not the lease** (STORE:504-516). A driver whose lease was taken and which
  has not learnt it yet still runs a whole ledger transaction every 100 ms (DRIVER:702-717), every account of the round
  locked, until its keeper's next renewal — M2-3's shape with the lease in the clock's place. I found no production
  path into it: a lease is taken from a driver only once it expired (the driver fenced itself 4 s earlier: lifetime
  10 s, self-fence 6 s, DRIVER:18-19) or through an offer (that driver is in its drain, which does not step).
- **Autovacuum on a large table** makes every attempt give way: with `lock_timeout` below `deadlock_timeout` the
  migration never reaches the check that cancels an autovacuum worker [knowledge]. `docs\VAN-HANH.md`:204-205 says "a few
  attempts" for a small table; for a long vacuum it is all sixty.
- **A fault that ends the writer's loop** (not a cancellation) leaves the batch in flight and the carried bet unanswered:
  WRITER:207-219 answers them only on a stop. The host stops with it and the sockets close, so nobody reads the difference.

---

## Checked and found sound

**`CommitSent` and the writer (`5bbd74c`)**
- Every `LedgerOutcomeUnknownException` is thrown in LEDGER (table below); nothing between the ledger and the writer wraps
  or rethrows it: LEDGER:241-253 rethrows only the inner of `WorkFailedException`; STORE:622-648 catches only
  `NothingTakenException`; the store is registered undecorated (`TaiXiuServiceCollectionExtensions.cs`:20).
- No COMMIT of an EARLIER attempt inside the same call: whatever `CommitAsync` throws becomes
  `LedgerInvariantViolationException` or `LedgerOutcomeUnknownException(true)` at LEDGER:607-624 — never a
  `PostgresException`, so `WithRetryAsync` (LEDGER:476) cannot retry past a COMMIT that was sent.
- The flag is not lost to a later exception: [IL] `NpgsqlTransaction.DisposeAsync` swallows what its rollback throws
  (catch `Exception` → `ExceptionDuringTransactionDispose`), and `NpgsqlConnection.CloseAsync` after it only prepends a
  reset for an idle connector or returns at once for a broken one — nothing in the `await using` unwinding of LEDGER:538-541
  can replace the `(true)` with an `NpgsqlException` that LEDGER:487-491 would relabel "applied nothing".
- Nothing after the COMMIT throws: `OutboxWakeUp.Signal` is a `TryWrite` (`OutboxWakeUp.cs`:37); STORE:641-643 —
  `decided` is set whenever the work ran.
- The writer's premise holds: the key is `tx:bet:<round>:<Guid per process>:<counter>` (WRITER:88, 226; STORE:618); attempts
  are awaited one after the other (WRITER:242); a second attempt cannot pass its claim while the first is in flight (the
  unique index, LEDGER:644-648). With `mayBeApplied` null every failure left no COMMIT behind: WRITER:264-277 "busy" is true.
- `false` is never taken for "not applied" where it matters: a `false` after a `true` leaves the flag set (WRITER:248-251;
  `BetWriterTests.cs`:501-543).
- Other callers do not branch on it: `PostgresIdentityService.cs`:594-606 and DRIVER:487-488 resend the same key.
- **The fate is sealed.** STORE:851-859 is one statement, autocommit: one snapshot at any isolation level. A batch writes only in
  the transaction that holds the round row FOR SHARE and found status 1 (STORE:662-674, 714-717). Every way out of
  status 1 locks that row first: the close's claim FOR NO KEY UPDATE (STORE:231-238), both freezes by their UPDATE
  (STORE:331-336, 352-357). [knowledge] A commit is visible to new snapshots before its locks are released, so a
  snapshot that shows status ≠ 1 shows every batch that committed, and no transaction of the batch is in flight.
  A round past `closes_at` and still status 1 answers null (STORE:870) and the batch is posted: `AlreadyApplied` → read
  back, or the work finds it closed and applies nothing — an answer either way, so the resends need no driver to end.
- No bet answered twice (`TrySetResult`, WRITER:326-332); at a stop every bet is answered (WRITER:150-175, 207-219, 300-311);
  nothing at `StopAsync` (WRITER:144), pinned in the composed host (`SocketProtocolTests.cs`:2610-2663).
- A player who bets again on the new colour after silence makes a new bet by intent: a new request id, a new key.

**`LiveMigration` (`37b558b`) — the SQL behaviour**
- [IL] EF Core 10.0.12: `MigrateImplementationAsync` begins a transaction, takes the lock, reads the applied
  migrations, then calls `ExecuteNonQueryAsync(…, commitTransaction: useTransaction, …)` once per migration;
  `MigrationCommandExecutor` begins a new transaction when none is open, re-takes the lock, commits at the end of the
  list. One transaction per migration, as the commit says.
- [IL] The lock is `LOCK TABLE <history> IN ACCESS EXCLUSIVE MODE`, `LockReleaseBehavior.Transaction` (= 0), and
  `NpgsqlMigrationDatabaseLock.Dispose` is empty: no advisory lock, no lock table. `lock_timeout` bounds its wait like
  any other; a migrator killed mid-run leaves nothing.
- `SET lock_timeout` (LIVE:136-144) is issued outside a transaction on a connection the attempt holds open through the
  whole `MigrateAsync`; `LiveMigrationTests.cs`:37-67 shows it still in force for the second migration.
- A migration that gives way is rolled back whole (no migration suppresses its transaction; each is one script). 40P01
  with the game as victim: a bet batch and a settlement are retried inside the ledger (LEDGER:476-481, logged as Error),
  the close by the driver's next turn with new dice (DRIVER:502-517, 659-675).
- With nothing pending no lock is asked (LIVE:129-132).

**`170b25c`** — the opening is one transaction and nothing after (STORE:139-144, 210-211). `EnsureAccountAsync` runs before
the ledger transaction, autocommit, find-then-insert with ON CONFLICT (LEDGER:291-346): two hosts' first batches cannot
deadlock, the loser waits milliseconds and finds the row. Readers: RECON:106-128 (JOIN for ended, LEFT JOIN + coalesce for
live), RECON:53-64 (an escrow without entries balances at 0); `e2e\taixiu-flow.mjs`:1016, 1140 assert the escrow only for
rounds its players bet in; nothing under `deploy/` or `tools/` reads it. A late bet on an ended round nobody bet in
creates its empty escrow: one row per round at most.

**`0817254`** — STORE:163-171: newest by `sid`; open/closed/voiding refuse, settled refuses inside its paying time
(`closed_at` is never NULL there, `V006_taixiu_rounds.sql`:79), voided and "no round yet" open at once. A settlement in
flight is seen as closed ⇒ null ⇒ asked again in 100 ms (DRIVER:734-744).

**`ef5f407`** — STORE:405-408, 504-516: the look answers false only for a round still in the status it leaves and not due;
anything else goes on to the transition, which keeps the condition (STORE:414-419). They disagree only if the database's
clock steps back.

**`e6864ae`** — RECON:215-231: three-valued logic is right (a position without bets is caught by its stake). Historical
rounds: production's close (`git show 78df044:…/TaiXiuRoundStore.cs`:212-216) already wrote `coalesce(v.refund, 0)` for
EVERY bet in the transaction that sets status 2; a round with dice cannot be voided (`V006`:100-102). By reading; not
queried on production.

**`92a8a29`** — comment only; true. **`097bc0a`** — no statement of the store changed.

---

## Every throw site of `LedgerOutcomeUnknownException`

| # | Site | When | `CommitSent` | Could a transaction with this key have committed? | Verdict |
|---|---|---|---|---|---|
| 1 | LEDGER:555 | the claim gave up: caller's token, 55P03, 57014 | false | This call's: no (its first statement). Another attempt's: yes | Correct. Pinned (2 tests) |
| 2 | LEDGER:569 | the key IS held by a committed transaction; reading it was cancelled | false | Yes — it has | Literally true, discards what is known (M3-4). Not pinned |
| 3 | LEDGER:689-690 | conflict on the key, no committed row found | false | Yes, by the holder | Correct. Not pinned |
| 4 | LEDGER:623 | anything `CommitAsync` throws but LDG | true | Yes | Correct, conservative (also when nothing was sent). Pinned (4 tests) |

Beside them: LEDGER:612-617 (LDG at COMMIT → invariant violation, rolled back); LEDGER:487-491 (transient before COMMIT →
`LedgerUnavailableException`); a cancellation between the claim and the COMMIT reaches the caller raw. In all three
this call sent no COMMIT or was refused at it. No other throw site in `backend/src` (`git grep`).

---

## Verdict per commit

| Commit | Verdict |
|---|---|
| `5bbd74c` bet writer + `CommitSent` | sound on money; M3-2, M3-3, M3-4 (LOW), wording in M3-5, coverage in M3-6 |
| `37b558b` LiveMigration | the SQL behaviour and the EF claims hold (read in IL); **M3-1 (HIGH)** in the deploy around it |
| `ef5f407` the lock-free look | sound |
| `170b25c` escrow with the first bet | sound; a test helper that reads "missing" as 0 (M3-6) |
| `0817254` the opening's rule | sound |
| `e6864ae` reconciler | sound; no violation expected on production's history |
| `92a8a29` comment | sound |
| `097bc0a` (store side) | no statement changed |
