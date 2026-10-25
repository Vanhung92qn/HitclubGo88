# rs1 — P6.2a, the card tables' store and real money (V013, `CardTableStore`)

Reviewed: `p6/store` at `4982a33` (diff `75a8c1e...4982a33`). One pass, money only.
Probes: scratch worktree `C:\SourceCode-rv3` (detached at `4982a33`), one untracked file
`backend/tests/Platform.Ledger.Tests/Tables/Rs1ProbeTests.cs` — 9 tests, all green, each passes when the
behaviour its name states is real. Nothing committed; `C:\SourceCode-s` not touched.

Note for the lead: `C:\SourceCode-s` now stands at `ee408c1`, past the tip I was given. Of the files in scope only
`CardTableStore.Seats.cs` differs from `4982a33` (commit `3065ac2`, a seat attempt cancelled before it is sent — no
money); `Money.cs`, `Slots.cs`, `CardTableStore.cs`, V013 and the ledger are byte-identical to `4982a33`.

## Result

**CRITICAL 0 · HIGH 0 · MEDIUM 0 · LOW 5.** Nothing above LOW: I found no way for coins to be created, destroyed,
paid to the wrong account, moved twice, or left with no door, through the store as written.

## Answer to item 6 (the schema as a second wall)

V013 alone refuses four of the five: a second live round at a table (`uq_card_round_live`), results written outside
the settling transaction (`card_round_seat_assert_settling`, the `xmin` test), a round whose hold differs from its
seats' (`card_round_seat_assert_insert` + the deferred count), any move out of settled or voided (`GAM11`). Column
privileges hold as stated (32 denied statements of the author's test; I found no column that is writable and should
not be).

It does **not** refuse the fifth — see L1.

## LOW (one line each)

- **L1 — CONFIRMED (ProbeA1, ProbeA2).** V013 accepts a round moved `1 → 2` with **none**, or only **some**, of its
  seats' results: nothing ties `status = 2` to "every seat has its five results" (`V013_card_tables.sql:280-290`,
  `:302-333`, `:461-487`). As the runtime role: `UPDATE game.card_round SET status = 2, ended_at = …, collected = 0,
  rake = 0, record = '\x01', record_format = 1 WHERE id = X` commits; the seats can never be written afterwards
  (`GAM13`), `VoidAsync` answers `RoundSettled`, `SettleAsync` throws, the stacks keep the holds. Unreachable through
  the store (`CardTableStore.Money.cs:602-606` compares what was written with the round's seats and rolls back).
  Smallest fix: one deferred, assert-only constraint trigger on `game.card_round` (`AFTER UPDATE … WHEN (NEW.status =
  2)`) raising when a seat of the round has `net IS NULL` — or say in V013's header that this one is reconciliation's.
- **L2 — CONFIRMED (ProbeB).** A notice the notice table refuses (empty, or over 1,000 characters:
  `ck_player_notice_body`, V013:512) makes `VoidAsync` answer `Invalid`, and the rung down from an invalid void is the
  quarantine: `SweepRoundsInDoubtAsync(…, voidedNotice: 1,001 chars, …)` answered `DoubtSweep(0, 1, 0)` with both
  stacks still held. The same text given to `QuarantineAsync` throws out of a sweep pass. Callers pass constants
  (`TableWords`), so this is a wrong constant away, not play. Fix: check 1…1,000 up front and throw
  `ArgumentException` in `VoidAsync`, `QuarantineAsync` and the two sweeps (`Money.cs:756`, `:872`; `Slots.cs:45`, `:145`).
- **L3 — CONFIRMED (ProbeC).** `Turns` / `MachineTurns` are braked only by `ck_card_round_seat_net`: a settlement with
  `MachineTurns > Turns` (or a negative count) is `Invalid`, whose rung down is the void of a round that was fairly
  played. Brake them in C# with a named line, or accept it knowingly.
- **L4 — INFERRED.** `PostgresLedger` tells only `LDG…` at COMMIT as "rolled back" (`PostgresLedger.cs:634-651`); V013's
  own deferred trigger (`trg_card_round_assert_seats`, `GAM14`) failing at COMMIT would be told
  `Unknown(CommitUnanswered)` on every attempt — a table resending for good, no coin moved. Unreachable while
  `HoldInsertSql` writes exactly `dealt` seats (`Money.cs:262-266`).
- **L5 — CONFIRMED (ProbeD).** `ck_card_round_money`'s `floor(collected::numeric * rake_bp / 10000)` ROUNDS before the
  floor once the quotient passes 1e16 (one coin above the C# brake). Above 2^53, so no amount of the platform reaches
  it; `div(collected::numeric * rake_bp, 10000)` is exact.

## What I tried and could not break

1. **Twice / not at all.** Hold × refusal on `card_hold_answer`'s primary key, both orders: a hold's claim that waits
   for a refusal being written answers that refusal (ProbeF); a refusal written while a hold is uncommitted waits and
   then replays; a crash between the rollback and the refusal leaves an id nobody was answered for. No attempt of a
   hold can commit after `Refused`: an attempt is client-driven, only a COMMIT already sent can still land, and that
   one holds the ledger key, so the later attempt is `Unknown`, never a refusal. Settlement × void: same accounts
   locked first, then `status = 1` on the round's row; a late one of either kind is refused by the status even when
   the stacks were refilled by the next round. Settlement × quarantine (no account lock): both orders meet on the
   row (ProbeG1, ProbeG2). Replays: every value of a hold and of a settlement is in its intent; a void's is the id alone (decided).
2. **Created / destroyed.** Every posting set sums to zero for 2–4 seats, net = −hold (no main entry, `balance_after`
   from the locked balance), a winner below zero, rake 0, collected 0; `Normalize` and the ledger's deferred check stand
   behind it. Brake and CHECKs agree at the edges up to 2^53 (Int128 in C#, bigint/numeric in SQL; L5 beyond).
3. **Stuck.** A stack is non-zero only while its player has a round playing or quarantined (hold, settle and void each
   move the status and the coins in one transaction; a hold demands stack = 0). Playing rounds are named by the sweep
   (`least(epoch, current)`), or by the resolver (closed table, database clock); quarantine is the designed stop.
4. **Fence and switch.** The latch holds in the interleaving the author's tests do not make: check statement begun,
   table closed, latch reached afterwards → `TableNotOpen`, nothing held (ProbeE). A fenced host's settlement is
   refused or excluded by status; the switch is read inside the hold's transaction, as game #1 reads it.
5. **Unknown outcomes.** Traced every exit: before COMMIT → `Unavailable`; waiting on the key → `Unknown(KeyHeld…)`;
   COMMIT sent → `Unknown(CommitUnanswered)`; the only failure after a COMMIT told as `Unavailable` is the
   settlement's read-back, which the contract names. No definitive answer is given while an earlier attempt holds the key.
