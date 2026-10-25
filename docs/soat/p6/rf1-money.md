# RF1 - money outcomes and the table's endings

Review of `git diff main...HEAD` in `C:\SourceCode-p6b` (branch `p6/frame-core`, HEAD `0ea2e78`), phase P6.4a.
Read-only: nothing edited, built or run. Every statement is marked READ (I read the lines) or INFERRED (follows from
what I read, not seen running). Paths are relative to `backend/` unless they start with `docs/`.

Short names: `Round.cs` = `src/Platform.GameHost/Tables/TableActor.Round.cs`, `Closing.cs` = `...TableActor.Closing.cs`,
`Actor.cs` = `...TableActor.cs`, `Seats.cs` = `...TableActor.Seats.cs`, `Contract` =
`src/Platform.Infrastructure/Tables/TableStoreContract.cs`, `Fake` = `tests/Platform.GameHost.Tests/Tables/FakeTableStore.cs`,
`Design` = `docs/THIET-KE-P6.md`.

## Verdict

1. Against a store that keeps the frozen contract I could not create, lose or pay a coin twice, deal a card before a
   hold KNOWN applied, void a round whose settlement may be applied, or make a seat read "refunded" for anything but a
   committed void. The core of the money path is sound.
2. One HIGH: the actor's seventh ending, "in doubt", leaves a round `Playing` under a LIVE epoch. No sweep, no reaper
   rule, no operator command and no notice reaches it until the host restarts; its holds stay held and its players are
   shut out of every card table meanwhile.
3. Two MEDIUM (a seat nobody is behind is held and dealt in; the branches that keep "refunded" away from a settled or
   quarantined round are executed by no test) and six LOW. FM-1's resolver and FM-2(b) should be settled before the
   real store meets the actor (P6.L).

## Findings

| id | severity | one line |
|---|---|---|
| FM-1 | HIGH | "In doubt" closes the table and its rows but leaves the round `Playing` under the host's CURRENT epoch: nothing the contract or the design names can end it while the host lives; players' holds frozen, players locked out, absent seats told nothing. |
| FM-2 | MEDIUM | A seat with nobody behind it is held and dealt in: (b) a seat whose watch refused a frame between two hold attempts of ONE deal - deterministic; (a) a seat that left, lost its socket or asked to leave while the hold was in flight - a window as long as the database outage. |
| FM-3 | MEDIUM | No test executes the five branches that choose the words when a void or a quarantine finds the round settled, quarantined, voided or unknown: a mutation that says "refunded" for a SETTLED round survives the whole suite. |
| FM-4 | LOW | A known outcome is separated from the state that records it by a statement that can throw (`sent = false; _metrics.Held(...)` before `_liveRound = roundId`): an applied hold is forgotten and the table goes back to waiting. The `!sent` branch itself is untested. |
| FM-5 | LOW | Seats that were never in the round read the round's words ("your money has been refunded", "the round's held amount will be handled"); and a table that never played a round reads "the result of the last round has been recorded". Both are pinned by tests. |
| FM-6 | LOW | What a seat shows keeps its OLD sequence when a transaction refreshes it, so an older bus message can overwrite a newer number - and the end-of-result eviction ("cannot cover the next round") is decided on that copy. |
| FM-7 | LOW | What an operator sees and four missing guards: a settlement / void `Conflict` drops the ledger transaction id; the quarantine loop logs nothing; `Replayed` on a first attempt is not looked at; a `Seats` refusal that removes no seat spins without a pause; `HoldFor` has no upper bound check. |
| FM-8 | LOW | More money tests that prove less than they say: two assertions that pass through the success path, three guards no test reaches, the retry's doubling, the eviction's boundary. |
| FM-9 | LOW (INFERRED, for P6.2a) | Two assumptions the actor makes that the contract's words do not quite close: a definitive answer after `Unknown` is final for the key; and a replayed hold is recognised BEFORE the hold's own checks. Wrong in the real store, either strands a hold. |

---

## FM-1 (HIGH) - "in doubt" has no resolver while the host lives

**Where.** `Closing.cs:27-74` (the in-doubt branch at 42-46, the rows handed over at 56-72); its callers `Round.cs:213-220`
(hold `Conflict`), `Round.cs:226-239` (hold threw after it was sent), `Round.cs:553-559` (settlement `Conflict`),
`Round.cs:562-567` (settlement threw), `Closing.cs:145-163` (void refused as "no such round", `Conflict`, or threw);
`src/Platform.GameHost/Tables/TableDirectory.cs:180-186` (a table's loop that died).

**The sequence (the settlement; the others end in the same state).**
1. Round R plays at table T: hold `Applied`, `_liveRound = R` (READ `Round.cs:186-189`).
2. The last move ends it; `SettleAsync` sets `_inDoubt = true` and sends (READ `Round.cs:519-520`).
3. The store call throws - anything it did not turn into a value; the contract calls that a bug (READ `Contract:17-22`) -
   or answers `Conflict`.
4. `FaultAsync` -> `CloseAsync(Fault)`: live round and in doubt, so no void (correct by the contract); every seat is sealed
   with `TableWords.RoundUnderReview`, every seat row goes to the registry writer, the table's row is handed over to be
   closed, the directory forgets the actor (READ `Closing.cs:42-46, 56-73`, `TableDirectory.cs:193-218`).
5. If the settlement was not applied, the database now holds: round R `Playing`, of the host's CURRENT epoch; table row
   closed; seat rows ended; each seat's table stack = its hold. (INFERRED from the contract's words for each call.)
6. Who ends R?
   - `SweepEarlierEpochsAsync` sweeps "everything a slot left from epochs BEFORE `epoch`" (READ `Contract:226-239`). Not this epoch.
   - The reaper fences a slot whose heartbeat stopped, and "also cleans rounds `status = 1` ... whose `host_epoch` differs
     from the slot's current epoch" (READ `Design:1592-1601`). Not this one.
   - `tables-void --round`: for a quarantined round, or a round `1` "whose host was replaced / is not alive. A round of a
     live host is refused: use `tables-close`" (READ `Design:1636`).
   - `tables-close --table`: only when "the table is open and its host alive - otherwise use the command below"
     (READ `Design:1635`). The row is closed; and `TableDirectory.RequestClose` finds no actor (READ `TableDirectory.cs:144`).
   - The actor: gone.
   Nobody - until the slot's next start, whose sweep voids R (or finds it settled).
7. Meanwhile each player of R: main balance short by the hold; `standing.TableStack != 0`, so every join is refused with
   `TableWords.StrandedStack` ("contact support") and an Error line says "no round of this host holds it" - untrue, a round
   of this host does (READ `TableRooms.cs:174-178`, `TableLog.cs:41`). A seat of R that had no socket at the close reads
   nothing at all: no leave frame (no binding) and no notice (only a void or a quarantine writes one - READ `Contract:645-677`).
8. Reconciliation complains after 90 minutes (`NoCardRoundOutlivesItsHost`, READ `Design:1658`); the operator then finds
   that both commands refuse and that the only tool left is a restart of the host - which voids every round it is playing.

**Why it is HIGH and not theory.** The design counts SIX endings and gives each a resolver (READ `Design:722-733`);
"in doubt" is a seventh the author chose alone (READ `docs/NHAT-KY.md:95-97`: "van con ngo => cau u"). Its trigger is "the
store threw or answered Conflict": a bug by the contract - which is exactly the class of fault a real store has on its
first weeks. Every exception class P6.2a fails to map to a value becomes this ending, at the rate of the tables that
touch money in that moment (the design's own load figure: 50 settlements a second). (INFERRED.)

**Why the tests do not catch it.** They assert this very state and call it resolved:
`TableActorHoldTests.cs:231-233` - "it stays 'playing' - the slot's sweep voids it, exactly once";
`TableActorSettlementTests.cs:150-168` asserts the words and "no void". The fake implements no `ITableSlots`, no epoch
that lives on and no operator's command (READ `Fake:45`), so "who voids it" is never asked. The same sentence stands in
`TableDirectory.cs:182-183`.

**The red test I would write.** Give the fake the two resolvers as the contract and the design word them: a
`SweepEarlierEpochs(slot, epoch)` that touches only rounds of epochs below `epoch`, and the precondition of `tables-void`
("quarantined, or playing under a host that was replaced"). Run the `Scripted.Throws` settlement case (nothing applied),
then call both with the host's current epoch still held. Assert: the round is no longer `Playing` and every stack is 0.
Red today: `Playing`, stack 300, both refuse. Second assertion, for the absent seat: one notice exists for every seat of
the round. Red today: none.

**Direction (the lead's to choose).** (1) A resolver that needs no restart: the predicate "round `Playing` AND its table's
row closed" is true ONLY for these rounds - an ordinary close voids before it hands the table over (`Closing.cs:49` then
`72`) and a quarantine moves the status - so `tables-void` and the reaper can take it; a late settlement or void still
meets the status compare-and-set. (2) `tables.rounds{in doubt}` must page, as "quarantined" does. (3) The three places
that say "the slot's sweep voids it" should say "at the slot's NEXT START".

---

## FM-2 (MEDIUM) - a seat nobody is behind is held and dealt in

**Where.** `Round.cs:150-158` (who is dealt, re-read at each lap of the deal), `Round.cs:200-206` (the lap after a
refusal), `Round.cs:181` (the hold awaited inside the turn), `Round.cs:301-327` (the deal checks no binding);
`src/Platform.GameHost/Tables/TableAudience.cs:181-201` (a watch that refuses is unbound at once - but the seat's `Ready`
stays until the turn's upkeep, `Actor.cs:337-341`).

The design's rule (READ `Design:1349-1352`): "a seat with nobody behind it is NEVER dealt in" - the lead's ruling, check V33.

**(b) Deterministic, no database fault needed.**
1. Table of four, stake 100: owner A, B and C ready. B can no longer cover 200. C's watch is dead or behind (its socket
   went a moment ago; its `Detached` has not been handled yet).
2. A starts. Lap 1: hold for [A, B, C] -> `Refused(Seats: B CannotCover)`.
3. `StandUpAsync` -> `RemoveSeat(B)` -> `_audience.TellAll(SeatLeft)`; C's watch refuses the frame; `Lose(C)`: C's line is
   null from this statement - by `ISeatWatch.Tell`'s own words C's socket is gone or closing (READ `RoomGateway.cs:72-76`).
4. Lap 2: `dealing = Seated().Where(seat => seat == owner || seat.Ready)` - C is still `Ready` (READ `Round.cs:153`); the
   filter never asks `IsBound`. New id, hold for [A, C] -> `Applied`.
5. C is held and dealt in with no binding; its first frames go nowhere; the machine plays its turns; the settlement
   charges it. The same holds for the OWNER (`seat == owner` is never re-checked for a binding).

**(a) The same end state through the hold's own wait.**
1. A starts; the hold is sent and awaited (READ `Round.cs:181`). The request is fixed.
2. While it is in flight B's socket closes (its `BindingDetached` waits in the internal lane) - or B asks to leave: the
   ask is not taken up for 5 s, `LeaveAsync` answers `RoomLeave.Close`, the gateway closes B's socket (READ
   `TableRooms.cs:93-99`, `RoomGateway.cs:170-174`), and the queued `Leave` is later dropped because the asker gave up
   (READ `Seats.cs:119-122`).
3. The hold is `Applied` - milliseconds later on a good day; after the WHOLE outage when it answered `Unknown` /
   `Unavailable` meanwhile, since the loop has no end (READ `Round.cs:680-702`; the contract's remark blesses that,
   `Contract:591-594`). Up to 95 tables can stand there: the ids the pool held when the database went away (INFERRED
   from `RoundIdPool.cs:19-22`).
4. `BeginRoundAsync` deals to everybody of the request. B - who left before a card existed and was answered by a closed
   socket - is held, plays by machine, and pays. After an outage most seats of such a table are in B's position.

**Why the tests do not catch it.** V33's tests take the socket away BEFORE the owner starts
(`TableActorSeatsTests.cs:21-69`). The one test with a refusing watch refuses in an earlier turn, so upkeep has run
(`TableActorSeatsTests.cs:323-342`). And `TableRoomsTests.cs:269-308` asserts the opposite as intended: the owner's leave
ends with `RoomLeave.Close` and "the round was dealt to the two of them" - with a recording watch nobody closed.

**The red tests.** (b) Three ready seats; `Store.SetMain(1002, 150)`; `third.Watch.Refuses = true`; the owner starts.
Assert the second hold does not name 1003 and `StackOf(1003) == 0`. Red today: 1003 is in it. (a) `Store.Gate` set; the
owner starts; cancel the guest's watch and post `BindingDetached(guest.Binding)`; open the gate. Assert the guest is not
held. Red today.

**Direction.** (b) is one condition: `seat.Ready && IsBound(seat)` (and the owner bound) at each lap. (a) needs a ruling:
say in the design that "behind it" is judged when the hold is SENT, or act after a hold that needed a resend. Note for
that ruling: `Unavailable` alone proves nothing was applied by that call (READ `Contract:88-92`), but the settlement's own
remark tells `Unavailable` for a failed read AFTER its COMMIT (READ `Contract:638-640`) - so "give up after only
Unavailable" is safe for the hold only if P6.2a confirms the hold has no such case.

---

## FM-3 (MEDIUM) - the "never told as a refund" branches are executed by no test

**Where.** `Closing.cs:141-147` (a void refused: round settled / quarantined / no such round) and `Closing.cs:177-187`
(the quarantine finds the round voided / settled).

**What survives.** I searched the test tree: `RoundSettled`, `RoundQuarantined` and `NoSuchRound` occur in the fake
only (READ; `grep` over `tests/Platform.GameHost.Tests/Tables`). No test makes the actor's own void meet a round somebody
else settled or quarantined, and no test makes the quarantine answer anything but `Quarantined`. So each of these
mutations leaves 142 tests green (INFERRED from reading every caller, not run):
- `Closing.cs:142` -> `return (refunded, "settled")` - a SETTLED round told as refunded, the one sentence the contract
  forbids by name (READ `Contract:573-574`: "Never told as a refund");
- `Closing.cs:144` -> `refunded` for a quarantined round (its holds are still held);
- `Closing.cs:180` <-> `182` swapped;
- `Closing.cs:145-147` -> any words.

The author's mutation table has "close: an invalid void is not quarantined" and "close: a round in doubt is voided",
none for these (READ `git show d121100`).

**The red tests.** (1) In mid-round, settle the round behind the actor (`Store.SettleAsync` with a balanced request), post
`Stop`: the leave words hold no "hoan" and equal `Upgraded`. (2) Quarantine it behind the actor, post `Stop`: words =
`RoundUnderReview`, one void call, no second quarantine. (3) Void it behind the actor, script the actor's void
`Invalid`, post `Stop`: the quarantine answers `Voided` and the words are the refund's. (4) As (3) with the round
settled behind the actor: no "hoan".

---

## FM-4 (LOW) - a statement that can throw stands between a known outcome and the state that records it

**Where.** `Round.cs:180-189` and `Round.cs:226-233`; the same shape at `Round.cs:519-527`.

**The sequence.** The hold answers `Applied`. `sent = false` (182). `_metrics.Held(...)` (183) throws - a histogram calls
its listeners in line, and a listener's exception comes out of `Record` (INFERRED from .NET's meters; the in-process
reader of `Design:1665` is such a listener). `_liveRound` is not set yet (187). The catch sees `!sent`: `_stage = Waiting;
throw` (231-232); the owner reads "busy"; the table waits as if nothing happened. In the database: round `Playing`,
every seat held. The next start meets `StrandedStack` for every seat (each is stood up with "contact support") or
`Invalid` "a second live round" - and the round is FM-1's. One fault in a meter's callback would do this to every table
that deals.

In `SettleAsync` the same order (`_inDoubt = false` at 521, the meter at 522, `_liveRound = null` at 527) sends a void
for an `Applied` or a `Conflict` outcome; there the store's status compare-and-set refuses it (`RoundSettled`) and the
words stay right - but the contract's "never void on it" (READ `Contract:94-99`) is not kept by the actor itself.

**Why the tests do not catch it.** No test throws between the hold's answer and `BeginRoundAsync`: `ToyFaults` has no
fault for `HoldFor`, `ParametersOf` or a meter (READ `ToyGames.cs:25-58`). Deleting `sent = false`, or the whole
`if (!sent)` block, changes no test (INFERRED: every exception a test raises in `DealAsync` is raised with `sent` true,
or inside `BeginRoundAsync`, which catches its own).

**The red test.** A game whose `ParametersOf` throws: the owner reads "busy", the table waits, no hold was sent (pins the
`!sent` branch). A meter listener that throws on `tables.hold.duration`: assert the round is not left `Playing` behind a
waiting table.

**Direction.** Record the outcome first (`_liveRound`, in doubt or not), meter after; clear `sent` only once the outcome
has become state.

---

## FM-5 (LOW) - words read by seats the words are not about

**Where.** `Closing.cs:55-65` (ONE sentence for every seat of the table), `Closing.cs:201-207`, `TableWords.cs:41, 47, 50`.

**Sequences.**
1. A round of [A, B] is voided while C only watches. C reads `RoundVoidedByFault` - "your money has been refunded in
   full". Nothing of C's was held. With a round in doubt or quarantined, C reads "the round's held amount will be handled
   after the check". The slot's sweep would tell the same C "table closed" (READ `Contract:196-200`: `RoundVoided` for the
   round's seats, `TableClosed` "for every other seat"). Pinned as intended by `TableActorClosingTests.cs:82, 144`.
2. A table that never played a round closes on a fault (the hold answered `Invalid`; a seat of memory without its row;
   the host's clock broke while it waited): every seat reads `ClosedByFault` - "the result of the round just played has
   been recorded". Pinned by `TableActorHoldTests.cs:127-128`, which asserts those words AND `Assert.Empty(Store.Rounds)`.

Neither says the opposite of what happened to a player's money; both say something that did not happen.

**The red test.** In `Two_at_a_retiring_hosts_limit...`: the viewer's words hold no "hoan". In
`A_seat_of_memory_without_its_row...`: the words do not speak of a result.

---

## FM-6 (LOW) - what a seat shows can go back to an older number, and one decision is taken on it

**Where.** `Round.cs:588` and `Round.cs:664-673` (`seat.Shown with { Gold = ... }` keeps the old `GoldSeq`),
`Seats.cs:168-174` (`IsNewerThan`), `Round.cs:620-623` (the eviction).

**The sequence.** A sits (sequence 10). The hold commits (ledger sequence 11); `Refresh` shows main - hold, still stamped
10. The round is an instant win: the settlement commits at once (sequence 12) and `ShowResult` shows `BalanceAfter`,
still stamped 10. The bus brings the HOLD's news (11, main - hold): newer than 10, so it replaces the settlement's
number. If the settlement's news is late or lost ("lost, it is lost" - READ `TableMessages.cs:93`), the result phase
ends with `Shown.Gold` = main - hold: A is stood up with `CannotCoverNextRound` though it covers, and until then every
snapshot shows it short by hold + net.

No coin moves on it: the hold decides money, under its lock, and I found no other decision on `Shown`. But the comment
"the balance a seat of the round is judged on is the one its settlement wrote" (`Round.cs:614-615`) is true only while
no bus message arrives in the result phase.

**Why the tests do not catch it.** `What_a_seat_shows_follows_the_news...` (`TableActorSeatsTests.cs:345-357`) orders two
bus messages against each other, never a bus message against a number a transaction gave.

**The red test.** Settle a round; post `BalanceSeen` with the hold's balance and a sequence one above the sit-time one;
end the result phase: the seat stays, and a rejoin shows `BalanceAfter`.

---

## FM-7 (LOW) - what an operator sees, and four guards that are not there

1. **A settlement's or a void's `Conflict` loses its transaction id.** The contract: "an operator looks at ledger
   transaction `AppliedTransactionId`" (READ `Contract:94-99`). The hold logs it (`Round.cs:216`); the settlement and the
   void log only "the round's key is applied by another intent" (READ `Round.cs:557`, `Closing.cs:152`).
2. **The quarantine's loop is silent.** `Closing.cs:170-195` repeats on `Unavailable` with a counter and no line;
   `UntilKnownAsync` at least warns at attempts 1, 2, 4, 8... (READ `Round.cs:694-697`). A table that stands there for an
   hour wrote nothing.
3. **`Replayed` is never read** (READ: no use under `src/Platform.GameHost/Tables`). `Applied(Replayed: true)` on the
   FIRST send of a fresh id can only mean the id was used before - the old system's trap the design names (READ
   `Design:967-968`). With an unchanged table (same seats, logins, parameters - Tien Len's `{"opening":false}`) the intent
   is the same, so the store answers a replay and a round is dealt with nothing held. It needs a repeated id (a sequence
   set back by a restore while a host keeps its block). A guard costs one line.
4. **A `Seats` refusal that removes no seat spins.** `Round.cs:200-206`: `continue` with no pause. If the refusal names
   no seat (the contract says "at least one"), every lap burns a round id at the database's speed, with the table in
   `Dealing`. "No seat left the deal" should be a fault of the table.
5. **`HoldFor`'s upper bound** ("at most 2^53 - 1", READ `TableGame.cs:33-37`) is not checked beside the lower one
   (`Round.cs:169-172`).
6. The line of `MoneyFault` ends "Nothing is compensated; the table closes" (READ `TableLog.cs:23`) also for an invalid
   settlement, which is then voided.
7. `RoundIdPool.RunAsync` ends on any exception but a cancellation (READ `RoundIdPool.cs:73-101`): until P6.6 supervises
   it, a pool that died is a host on which every start reads "busy", with no line saying why.

---

## FM-8 (LOW) - more money tests that prove less than they say

| Test, line | What it says | The mutation that survives |
|---|---|---|
| `TableActorHoldTests.cs:46-48` | "refreshed from what the refusal's lock read (the error path too)" | Delete `Refresh(refusal.Funds)`: the SECOND hold succeeded and refreshed the same seats (49,000 - 100 + the hold shown = 49,000). The author found this door and added `:70-73`, but the comment and the assertion stayed. |
| `TableActorLifeCycleTests.cs:237-257` | "...judged on what the settlement wrote" | The guest has 300, is held 300, loses 100: 200 after the settlement, 0 after the hold - evicted on either. A seat that WINS back above the minimum, and must stay, would tell the two apart. |
| `Round.cs:620` | - | `<` -> `<=`: no seat ends a round at exactly the minimum. |
| `Round.cs:578-581`, `586` | the result is built "from the rows the settlement wrote" | Delete the check that the rows are the deal's seats, or the player check: the fake always answers the right rows. |
| `Round.cs:169-172` | - | Delete the guard on the hold: no test game answers a hold below the stake. |
| `Round.cs:404`, `413` | "a round's end is checked" (`TableActorTotalityTests.cs:72-92`) | `seat.RakePaid < 0` and `end.Rake != rake` deleted: the three wrong ends tried have no rake at all. (The store's brake would still refuse.) |
| `Round.cs:700` | "sent again... after a pause that grows" | Delete the doubling: `ThroughPausesAsync` moves the clock by the longest pause each time (`TableWorld.cs:331`). The cap IS pinned (five pauses in the settlement test); the growth and the spread are not. |

---

## FM-9 (LOW; INFERRED; a requirement on P6.2a rather than a fault of this diff)

Two things the actor takes from the contract that its words do not quite close. Both end in a hold nobody releases, so
they belong in the real store's tests.

1. **A definitive answer after `Unknown` is taken as final for the key.** `Unknown` says "this call gave up... while an
   attempt with the key could still commit" (READ `Contract:75-80`). The actor resends; the next answer is, say,
   `Refused(GameClosed)` or a `Seats` refusal that leaves fewer than two seats, and the table goes back to waiting
   (`Round.cs:192-199`, `154-158`). If the FIRST attempt is still on its way (a batch late on the wire) and commits after
   that - its checks pass because the switch was opened again, or the seat was paid meanwhile - the hold is applied under
   an id the actor believes refused. When a new hold follows at once, "every stack is 0" and "one live round a table"
   stop the late one; when the table went back to waiting, nothing does. The settlement and the void are safe by the
   status compare-and-set; the hold has no row to compare (the design says so itself, `Design:1565-1569`).
   Test for P6.2a: an abandoned attempt of a hold never commits after a later attempt of its key was answered.
2. **A replay must be recognised before the hold's own checks.** The contract orders the checks ("refuses unless...
   every table stack is 0", READ `Contract:611-617`) and says "idempotent by the key". A store that runs the checks
   first answers the resend of an APPLIED hold with `Refused(Seats: StrandedStack)` - its own effect. The actor then
   stands every seat up with "contact support" and forgets the round. The fake looks the key up first (`Fake:428-435`),
   so the actor's tests cannot see it. Test for P6.2a: hold, lose the answer, resend -> `Applied(Replayed)`.

---

## What I tried and could not break

- **A card before a hold known applied.** `Deal` is reached from one place, `Applied` (READ `Round.cs:186-191`). `Unknown` /
  `Unavailable` never leave `UntilKnownAsync`; `Invalid`, `Conflict` and every refusal return before it.
- **A resend that differs from the first send.** One immutable `HoldRequest` / `SettleRequest` and one closure (READ
  `Round.cs:175-181, 510-520`; `Closing.cs:135`); no other message is handled during the wait, so no seat, login or
  amount can change under it. The tests assert reference equality of every attempt.
- **A seat charged under two ids.** `Refused` is all-or-nothing by the contract's words ("the key is NOT applied and
  nothing was written", "nobody was debited: it is ONE transaction" - READ `Contract:59-63, 495-496`); the next lap takes
  a new id (`Round.cs:160`); and "every table stack is 0" stops a second hold on a seat still held.
- **A round id used twice.** `RoundIdPool.TryTake` gives `_next++` under its lock from blocks of the database's sequence
  (READ `RoundIdPool.cs:40-70`); a refused id is never put back; a dry pool tells the owner "busy" and sends nothing.
- **A void after a settlement that may be applied.** `_inDoubt` is set BEFORE the first send (`Round.cs:519`). Every exit
  I walked: `Retire`, `RetireLimit`, `Stop`, `CloseRequested`, a clock - all wait in the lane behind the turn and find the
  round settled; an exception -> in doubt, no void; `Conflict` -> in doubt; the host's token -> the loop ends where it is
  and sends nothing more (`Round.cs:692, 699`; `Actor.cs:203-206`). The one void that can follow an applied settlement is
  FM-4's, and the store refuses it.
- **A second settlement with other numbers, or a new deal on a live hold.** `SettleAsync` runs once a round; each of its
  branches ends in `ShowResult`, `CloseAsync` or `Abandon`. The table is in `Waiting` only with `_liveRound` null (but FM-4).
- **"Refunded" for a settled round, "settled" for a voided one.** The three sentences with "hoan" are reached only from
  an `Applied` void, a settlement refused as `RoundVoided`, and a quarantine that found `Voided`. A fault after the
  settlement's COMMIT closes with `ClosedByFault`. (FM-3: right today, pinned by nobody.)
- **Fenced.** Only the settlement can answer it; `Abandon` writes nothing - no void, no registry write, no word (READ
  `Closing.cs:80-98`). A fenced host's hold meets `TableNotOpen` and nobody is debited. Note for P6.6: a fenced heartbeat
  must end the tables with `TableDirectory.Dispose()`; `StopAsync()` voids, which `SlotBeat.Fenced` says it must not.
- **A result told from the game's numbers.** The payouts are built from the rows of `Applied.Value`, replayed or not
  (READ `Round.cs:583`); `BalanceAfter` exists nowhere else. Whether a game USES them is the game's.
- **Arithmetic.** Hold above 0 and at least the stake; every net at least -hold; sums `checked`; the rake equals the
  seats' rakes; nets + rake = 0 (READ `Round.cs:169-172, 392-417`); a deal has two seats or more (`Actor.cs:100`,
  `Round.cs:154`).
- **A shown balance deciding money.** Neither the start nor the deal reads `Shown`. Only FM-6's eviction does.
- **The retry's rate.** 200 ms doubling to 3 s, each spread over 0.5-1.5 of itself (READ `Round.cs:683-700`,
  `Realtime/RetryJitter.cs`); without an end by design; a warning at attempts 1, 2, 4, 8...; the token read every lap.
- **A write after the slot was given up.** After the token no lap sends again. A call already in the store can still
  commit - the status compare-and-set and `ReleaseAsync`'s own condition cover that, not the actor. Note for P6.6:
  `Dispose()` does not wait for the loops, so the host cannot know when the last call in flight has returned.
- **The quarantine.** Reached only after a void `Invalid` of a round whose hold was `Applied`; it reads back the status
  and takes "voided" / "settled" for what they are; every seat with a socket reads "under review".
- **A player's input ending a round through the money path.** A last move followed by an `Invalid` settlement is
  voided - but the brake fails only on a stack below its hold or an end that does not balance, and `CheckEnd` stops the
  second as that command's failure. I found no way for a player to lower its own stack.

## Where the fake store is more forgiving than the contract

1. **The key is looked up before anything else in a hold** (`Fake:428-435`). A real store that runs its checks first
   answers a replayed hold as stranded (FM-9.2). The fake cannot show it.
2. **A replayed hold is `Applied` whatever became of the round since** - voided by a sweep, quarantined, its table
   closed, its host fenced (`Fake:429-434`). The actor is never shown "applied, and no longer playing" at the deal; it
   would deal cards and learn at the settlement.
3. **A settlement's intent leaves out `Host` and `RecordFormat`** (`Fake:496-501`); the contract says "all of it is its
   intent" (`Contract:527`). A resend that changed either is `Applied`, not `Conflict`.
4. **`Unavailable` never follows a COMMIT.** `Scripted.Unavailable` applies nothing; the contract lets a settlement
   answer `Unavailable` when its read-back fails AFTER the COMMIT (`Contract:638-640`). Harmless today (the actor resends
   on both) - and a trap for anybody who lets a table give up on `Unavailable`.
5. **No definitive answer of another kind after `Unknown`.** No test scripts `Unknown` then `Refused`, `Invalid` or
   `Conflict` (the scripts could). FM-9.1 lives there.
6. **The token is ignored by every call** (`Fake:193-248`), and a call at the gate never returns for it (`Fake:388-395`).
   "The caller's token was cancelled => a VALUE" (`Contract:17-19`) is never produced; a real call without a budget would
   hold the loop past the host's stop.
7. **Arguments the contract says throw are accepted**: a hold of 0, a seat twice, one seat (`Fake:426-491`).
8. **`LoginNotLive` is only "this login ended"** (`Fake:455-458`): not "another player's login", not "account not active".
9. **Refusals are always well formed**: at least one seat, every seat of the request in `Funds`, every refused seat in
   memory. FM-7.4's spin cannot happen.
10. **The quarantine** is only ever scripted `Unavailable`, and never finds another status unless a test made one
    (none does - FM-3). `SettleRefusal.NoSuchRound` and `VoidRefusal.NoSuchRound` are answered in no test.
11. **The rows of a settlement are always the deal's seats and players** (`Fake:528-541`): `ShowResult`'s checks are
    not exercised (FM-8).
12. **One caller, no transaction**: no lock, no two tables on one player's stack, no table against another game on one
    main balance, no round ids that overlap. (The author says so: `Fake:41-44`, `docs/NHAT-KY.md:99-104`.)
13. **The registry writer is never behind in the money tests** (`TableWorld.cs:140-196`): a seat's row is ended in the
    same statement that hands it over. Note for P6.4b, outside this diff and INFERRED: `EndSeatAsync` is keyed by
    (table, place, player) and sent "at least once"; a resend after the same player took the same place again ends the
    NEW row - the next hold answers `NoOpenSeat` and the whole table closes on a "fault". No coin moves.
14. **Notices are written and never read back** (`ReadStandingAsync` answers none, `Fake:351`): that a player is told is
    asserted on the socket's side only.
15. **No `ITableSlots`**: no epoch that lives on, no sweep, no reaper - which is why FM-1 looks resolved.
