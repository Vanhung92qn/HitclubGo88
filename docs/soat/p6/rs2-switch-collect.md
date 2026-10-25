# rs2 — P6.2b (switch, collect, operator void, resolver) + P6.6 host (retire, heartbeat, gamehost.sh)

Reviewed `lead/next` @ `43898d2` in `C:\SourceCode-int`, read-only via `git show` / `git diff ec78afa 43898d2`. No test
was run and no worktree was made (reading was enough; nothing to clean up).

**Result: 0 CRITICAL · 0 HIGH · 2 MEDIUM · 3 LOW.** No path found that creates, destroys, double-moves or misroutes a coin.
Both MEDIUMs come from one root cause: a slot can be left SERVING or RETIRING with no live holder, and nothing in the
system can then move it on. Only the holder's own `MarkStoppedAsync` takes a slot from 2 to 0, and nothing at all takes an
unheld slot out of 1. `gamehost.sh` will not start a colour whose slot is not 0, and `tables-void` treats a dead holder as
alive.

---

## M1 — MEDIUM — Holds at the open tables of a colour that died mid-retirement have no door (INFERRED; each step read)

**Case.** The old colour retires. Its retirement does not finish within limit + 30 s: for example, the database is
unreachable around `retire_by`, and the tables' voids sit in `UntilKnownAsync`. `finish_retiring` then drains it anyway
(`gamehost.sh:217-221`). The drain's `Directory.StopAsync` is cut off at the 75 s ShutdownTimeout or the 90 s Docker kill
(`TableHost.cs:176`). The tables' rows stay OPEN with rounds PLAYING. The slot keeps `incarnation` set (`ReleaseAsync` is
never reached) and `state = 2`.

From then on, every door is shut:
- `tables-void` refuses with `PlayingAtALiveTable`. Its "host holds it" test is `incarnation IS NOT NULL AND epoch =
  host_epoch` (`CardTableStore.Money.cs:988,1009`), which ignores the heartbeat, so a dead holder still counts as alive.
  Its advice, "close its table first", needs a live host to read `close_requested_at`.
- The resolvers (the worker's and both hosts') look only at CLOSED tables (`CardTableStore.Slots.cs:160`).
- `gamehost.sh` gets stuck for good:
  - Step 0 finds the slot retiring. It waits 630 s for a colour that is not running, "drains" it (it is not running),
    and flips ACTIVE (`gamehost.sh:271-276`).
  - Step 1 then refuses to start that colour, because its slot is "retiring", not stopped (`gamehost.sh:316-321`).
  - Every later deploy waits 10.5 min and exits 1.
- Reconciliation is silent for 90 min. After that, `NoCardRoundOutlivesItsHost` says "restart it". The only way to do
  that is a hand-run `docker compose --profile <colour> up` outside `gamehost.sh`, which the compose header says never
  happens.

**What the ledger and the player see.** Each seated player's hold stays in their `player_table_stack`. Their join is
refused with `StrandedStack`. No coin is lost, but none of it can be released by any tool until someone starts that colour
by hand. Its claim keeps state 2, its sweep voids and refunds, and its first beat marks the slot stopped.

**Smallest fix (either one is enough for the money).**
- (a) `gamehost.sh` steps 0 and 1: if the slot is retiring and its colour is not running (or `heartbeat_age` > 6 s),
  START that colour, wait until it is `stopped`, then drain it. Do not wait 630 s and refuse.
- (b) `OperatorVoidAsync`: also accept a playing round at an open table when its slot's heartbeat is older than
  `LiveWithin`. Exactly-once still holds, because a void and any late settlement meet on the round row and the seats'
  account locks.

## M2 — MEDIUM — The designed recovery ("switch back to the retiring slot") does not restore play, and leaves the deploy stuck (CONFIRMED by code; chain INFERRED)

The design §4.4 step 3 and VAN-HANH §16 both say: if the new colour dies mid-retirement, run `tables-switch --to <old
slot>`, and the old colour serves again. The database does what they say (`CardTableServingTests.cs:149`). The host does
not:
- `TakesNewSeats` requires `!_retired`, and `_retired` is never cleared (`TableHost.cs:105, 396-401`: "A retirement is not
  undone in this process"). After the switch back, the old process seats nobody. The switch also sets the new colour
  retiring, so its process is `_retired` too. NO slot takes new seats.
- The `gamehost.sh` run still sitting in `finish_retiring(old)` never sees "stopped", because the slot is now serving.
  After limit + 30 s it drains the colour the database says SERVES (`gamehost.sh:217-221, 341`). Any round still playing
  there is voided (reason Stop) and refunded, on a slot with no `retire_by`. Release sets `incarnation = NULL` but leaves
  `state = 1`.
- The next deploy picks as its idle colour the one whose slot is "serving" (unheld), and refuses it (`gamehost.sh:316-321`).
  The only way out through the database is to switch away from the unheld serving slot. That turns it RETIRING with no
  holder (`CardTableStore.Serving.cs:161-166`), which never reaches 0, and then M1's 630 s wait plus refusal repeats on
  every deploy.

A similar strand comes from `switch_to` (`gamehost.sh:255-265`). Attempt 1 applies, but its answer is lost (exit 4).
Attempts 2–5 also get 4 because the database or worker is unreachable for about 8 s. The script then runs `rm -sf` on the
new colour, which is by now the serving slot. That slot is left serving and unheld, the old one retires and stops, and
nothing serves cards. Same stuck deploy.

**Ledger and player.** The money is right: drains void and refund. But card play stops entirely, and every deploy after
that fails until someone intervenes by hand. One round can also be voided at 630 s on a slot told to serve.

**Smallest fix.**
- `finish_retiring`: stop waiting, and do not drain, when the slot it waits for reads `serving` again. Set ACTIVE to that
  colour.
- `ReleaseAsync`: set a retiring slot to 0 when it releases it with nothing left.
- `SwitchServingSql`: send an UNHELD serving slot straight to 0, not 2.
- Host: either clear `_retired` on Serving while `!_limited` (the directory re-opens to seats), or correct the design and
  VAN-HANH to say the switched-back colour must be restarted, and give `gamehost.sh` a way to do that.

---

## LOW

- **L1** `finish_retiring` waits this run's `GAMEHOST_TABLES_LIMIT_SECONDS + 30` (`gamehost.sh:217-218`), not the slot's
  `retire_by`. A resumed run (step 0) with a smaller limit than the run that switched drains the retiring colour INSIDE
  the earlier bound. Rounds are voided early (and refunded). Fix: wait until `retire_by` from `tables-list` + 30 s.
- **L2** ACTIVE still comes from the state file. Suppose a run is killed between `switch_to` and `write_state`
  (`gamehost.sh:329-332`), and the old slot reaches 0 before the rerun (about 2 s with no rounds). The rerun then sees
  nothing retiring and believes the old colour serves. It either exits "unchanged" with both colours running, or step 1
  refuses the new colour's "serving" slot on every deploy. Fix: when `tables=1`, take ACTIVE from the database's serving
  slot.
- **L3** `MarkStoppedAsync` makes no database-side check that this claim has no open table or playing round (its in-memory
  check is `TableHost.cs:421`; `ReleaseAsync` does have such a check). The orderings that remain (seat INSERT under the
  table's FOR SHARE, close and seat-ends handed to the writer before `Forget`) make it very hard to reach. A cheap guard
  would be the same `live = 0 AND open = 0` as `ReleaseSql`, letting in-doubt rounds under closed tables through.

---

## What held

- **Rake collection** (`CardTableStore.Rake.cs`):
  - The amount is what the locks found, never the pre-read.
  - The key is built from the sum of the 16 shards' `entry_seq`. Every entry raises that sum, so a key always names one
    state and is never reused.
  - Two collectors with the same read meet on the key: the first applies, the second gets a replay of it.
  - A retry re-reads, so it moves only what is still pending.
  - `NothingPending` throws inside the transaction, which rolls the key back.
  - Lock order holds: player accounts < shards (7e15) < house_rake (8e15).
  - The reconciliation's taken = pending + collected equation and its kind/reference rules agree with this.
- **Operator void:**
  - Refuses settled rounds, and refuses a playing round at a live-held open table.
  - Moves a round only from 1 or 4, on the round's row.
  - Uses the same key and intent as every other voider, so a second void is a replay.
  - Re-reads the seats inside the transaction and compares them, then refunds each seat's own main account.
  - `voided_by` / `void_note` are written only by the void that applies (CHECK and trigger agree).
  - Reconciliation agrees afterwards: one void, the stack back to the live holds.
- **Two resolvers:**
  - A void's notice is written inside the void's own transaction, so it appears once.
  - A quarantine moves only a playing round, so it happens once.
  - An in-flight settlement and a void are serialised on the seats' account locks and the round row, so exactly one wins.
  - The automatic voids wait `DoubtGrace`.
- **Switch:**
  - One statement, all slot rows locked in slot order, so two switches queue rather than deadlock.
  - A re-run reads `AlreadyServing`.
  - `retire_by` is on the database clock, and the host voids only once `RetireIn <= 0`, so nothing is voided inside the
    bound unless a crash or a drain forces it.
  - A retiring host takes no pool seat after its next beat (≤ 2 s); rounds begun in that window play out.
  - "One table per account" is a database index, so one player cannot hold seats on both slots.
  - Hold, seat and settle each carry the epoch/incarnation fence. A fenced host voids nothing and never reclaims.
  - One slot per colour is enforced by `gamehost.sh`.
- **Retire to stopped:** `MarkStopped` waits for no table and a drained writer. A round left in doubt is left to the
  resolvers, and `Release` keeps the claim while such a round is still playing.
