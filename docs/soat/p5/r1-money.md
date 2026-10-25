# P5.6 round 1 — money path of Tài Xỉu (adversarial review, read-only)

Reviewed by reading only: nothing was built, run or modified. Every claim cites `file:line`; the proof sketches are tests
to write, not tests I ran. Paths are relative to `C:\SourceCode\` (`backend\src\…`, `backend\tests\…`, `docs\…`).

**Verdict.** I could not construct a scenario in which the code as it is driven today (by `RoundDriver` and `BetWriter`)
creates, destroys or double-pays a coin, takes a bet after the frozen set, or settles/voids a round twice. No CRITICAL or
HIGH finding. What I found: 3 MEDIUM (one latent hole in the store's settle/void entry, one invariant that is stated but not
enforced by the database, one class of violation the reconciler cannot see) and 8 LOW. The list of what I checked and
found sound is at the end and is the larger part of the result.

Short names used below: **STORE** = `backend\src\Platform.Infrastructure\Games\TaiXiu\TaiXiuRoundStore.cs` ·
**V006** = `backend\src\Platform.Infrastructure\Persistence\Sql\V006_taixiu_rounds.sql` ·
**LEDGER** = `backend\src\Platform.Infrastructure\Ledger\PostgresLedger.cs` ·
**WRITER** = `backend\src\Platform.GameHost\Games\TaiXiu\BetWriter.cs` ·
**DRIVER** = `backend\src\Platform.GameHost\Games\TaiXiu\RoundDriver.cs` ·
**RECON** = `backend\src\Platform.Infrastructure\Reconciliation\LedgerReconciler.cs` ·
**DESIGN** = `docs\THIET-KE-P5.md`.

---

## Findings

### M-1 [MEDIUM] Settle/void decide "nobody bet" from a read taken before, and outside, the transaction — the fast path can end a round with its escrow full (latent: no production caller reaches it today)

**Where**
- STORE:319-320 — the positions are read on their own connection, before any transaction, with the comment "frozen in
  status 2 and 5: read once, they are what the transaction will find". Nothing at that point has established that the round
  IS in status 2 or 5.
- STORE:327-334 — `positions.Count == 0` ⇒ a bare `UPDATE game.round SET status = 3|4 … WHERE id AND status = 2|5 AND <lease>`
  (the statement built at STORE:321-325). It carries no condition on `game.round_player`, and no ledger transaction.
- STORE:336-377 — the non-empty path builds its lock list and its postings from the same pre-transaction list.
- V006:100-105 — statuses 3 and 4 are terminal for everyone, the owner included.
- DESIGN:412-413 states the assumption ("the bet set is frozen, so 'has bets or not' cannot change between the look and
  the write") — true only if the look happened after the freeze. `CLAUDE.md`:109-110 and 124-127 (rules 11 and 18) forbid
  exactly this shape: read outside the transaction, then write.

**Scenario** (store API only; the same driver, a valid lease)
1. Round R is open (status 1), no bet yet. `SettleAsync(lease, R)` is called. `ReadPositionsAsync` returns an empty list
   (STORE:320).
2. Before its next statement runs (it needs a pool connection again: a pool wait, a GC pause, a slow network hop), player
   A's batch commits Tài 5,000 and player B's batch commits Xỉu 5,000 (escrow = 10,000), the close time passes, and
   `CloseAsync` commits: status 2, dice 2-5-6, A stored payout 9,900 / rake 100.
3. The pending statement of step 1 now runs: `UPDATE … SET status = 3 WHERE id = R AND status = 2 AND <lease>` matches one
   row. `SettleAsync` returns true.
4. Result: R is `settled`; the escrow still holds 10,000; A and B are each down 5,000; A's 9,900 is never paid; 100 of rake
   is never booked. `uq_round_live` is free, so the next round opens and the game goes on. The only way back is to bypass
   the transition trigger (V006:100-105 refuses 3 → anything, even for the owner).
   The same holds for `VoidAsync` with a round that is frozen in between (5 → 4 with the stakes left in escrow).

**What I checked trying to refute it**
- Every production caller observes the status first: DRIVER:359-366 (reads `Closed`, then settles), DRIVER:375-376,
  DRIVER:431-443. In status 2/5 no batch can write a position (STORE:523-524, 570-576), so today's driver cannot reach
  step 2. This is why the finding is MEDIUM and not CRITICAL.
- A stale NON-empty read is caught: for a settlement the stale rows have no outcome (STORE:409-412), for a void the escrow
  no longer equals the stale stakes (STORE:429-432). Only the empty read slips through, because that path never opens the
  ledger transaction and so never meets the brake.
- The reconciler would notice afterwards (`EndedRoundEscrowIsEmpty`, RECON:102-111) — an alarm, not a prevention.
- The store's contract invites the call: "false when it is not closed" (STORE:299-300), and the tests call `SettleAsync` on
  an open round (`backend\tests\Platform.Ledger.Tests\TaiXiu\TaiXiuRoundStoreTests.cs`:446).

**Why the tests miss it** — every test calls settle/void either on a round already frozen, or on an open round that
already has bets (ledger path, refused by the status condition), or with nothing happening in between
(TaiXiuRoundStoreTests:417-455; `TaiXiuRaceTests.cs`:29-78 races settle against void only after close/freeze returned).

**Proof sketch**
- Statement level (no seam needed): play a round to `closed` with A Tài 5,000 and B Xỉu 5,000; as `platform_app` execute
  the very statement the fast path sends (STORE:321-325 with the lease parameters). Assert it is refused. Today it
  succeeds: the round is settled with 10,000 in escrow.
- Race level: give the store an internal seam for the positions read (as `BetWriter` has for its post, WRITER:63-71);
  block it after it returned an empty list; post two bets, make the round due, close; release. Assert
  `status = 2` and escrow = 10,000 and `SettleAsync` = false. Today: status 3, escrow 10,000.

**Suggested fix direction** — make both paths self-validating instead of trusting the caller: add
`AND NOT EXISTS (SELECT 1 FROM game.round_player WHERE round_id = r.id)` to the fast-path statement, and in the ledger path
re-read the positions inside the work, after the transition, and pay from that read (the pre-read stays only as the lock
list; the ledger already refuses a posting outside it, LEDGER:229-236).

**Confidence** — high that the hole exists as described (two statements, no shared snapshot, terminal status); high that
the current driver cannot reach it.

---

### M-2 [MEDIUM] A stored outcome is not write-once: the runtime role may rewrite `round_player.(stake, refund, payout, rake)` and `bet.refund` in any round status, and a rewrite that keeps the sums is paid without any alarm

**Where**
- V006:207 `GRANT UPDATE (stake, bets, refund, payout, rake) ON game.round_player`, V006:210 `GRANT UPDATE (refund) ON game.bet`
  — unconditional. V006:209 and 206: `INSERT` on `game.bet` / `game.round_player` is not tied to the round's status either.
- V006:95-125 — the only trigger is on `game.round`; it protects dice, `matched`, `closed_at`. V006:160-162 — the CHECK on
  the outcome only bounds each column.
- V006:6-7 and 143-144 claim "its dice and outcome never change once drawn" and "settlement pays exactly them";
  DESIGN:730-733 rests the approved reading of money rule 19 on it ("the DB forbids every path but paying exactly that number").
- STORE:399-437 — the settlement pays whatever is stored; the brake compares totals only.
- RECON:126-158 — the reconciler compares totals only (see M-3).

**Scenario**
1. Round closed: A (Tài) stake 5,000, refund 0, payout 9,900, rake 100; B (Xỉu) stake 5,000, refund 0, payout 0, rake 0.
   Both were told so by `1004`.
2. A statement issued under the runtime role — a bug in a later change, a repair script run with the app's credentials —
   executes `UPDATE game.round_player SET payout = 0, rake = 0 WHERE player_id = A` and
   `… SET payout = 9900, rake = 100 WHERE player_id = B`. Both pass V006:160-162.
3. `SettleAsync`: escrow 10,000 = stakes 10,000; returned 9,900 + rake 100 = 10,000 (STORE:429-437). B, who lost, is
   credited 9,900; A gets nothing.
4. `LedgerReconciler` reports clean: escrow 0, Σ stake = Σ(refund + payout + rake), rake 100 booked.

No code path issues that statement today — I looked for every writer of these columns: the batch upsert (STORE:585-606),
the close (STORE:210-247), nothing else. The defect is that the guarantee is a convention where the header says it is
structure, and that neither the brake nor the reconciler would notice the breach.

**Why the tests miss it** — the two brake tests tamper so that a SUM breaks (TaiXiuRoundStoreTests:500-549), as the
owner. No test tries the runtime role against a stored outcome (the ledger has such a suite; the game schema has only
`The_runtime_role_cannot_insert_a_round_past_open`, :650-663, and the `placed_at` one, :394-403).

**Proof sketch** — close a round with a winner and a loser; through `db.App` (runtime role) swap their `payout`/`rake`;
assert `PostgresException` (privilege or an assert-only trigger). Today it succeeds; then `SettleAsync` returns true, the
loser's balance rises by 9,900, and `RunAsync` is clean. Mutation for the new check: drop the trigger ⇒ this test red.

**Suggested fix direction** — an assert-only trigger on `game.round_player` and `game.bet` (allowed by `CLAUDE.md` §8):
`stake`/`bets` change, and rows are inserted, only while the round is in status 1; outcome columns go from NULL to a value
once, and only in the transaction that closes the round (round still 1 under its row lock); nothing changes afterwards.

**Confidence** — high (grants and trigger read directly); the exposure needs a statement that does not exist today.

---

### M-3 [MEDIUM] The reconciler's round checks compare per-round totals only: money paid to the wrong player, or an outcome that contradicts the dice, reconciles clean

**Where** — RECON:102-111 (ended escrow = 0), :113-124 (live escrow = Σ bets), :126-138 (Σ stake = Σ outcome), :140-158
(Σ rake = booked rake), :161-170 (schedule). None joins `ledger.entry` to a player's position, none reads `die1..3`,
`rake_bp`, `matched` or `game.bet` per player. RECON:13-14 states the purpose: "the alarm when someone bypassed them, for
example by hand as the owner".

**Scenario** — the state of M-2 step 2 produced by hand as the OWNER (the case the reconciler exists for), or any future
regression in the pairing of player and amount in `PayOutPostings` (STORE:399-425) or in the bet postings (STORE:659-662):
the loser is paid 9,900, or A's stake is debited from B. Escrow, outcome sum and rake all still match ⇒ "Reconciliation
clean". Also unseen: an outcome whose winner is not the dice's (payout > 0 on the losing side), a `matched` that is not
each side's matched total, `round_player.stake ≠ Σ game.bet.amount`, `round_player.refund ≠ Σ game.bet.refund`, and an
escrow account whose owner is no round (the checks start from `game.round`).

**Why the tests miss it** — each check has exactly one break that makes it fire
(`backend\tests\Platform.Ledger.Tests\Reconciliation\RoundReconciliationTests.cs`:41-112), all of them changing a total.

**Proof sketch** — `PlayAsync` to a closed round; as owner swap `payout`/`rake` between winner and loser; settle; assert
the report is not clean. Today it is clean.

**Suggested fix direction** — pure-SQL checks, cheap per round: for status 2/3, per player, `side = winner(die1+die2+die3 > 10)`
⇒ `rake = floor((stake − refund) × rake_bp / 10000)` and `payout = 2 × (stake − refund) − rake`, else both 0; per side
`Σ(stake − refund) = matched`; per player `stake = Σ bet.amount`, `refund = Σ bet.refund`; for status 3 (4), per player, the
entries of the round's settle (void) transaction on that player's main = `refund + payout` (`stake`).

**Confidence** — high (five queries read in full).

---

### M-4 [LOW] `BetWriter` answers "busy" for a batch that may be applied: after an attempt with an unknown outcome, a later attempt that fails any other way ends the batch as "nothing was applied"

**Where** — WRITER:180-186 (unknown ⇒ resend), WRITER:187-199 (anything else ⇒ "nothing was applied … answered busy"),
WRITER:180 filter `&& !stop.IsCancellationRequested` (on dispose an unknown outcome also falls into 187-199), WRITER:111
(dispose cancels the batch in flight). The reads around the ledger call are outside its error contract: STORE:470
(`FindAccountsAsync`), STORE:477 (`EnsureAccountAsync`), STORE:504 and 672-688 (`ReadAppliedBatchAsync`).
`backend\src\Platform.Core\Ledger\ILedger.cs`:16-21: any other exception "says NOTHING about the key". DESIGN:463 says the
writer "stops only after the batch in flight has a known outcome".

**Scenario** — attempt 1: the connection drops at COMMIT after the server committed ⇒ `LedgerOutcomeUnknownException`
(LEDGER:617-622); A's 50,000 is in the escrow. Attempt 2, 0.5 s later: the pre-claim read at STORE:470 raises a
PostgresException Npgsql does not class as transient (42501 or XX000 while a migration runs next to the hosts, 0A000
"cached plan must not change result type") ⇒ WRITER:187-198 ⇒ A reads "Hệ thống đang bận, vui lòng thử lại" and bets
50,000 again: 100,000 staked where 50,000 was meant. No coin is created or lost — the first bet is real, shows in the
next `1005` snapshot and settles normally — but a bet was both taken and answered as not taken.

**What I checked** — errors raised inside the ledger call cannot produce this: an applied key short-circuits to
`AlreadyApplied` before the work runs (LEDGER:558-576), and every transient class maps to "resend" (LEDGER:476-491,
WRITER:220-221). Only the three reads outside the call, and the dispose path, can. On dispose no socket is left to mislead
(the drain closes them first, `backend\src\Platform.GameHost\Realtime\SocketDrain.cs`:92-104); the metric
`taixiu.bets{busy}` is then wrong by those bets.

**Why the tests miss it** — `A_batch_that_fails…` fails on the FIRST attempt
(`backend\tests\Platform.GameHost.Tests\BetWriterTests.cs`:104-118); `…unknown is sent again…` ends in success (:38-51).

**Proof sketch** — `HeldLedger.Failures = [UnknownOutcome(), new InvalidOperationException()]`, with the fake recording
that the first call "applied"; assert the bet is not answered busy (it is resent or read back).

**Suggested fix direction** — once any attempt of a batch was "unknown", a later non-unknown failure must not answer:
keep resending, or read the bets back by `request_id` before answering. Align DESIGN:463 with what dispose really does.

**Confidence** — medium: the sequence is real by reading; it needs two faults in a row.

---

### M-5 [LOW] `RoundOutcomeReturnsItsStakes` is blind to NULL: a closed or settled round whose positions all lack an outcome is not reported

**Where** — RECON:126-138: `HAVING sum(p.stake) <> sum(p.refund + p.payout + p.rake)`.

**Scenario** — status 2, two positions, all three outcome columns NULL on both (a position written after the frozen set
into a round that closed empty, or a by-hand reset). `sum(NULL)` is NULL, `10000 <> NULL` is NULL, `HAVING` drops the
group: no violation. (With only SOME rows NULL the sums differ and it does fire.) The settlement refuses such a round
(STORE:409-412), so the game stands still and `GameKeepsItsSchedule` fires after `pay_ms + 60 s` — the right alarm is
replaced by a vaguer one.

**Why the tests miss it** — the one break adds 1 to a payout (RoundReconciliationTests:71-82).

**Proof sketch** — as owner set `refund = payout = rake = NULL` on every position of a closed round; assert
`RoundOutcomeReturnsItsStakes` is reported.

**Suggested fix direction** — `IS DISTINCT FROM`, or count rows with a NULL outcome in status 2/3 as violations.

**Confidence** — high (SQL three-valued logic).

---

### M-6 [LOW] `GameKeepsItsSchedule` only looks at live rounds: a game that stopped between two rounds is never reported

**Where** — RECON:161-170 (`WHERE r.status IN (1, 2, 5) AND now() > closes_at + …`).

**Scenario** — the last round is settled and no round opens any more (`OpenAsync` keeps returning null or throwing,
STORE:147-151; or no host takes the lease). There is no live row, so the check has nothing to examine and the report is
clean while the game is dead. DESIGN:596 describes the check as "the game stands still".

**Why the tests miss it** — the test makes a live round overdue (RoundReconciliationTests:100-112).

**Proof sketch** — settle a round, move its `closed_at` an hour back as owner, keep a lease alive; assert a violation.

**Suggested fix direction** — also report when no round is live and the newest ended longer ago than `pay_ms + 60 s`
while `game.lease` is held and not expired.

**Confidence** — high for the gap; low for how likely the state is.

---

### M-7 [LOW] The settlement's time, and the recovery's decision to void, are taken on the host's clock — the database never checks them (DESIGN R9 says every time decision is the database's)

**Where** — DRIVER:333 and 359-364 (`now = _time.GetUtcNow()` against `closed_at`, a database time); STORE:321-325 (the
settle transition has no time condition; compare the close, STORE:188); DRIVER:319 (recovery: `_time.GetUtcNow() >= ClosesAt`);
DESIGN:718 (P5-R9) and DESIGN:660 (V12: settle COMMIT ≥ `settle_at`).

**Scenario** — the database moves to another machine (R9's own premise) and the game host's clock runs 3 s ahead.
`closed_at` = 12:00:00.0 (database). The driver believes it is 12:00:06.5 when the database says 12:00:03.5 and settles:
the lobby balance (pushed `310`) shows the win 2.5 s before the client reveals the dice. Bets are frozen, so no coin is at
stake — the result leaks early, which is what DESIGN:399-403 set out to prevent. The same skew lets a host that takes the
lease within 3 s before `closes_at` void a round the database still considers open.

**Why the tests miss it** — one machine, one clock (`RoundDriverTests.cs`:49 asserts `SettledAt ≥ ClosedAt + 6 s`).

**Proof sketch** — a `FakeTimeProvider` 3 s ahead for the driver over the real store; assert `settled_at ≥ closed_at + 6 s`.

**Suggested fix direction** — add `AND clock_timestamp() >= r.closed_at + $delay` to the settle transition for the
scheduled call (the drain's "settle now" passes zero), and compare `closes_at` in SQL for the recovery.

**Confidence** — high for the code; harmless while host and database share a machine.

---

### M-8 [LOW] `OpenAsync` does fallible work after its COMMIT while still holding the connection, and asks the pool for a second one

**Where** — STORE:124 (`await using var connection` lives to the end of the method), :162 (COMMIT), :166-167
(`EnsureAccountAsync`, then `ReadRoundAsync`, each on another pooled connection). `CLAUDE.md`:156-157: nothing after COMMIT
may throw or wait, least of all for a second connection while holding the first.

**Scenario** — the pool is exhausted (a storm of reads): the round is committed, the method waits for a second connection
while holding one, then throws. The driver logs a failed turn (DRIVER:199-213) for a round that opened; the "opened" line
and counter never appear (DRIVER:397-398). Money is unaffected: the escrow is created by the first batch (STORE:477).
With one driver per host it cannot starve the pool by itself.

**Why the tests miss it** — no test exhausts the pool around an open.

**Proof sketch** — a store over a data source with `Maximum Pool Size = 1`: `OpenAsync` must return the round, not time out.

**Suggested fix direction** — release the connection before the escrow step (scope the `await using` to the transaction),
or read the round back in the same transaction and leave the escrow to the first batch.

**Confidence** — high.

---

### M-9 [LOW] The third money check proves the login is live, not that it is the bettor's

**Where** — STORE:538-554 (`SELECT l.id … WHERE l.id = ANY($1) AND <live>`), `backend\src\Games.TaiXiu\BetAdmission.cs`:71
(`liveLogins.Contains(bet.LoginId)`); the pair comes from the session
(`backend\src\Platform.GameHost\Games\TaiXiu\TaiXiuCommands.cs`:66).

**Scenario** — none from the wire today: both ids are the server's session values. A `BetRequest` built with player P and a
live login of player Q (a future caller, a bot path in P7) would pass the check and debit P.

**Why the tests miss it** — `TaiXiuWorld.Bet` always pairs a player with its own login
(`backend\tests\Platform.Ledger.Tests\TaiXiu\TaiXiuWorld.cs`:101-102).

**Proof sketch** — a bet of player A carrying B's live login must be refused `SessionEnded`.

**Suggested fix direction** — select `(l.id, l.player_id)` and admit a bet only when both match.

**Confidence** — high (defence in depth only).

---

### M-10 [LOW] Checkpoints that were never mutated: the close's last fence, and the order of bets inside one batch

**Where** — STORE:253 (`HeldBy` on the final UPDATE of the close) and STORE:619-621 (`WITH ORDINALITY … ORDER BY v.arrival`).

**Scenario / why it matters**
- The claim at STORE:189 checks the lease with the snapshot taken BEFORE it waits for the batches in flight (up to
  `lock_timeout`, 5 s); the fence that counts is the one at :253. Removing it leaves every test green, because the test
  that loses the lease (TaiXiuRoundStoreTests:70-87) is already refused by the claim.
- Balancing refunds "from the newest bet back" by `game.bet.id` (STORE:717, `backend\src\Games.TaiXiu\RoundRules.cs`:121-134).
  Inside one batch the ids follow arrival only through that `ORDER BY`. No test closes a round whose heavier side has two
  bets of different players from ONE batch (TaiXiuRoundStoreTests:290-357 use separate batches). Without the ordering, in a
  batch [A Tài 100,000 then C Tài 100,000] against Xỉu 100,000 the refund could go to A instead of C: no coin created, the
  wrong player plays.

**Proof sketch** — (a) hold the round FOR SHARE from an owner transaction, start `CloseAsync`, hand the lease to another
host, release: the close must return false. (b) one batch with A then C on the heavier side; assert C's bet has the refund.

**Suggested fix direction** — add the two tests and run both mutations (`CLAUDE.md` §4).

**Confidence** — high that the tests do not pin them; the code itself looks right.

---

### M-11 [LOW] Comments and documents that say more than the code does

- STORE:299-300 "True once the round is settled, by this call or an earlier attempt" — for a round without positions an
  already-settled round answers false (STORE:327-334: 0 rows). Harmless to the driver (DRIVER:373).
- STORE:319 "read once, they are what the transaction will find" — only if the caller saw status 2/5 first (M-1).
- V006:7 "its dice and outcome never change once drawn (same trigger)" — the trigger covers the round row only (M-2).
- WRITER:189-190 "nothing was applied (the ledger rolled it back)" — not after an unknown attempt (M-4).
- DESIGN:463 "the bet writer stops only after the batch in flight has a known outcome" — `DisposeAsync` cancels it (WRITER:111).
- DESIGN:718 (R9) "every time decision is on the database's clock" — not the settlement, not the recovery (M-7).

---

## Suspicions (unproven)

- **The close can be starved by bet batches.** To my knowledge PostgreSQL lets a new `FOR SHARE` locker join the share
  lockers already on a row without queuing behind a waiting `FOR NO KEY UPDATE` (STORE:190 against STORE:524). With two
  hosts each draining a backlog after `closes_at` (every late batch still takes the share lock before it is refused), the
  claim could wait until the backlog ends or `lock_timeout` cancels it (the driver retries, DRIVER:199-213). Liveness only;
  measure "close lag" in the P5.5 load run at the break point.
- **`INSERT … SELECT … ORDER BY` assigning identity values in sort order** (STORE:615-622) is how PostgreSQL behaves, not a
  documented guarantee I could cite; M-10 (b) pins it by test.
- **A database stall of 6 s or more that spans `closes_at` voids the round instead of closing it late**: the self-fence
  drops the lease (DRIVER:275-283), the same host takes it back at once (STORE:49) and recovery freezes a round that is
  open past its close (DRIVER:319-321), where DESIGN:635 says a slow database means "go on from the same place". And a
  transient error inside that recovery flips the outcome again: the next turn closes the round with dice
  (DRIVER:344-350), since recovery runs once. Refund or late play — no coin either way; for the driver's reviewer.
- **A `1000` reply delivered after `1004`** (a batch that committed just before the close, or read back after it:
  STORE:670-688 returns the totals before balancing) redraws the unbalanced totals — the effect HOP-DONG §3.2 forbids for
  `1008`. Display only; for the narration's reviewer.
- **One settlement for N players is one transaction, one outbox row with N entries and N + 2 account locks** (STORE:344-377,
  LEDGER:795-853). Not measured beyond P1's 4,000 legs.
- **`PostBetBatchAsync` opens an escrow account for whatever round id it is given before it knows the round exists**
  (STORE:477 runs before STORE:523-531). Unreachable from the wire (the id comes from the host's view, TaiXiuCommands:61-66).

---

## Checked and found sound

**Bets against the frozen set**
- A bet is in the frozen set exactly when its batch committed before the close's claim: the batch reads the round `FOR SHARE`
  inside its transaction (STORE:523-524); the close first takes the row `FOR NO KEY UPDATE` (STORE:184-203), only then reads
  the bets with a new snapshot (STORE:207). Proven both ways: `TaiXiuRaceTests.cs`:85-110 and :117-145.
- The batch's "open" flag sits in the SELECT list, evaluated before a lock wait — still right: if the row changed while it
  waited (close, freeze), PostgreSQL re-evaluates on the new version (refusal proven at TaiXiuRaceTests:103-109); if it did
  not change, the round is still open and the clock was read before the close time.
- Freeze-to-void waits for batches the same way: a plain UPDATE on the row they share-lock (STORE:284-292); a late batch
  reads status 5 and takes nothing (TaiXiuRoundStoreTests:459-481).
- A round past its close time takes no bet even before it is closed (STORE:524; test :210-225); a close is never early
  (STORE:188; test :405-415). Both on `clock_timestamp()`.
- No deadlock between batch, close and settlement: a batch locks accounts in ascending id (LEDGER:207, 580-584;
  `V002_ledger_foundation.sql`:323-334), then the round row; after that it waits for nobody. The close locks only the round
  row and then rows no live batch holds. The settlement locks accounts, then the round row.
- Batches of one round are serialized by the escrow row (STORE:490), so positions read under the lock (STORE:556-567) are
  current; a concurrent bet on the other side from another host is refused (BetAdmission.cs:81-84; STORE:590-592, 608-613).

**Exactly once**
- Close and freeze exclude each other: both demand status 1 (STORE:253, 288); 1,000 raced rounds end one way each
  (TaiXiuRaceTests:29-78).
- Settle and void: one key per round and kind (STORE:350), the transition inside the same ledger transaction
  (STORE:362-372), `AlreadyApplied` ⇒ true (STORE:378); a second settle moves nothing (TaiXiuRoundStoreTests:436-455); a
  crash at every fault point leaves status and money untouched and the retry completes (:560-606).
- 2 → 3 and 5 → 4 are the only ways out and cannot cross (V006:100-105; tests :610-632); dice, `matched` and `closed_at` of
  a closed round cannot change (V006:107-112; test :634-648).
- A batch resent under its key is applied once and read back by `request_id` (STORE:479, 502-504, 670-692; test :227-247);
  the writer resends the same object under the same key (WRITER:172-186; BetWriterTests:38-51); keys cannot collide
  (per-process instance + counter, WRITER:51, 171-172).
- The intent covers every bet of the batch (STORE:695-704); a deadlock retry leaves nothing of the earlier run
  (STORE:493-494; LEDGER:476-481); a batch that takes nothing rolls back and leaves its key free (STORE:573-576, 506-509;
  test :191-208).
- A COMMIT without an answer is never retried inside the ledger and never read as failure (LEDGER:606-623).

**Money arithmetic**
- `Σ refund + Σ payout + Σ rake = Σ stake` to the coin: the rake is the one division, floored in `Int128`
  (RoundRules.cs:167-168), the payout a subtraction (:150), checked again at :158-161; 200,000 random rounds
  (`backend\tests\Games.TaiXiu.Tests\RoundRulesTests.cs`:178-250).
- Balancing: only the heavier side, exactly the difference, from the newest bet back, at most one partial refund
  (RoundRules.cs:116-136; tests :41-63, :208-227); a tie refunds nothing (:79-90); an empty side refunds the other whole
  with no rake (:65-77).
- No overflow: stakes of a round ≤ 2^53 − 1 (RoundRules.cs:109-114, escrow CHECK `V002`:146), so `2m ≤` total stake; sums
  are `checked` (STORE:414-423, 434).
- The brake: escrow = Σ stake and Σ(refund + payout) + Σ rake = Σ stake, else nothing is paid (STORE:429-437; tests :500-549).
- A loser's zero credit is dropped, not posted (`backend\src\Platform.Core\Ledger\LedgerCommand.cs`:71-74); the rake is
  posted once per round (STORE:440-443); the escrow is debited exactly its stakes (STORE:439).
- Bets: amount ≥ the round's minimum ≥ 1 and ≤ 2^53 − 1 (TaiXiuCommands.cs:89; BetAdmission.cs:76-79; V006:184); a
  player's bets in one batch spend one locked balance in arrival order (BetAdmission.cs:86-103; `BetAdmissionTests.cs`:53-62);
  a balance that was not read throws (:88-93).
- Dice: `RandomNumberGenerator.GetInt32(1, 7)`, no argument that could choose a face (`backend\src\Games.TaiXiu\Dice.cs`:52-55);
  Tài ⇔ total > 10, no triple rule (:27; RoundRulesTests:126-134); chi-squared over 10^6 faces
  (`backend\tests\Games.TaiXiu.Tests\DiceTests.cs`:27-44). A re-roll after an unknown close is safe: the second close waits
  on the row and finds status 2 (STORE:188-190, 253).

**Lease and drivers**
- Every transition statement carries the fence (STORE:134, 189, 253, 288, 324); a holder that lost the lease can do none
  (test :70-87). The fence is checked per statement, not locked with the lease row, so a write can commit just after the
  lease changed hands — harmless: each such write is also conditional on the status, and two drivers then meet on the round
  row or on the idempotency key (LEDGER:544-576).
- One live round per game (V006:91; STORE:135; test :111-127); the runtime role cannot insert a round past open (V006:200;
  test :650-663) and cannot delete anything (V006:195-210).
- The driver never compensates on an error: it repeats the same step under the same key (DRIVER:199-213, 359-383).

**BetWriter and the bet command**
- "Taken" is answered only from a returned, committed result (LEDGER:609-627 → STORE:502 → WRITER:201-210 →
  TaiXiuCommands.cs:66-73); a full queue answers busy at once (WRITER:80-86); every bet still pending when the writer ends
  is answered (WRITER:118-121, 153-165); a bet never moves to another batch (WRITER:134-150).
- `PostWithinLockedAsync` as used here keeps its contract: the work writes only through the context (STORE:523-653), posts
  only to locked accounts (LEDGER:229-236), its own database errors reach the caller unrelabelled (LEDGER:223-227), and
  every fault point applies nothing (`PostWithinLockedTests.cs`:135-157).

**Reconciler** — each of the five round checks fires on its own break and only on it (RoundReconciliationTests:41-112), and
all run in one read-only REPEATABLE READ snapshot (RECON:181-225).
