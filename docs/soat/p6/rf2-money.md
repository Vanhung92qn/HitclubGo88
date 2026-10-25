# RF2 - money: only the patches that answered round 1

Review of `git diff d222d8f f89c549` in `C:\SourceCode-p6b` (branch `p6/frame-core-r1`, HEAD `f89c549`), my part: the
contract's revision, the resolver of rounds in doubt, the void before any card, the rake's base, the words seats read.
Read-only: nothing edited, built, committed or run. Every statement is marked READ (I read the lines) or INFERRED
(follows from what I read; not seen running). Paths are relative to `backend/` unless they start with `docs/`.

Short names: `Round.cs` = `src/Platform.GameHost/Tables/TableActor.Round.cs`, `Closing.cs` = `...TableActor.Closing.cs`,
`Actor.cs` = `...TableActor.cs`, `Contract` = `src/Platform.Infrastructure/Tables/TableStoreContract.cs`,
`Fake` = `tests/Platform.GameHost.Tests/Tables/FakeTableStore.cs`, `Design` = `docs/THIET-KE-P6.md`, `T/` =
`tests/Platform.GameHost.Tests/Tables/`.

## Verdict

1. The money of the patches holds: I could not make the resolver's predicate name a round its table is still playing,
   make the table void (or quarantine) a round in doubt, deal a card after the liveness check failed, return a table to
   waiting with a hold still held, have the brake refuse a legal Tien Len end or accept a rake above its rate, or have
   anybody read "refunded" without a committed void. No CRITICAL, no HIGH.
2. One MEDIUM, in a new sentence: the notice of a void before any card (sentence z) says "the round just now ... your
   money has been refunded" and is delivered at the player's next LOBBY login - for every seat that stays at the table
   (the owner always) that is after later rounds, when "the round just now" is one the player really played and may
   have lost.
3. Seven LOW: FM-4's rule ("the outcome is state before anything that can throw") is kept at the three places round 1
   named and not at the void, the closing and `FaultAsync` - there a second fault leaves the table half closed with its
   row OPEN, which is the one state the resolver cannot see; two contract sentences the store's author cannot keep as
   worded; four mutations that survive; two words left hanging; one false comment in the FM-6 patch; and my suspects
   for the unnamed red run.

## Findings

| id | severity | one line |
|---|---|---|
| FM2-1 | MEDIUM | The NotDealt notice (z: "Ván vừa rồi chưa kịp chia ... Tiền của bạn đã được hoàn lại đầy đủ") is written for EVERY seat of the hold and read at the next lobby login; a seat that stays and plays on reads it after later rounds - about a round that was dealt, and maybe lost. Pinned by a test that plays the next round and never asks what is read. |
| FM2-2 | LOW (FM-4's class, the lead's own ruling) | Outcome-before-throw holds at the hold and the settlement, not at the void (`Closing.cs:174`), the closing (`Closing.cs:76-77`, between `_closing = true` and the hand-over) or `FaultAsync` (`Closing.cs:37-38`). A listener of `tables.rounds` that throws turns an APPLIED void into "in doubt", then stops the close half-way: `_closing` stays true, no seat is told, no row is handed over. For a round truly in doubt that is FM-1 again (row open, resolver blind) - and the loop does not die: no `LoopDied` line, no "IN DOUBT" line. |
| FM2-3 | LOW (contract; INFERRED) | `HoldAsync`: "a definitive answer is final for the key" cannot be kept by claiming the key in the transaction alone (a refusal rolls the claim back; an attempt not yet at the database holds nothing), and `Refused` says "nothing was written". The fake does not keep it either: a refused key is APPLIED when sent again. No test sends Unknown and then a refusal. |
| FM2-4 | LOW (contract / design) | A void whose KEY conflicts has no resolver at all: the reaper's pass and `tables-void --round` both send the same key. The design's origin x truth table has no row for it, the contract does not say what a pass does with an answer other than applied / invalid / settled, and the fake's one-shot scripted `Conflict` makes the case look resolvable. |
| FM2-5 | LOW (tests) | Surviving mutations: the rate "of the hold" (`_rate` -> the game's rules now, `Round.cs:539`); the bound "of the DEAL" (`_deal.Length` -> `_seats.Length`, same line; and the fake's own); "the result stands" for a fault in the result phase (`or Stage.Showing`, `Closing.cs:82`); the FM-9 test names "definitively" and tries no refusal; `[Unavailable, Applied(Replayed)]` passes the "replayed on its first attempt" guard. |
| FM2-6 | LOW (words) | A round in doubt that turns out SETTLED (or never held) leaves its seats with "under review - the held amount will be handled after the check" as their last word for ever; and during the grace every tile tap answers "contact support" with an Error line, for a state that ends by itself. |
| FM2-7 | LOW (INFERRED) | `Posted()` (`Round.cs:835-841`) says its sequence "can only be too low, never too high". False for a seat that lost exactly its hold: the settlement posts nothing on its main account, the table adds one all the same, and the next true news of that balance is dropped as "not newer". The fake hides it (it bumps every seat's sequence). Show only. |
| FM2-8 | LOW (tests on real time) | Suspects for the red run nobody named: `TableRoomsTests.While_a_table_waits_for_its_hold_...` (an exact count of sleepers against a baseline, `:285-289`); the three `TableDirectoryRaceTests`; and every wait that spins on `Task.Yield` for 15 s. |

---

## FM2-1 (MEDIUM) - the notice of a void before any card is read when it no longer names "the round just now"

**Where.** `src/Platform.GameHost/Tables/TableWords.cs:60-64` (z), `Closing.cs:250-256` (`NoticeOf(NotDealt)`),
`Round.cs:329-341` (`VoidUndealtAsync`: applied => the table waits), `Contract:752` ("The words every seat of the round
reads at its next lobby login"), `Design:1286-1289` (a notice is delivered only on the LOBBY path, at a LogIn, or as the
answer of the next tile - `Design:1257`), `Design:1525`, `Design:2305` (L22).

**The sequence.**
1. Table of four, stake 1,000. The owner starts; the hold for A (owner), B, C is in flight; C's socket closes.
2. The hold is applied; C is not alive; `VoidAsync(round, NotDealt, z)` commits (READ `Round.cs:225-229, 332-338`).
   The store leaves z for EVERY seat of the round - A, B and C (READ `Contract:748-749`; `Fake:774-780`; pinned:
   `T/TableActorAliveTests.cs:144` asserts the notice of player 1001, the owner).
3. The table waits; A reads "busy" and its start button again; A starts; A and B are dealt and play - one round or
   twenty. Nothing delivers a notice at a table: "Trên đường của slot không bao giờ giao thông báo" (READ `Design:1287-1288`).
4. A loses the last round, leaves, and its page opens the lobby socket (READ `Design:1304`). The LogIn carries the
   pending notice as a toast: "Ván vừa rồi chưa kịp chia thì đã được huỷ vì có người chơi mất kết nối. Tiền của bạn đã
   được hoàn lại đầy đủ." (INFERRED: the lobby is P6.3a; this is the delivery the design words.)
5. "Ván vừa rồi" - the round just now - is, for A, the round it has just lost. Nothing of that round was refunded.
   The same for C if it came back through `lr` (the slot's path) and played on. Several such voids stack several toasts.

Every other "refunded" sentence is written by a void with which the table CLOSES (p, q, x) or after it closed (the
resolver's), so the player is at the table list when it reads it and "the round just now" is that round. z is the only
one written under a table that lives on. L22 expected "the seat that just lost its connection reads z at its next lobby
entry"; the store writes it for every seat, and the next lobby entry is not next.

**Why MEDIUM.** No coin is wrong. A sentence about money says, at the moment it is read, something false about the
round it seems to name - and it is the normal case for the owner, not an edge.

**Why the tests miss it.** `A_seat_that_lost_its_socket_while_the_hold_was_in_flight_...`
(`T/TableActorAliveTests.cs:117-160`) asserts both notices and then deals the NEXT round at `:154-159` - the sequence
above - without asking what a seat would read after it. `FakeTableStore.ReadStandingAsync` answers no notices
(`Fake:505`; the design's own P6.L item 6).

**The red test (words).** After a NotDealt void the table plays a whole round in which 1001 loses; then read 1001's
pending notices as the lobby will: none may say that "the round just now" was voided or refunded.

**Directions (the lead's, and the owner's words).** (a) A NotDealt void leaves no notice (the seam's `notice` becomes
optional for this reason: a seam change) - nobody saw a card and no balance moved that a page showed; (b) words that
cannot be taken for the last round ("Một ván trước đó chưa kịp chia đã được huỷ; khoản tiền giữ cho ván ấy đã được trả
lại"); (c) the notice only for the seat that was not alive. z is still waiting for the owner's reading: this is the
moment.

---

## FM2-2 (LOW) - a second fault inside the closing leaves the table half closed, its row open: the resolver is blind

**Where.** `Closing.cs:35-40` (`FaultAsync`: `_metrics.ActorFault()` and a log line BEFORE `CloseAsync`), `Closing.cs:65-80`
(`_closing = true` at 65; `_metrics.Round("in doubt")` and `TableLog.RoundInDoubt` at 76-77; `_liveRound = null` at 80;
seats sealed and rows handed over at 96-113), `Closing.cs:173-175` and `195-200` (the void: meter after `Applied`,
inside a catch-all that answers `InDoubt`), `Closing.cs:60-63` (a second close is nothing), `Actor.cs:243-250, 396-414`
(a player's turn that throws is "that message failed; the table goes on"), `Round.cs:700, 706`,
`src/Platform.GameHost/Tables/TableDirectory.cs:235-243`.

The fault is round 1's own: a meter's listener throws inside the statement that measures (the design now promises it
is survived everywhere: READ `Design` §5.6, "kể cả một bộ đo"). Take a listener that throws for `tables.rounds`.

**Sequence A - an applied void told as "in doubt" (one fault).** A stop (or an operator's close, a retire limit, any
table fault) under a running round: the void is `Applied`; `_metrics.Round("voided: Stop")` throws (`:174`); the
catch-all logs "the void" and returns `InDoubt` (`:195-199`). Back in `CloseAsync`: `_metrics.Round("in doubt")` (`:76`) -
the same instrument - throws again. `_closing` is true; lines 80-114 never run: no seat reads a word, no row goes to
the registry writer, the stage is still Playing with no clock (`:66`). The exception leaves through the own-turn catch,
`FaultAsync` -> `CloseAsync` returns at once (`:60`). The round IS voided (money right, notices written). The table is
not closed and never will be: its dealt seats cannot leave ("Bạn không thể rời phòng khi đang chơi"), their rows stay
open ("Bạn đang ngồi ở một bàn khác" at every tile), `StopAsync` waits for a loop that cannot end. Until the host is
killed and restarts.

**Sequence B - a round truly in doubt under an OPEN row (two faults).** The last move's settlement throws (or answers
`Conflict`): in doubt, correctly. `CloseAsync`: `_metrics.Round("in doubt")` throws at `:76` - before the "IS IN DOUBT"
line (`:77`), before `_liveRound = null`, before any row is given up. Whatever catches it finds a table that is
"closing" and does nothing more: for `Conflict`, the settlement's own catch (`Round.cs:714-720`) -> `FaultAsync` ->
`CloseAsync` returns at once; for a settlement that threw, the exception leaves that catch block and - the turn is a
PLAYER's (`Round.cs:80-83`) - ends in `CommandFailed` (`Actor.cs:247-250`): "The message failed; the table goes on", the
mover reads "busy". Either way the loop LIVES, as it does in sequence A: `TableDirectory.RunAsync`'s catch never runs,
so the one line that tells an operator to restart the host (`LoopDied`) is never written - and neither is the line
that names the round in doubt. The round is `Playing`, its table's row OPEN: the predicate never names it. FM-1, until
the next start. (A listener of `tables.actor.faults` stops one step earlier - `Round.cs:706`, then `Closing.cs:37`:
`FaultAsync` never reaches `CloseAsync`; the table stands in `Settling`, in doubt, until the host stops or retires it,
and only then closes as it should.)

**How reachable.** Only through a throw from a meter's listener or a logger inside these lines; the watch and the
registry's hand-over are forbidden to throw by their seams' words. The author's comment at `TableDirectory.cs:237-240`
("nothing a table calls is allowed to cause") leaves meters and loggers out - the very class FM-4 was. And the loop
itself dies only when `FaultAsync`'s own first lines throw on the table's own turn: the "loop died" path the author
describes is the rarer shape of this fault; the common one is a table that lives and cannot close, with no line that
says so.

**Why the tests miss it.** `FailingMeter` is used for `tables.hold.duration` and `tables.settle.duration` only
(`T/TableActorHoldTests.cs:323`, `T/TableActorSettlementTests.cs:310`).

**The red tests.** (1) `FailingMeter("tables.rounds")`, a round in progress, post `Stop`: the table is closed, its
seats read the refund, their rows and the table's are handed over. (2) the same meter, `Script("settle",
Scripted.Throws)`, the last move: the table is closed and `TablesClosed` holds it (so that the resolver finds the round).

**Direction.** The same as FM-4: in `VoidAsync` return the fate first and count after; in `CloseAsync` give the rows up
before anything is counted or logged (or let no meter / log line escape the closing); in `FaultAsync` close first.

---

## FM2-3 (LOW; contract; INFERRED) - "a definitive answer is final for the key" is a promise the words do not let the store keep

**Where.** `Contract:703-711` (the new remark, point 2), `Contract:65-69` (`Refused`: "The key is NOT applied and nothing
was written"), `Fake:624-671` (a refusal records nothing under the key), `T/TableActorDoubtTests.cs:298-319`.

**The gap.** Point (2) holds against an earlier attempt the database can SEE: it holds the key's row, the later attempt
waits on it and answers `Unknown`. It does not hold against an attempt that has not arrived: the host gave up on a
connection (attempt 1, `Unknown`), attempt 2 on another connection is examined and refused - its transaction rolls
back, the key is free - and attempt 1's bytes are then delivered and executed (a server runs a query it has fully
received whether or not its client is still there). If the refusal's reason has gone meanwhile (the switch reopened, a
seat was paid), attempt 1 commits: a hold under an id the table took as "holds nothing, and never will". Keeping (2)
needs something written for the key at the refusal (a tombstone) or a fence the hold carries (an attempt number) - and
`Refused` says nothing is written.

**What happens today if it is broken (READ the actor, INFERRED the store).** The table waits; the stray round is
`Playing` under an OPEN row: the resolver does not see it. Its seats are refused at the next start with
`StrandedStack` ("contact support") and stood up, and cannot sit anywhere. It ends when the table's row closes: the
next start that reaches the round's INSERT answers `Invalid` ("a second live round") and the table closes on a fault, or
the table empties - then the resolver voids it after the grace. So no hold stays for ever; some players are shut out
until then.

**The fake.** `Hold()` looks the key up first (point 1: kept) and writes nothing on a refusal: the same request sent
again after `SetSwitch(open)` is `Applied`. The contract says the opposite ("never will").

**The tests.** `A_hold_answered_unknown_and_then_definitively_is_taken_at_that_word` tries `Invalid` and `Conflict`
after `Unknown`; no test in the suite sends `Unknown` and then a REFUSAL - the one answer after which the table goes
back to waiting (READ: `grep UnknownNotApplied` over `T/`).

**The red test (for P6.2a, on PostgreSQL).** Attempt 1 of a hold is held back before it reaches the database; attempt
2 is refused (game closed); the switch opens; attempt 1 is let through: it must not commit.

---

## FM2-4 (LOW; contract and design) - a void whose key conflicts is nobody's to end

**Where.** `Closing.cs:187-189` (the table's void answers `Conflict`: in doubt), `Contract:263-297` (the pass: "voids
each round ... under the void's own key"; what it does on another answer is not said), `Design:1857` (`tables-void
--round` "runs the void transaction, the same key"), `Design` §5.2 (the origin x truth table: eight rows, none for a
void `Conflict`), `Fake:340-358` (`default: break`), `Fake:610-611` (a scripted `Conflict` is one answer, then gone).

**The sequence.** The table closes under a round; its void answers `Conflict` (the key `tx:card-void:{id}` is applied
by another intent - a bug by the contract). In doubt; the table closes, the row is closed. The resolver's pass sends
the SAME key: `Conflict` again, at every pass, for ever (`RoundsLeft` stays above 0). The operator's `tables-void`
sends the same key too. The round stays `Playing`, the holds held; only `NoRoundLeftInDoubt` says so.

**Why the tests do not show it.** `A_void_that_conflicts_or_throws_...` (`T/TableActorClosingTests.cs:431-450`) and the
`Conflict` row of `T/TableActorAliveTests.cs:210-235` stop at the table. In the fake the conflict is not a state of the
key, so a pass after them would void the round "successfully" - the only origin the fake resolves and a real store
cannot.

**What to decide.** Say in the contract what a pass does when its void answers `Conflict` (left, counted in
`RoundsLeft`, an Error with the transaction id - and that this round is the one case that needs a hand in the ledger),
and add the row to the design's table. A fake whose conflict belongs to the KEY would keep the next author honest.

---

## FM2-5 (LOW; tests) - what survives

| Line | The mutation | Why it survives | The test that kills it |
|---|---|---|---|
| `Round.cs:539` | `_rate` -> `_game.Rules.RakeBasisPoints` | no game changes its rules between a hold and an end; the hold's rate and the game's are one number in every test (the journal lists "the rate is not the hold's" as RED - whatever mutation that was, this one is not it) | a toy game whose `Rules` say 300 basis points after the deal: a rake of 2.5 % must stop at the table (and the fake's brake, which reads the round's row, must refuse it) |
| `Round.cs:539` | `(_deal.Length - 1)` -> `(_seats.Length - 1)` | every rake-base test deals four seats at a table of four (`T/TableActorRakeBaseTests.cs:26-48`) | two seats dealt at a table of four, `Collected` = hold + 1: refused |
| `Fake:727` | `round.Seats.Length` -> the table's size | the same (`T/TableActorRakeBaseTests.cs:145-177`) - and the fake is the specification P6.2a is written against | the same request at the store |
| `Closing.cs:82` | drop `or Stage.Showing` | the only closes tried in a result phase are a stop, an operator's, a retire: their two sentences are the same string either way (`T/TableActorClosingTests.cs:454-478`); every "result stands" test faults in `Settling` | the host's clock breaks in the result phase: the seats of the round read t, the viewer y |
| `Round.cs:209` | (not a mutation) `when attempts == 1` | `[Unavailable, Applied(Replayed: true)]` is the same used-before id - "this call applied NOTHING" (`Contract:95-99`) - and is dealt | script it; the round is in doubt and no card is dealt |

And one name: `A_hold_answered_unknown_and_then_definitively_...` proves the table takes `Invalid` and `Conflict` at
their word; that a refusal after `Unknown` returns the table to waiting is proved by no test (FM2-3).

---

## FM2-6 (LOW; words) - two sentences nothing closes

1. **In doubt, and in truth settled** (a settlement that threw after its COMMIT; `Design` §5.2 row 2): the seats read
   u - "Ván vừa rồi đang được kiểm tra. Khoản tiền giữ của ván sẽ được xử lý sau khi kiểm tra xong." - and nothing
   more, ever: the resolver sees no `Playing` round, writes no notice, and nothing in the database says the table closed
   in doubt. A loser's balance is lower by its loss, its last word is a promise. The same for a hold that threw and was
   never applied: "the held amount will be handled" for money that was never held (READ `Closing.cs:92`,
   `T/TableActorDoubtTests.cs:104-123, 195-220`). True at the moment it is said; left hanging afterwards.
2. **During the grace**: a player of a round in doubt who taps a tile reads v - "... Vui lòng liên hệ hỗ trợ." - and
   `TableLog.StrandedAtJoin` writes an Error at every tap (READ `src/Platform.GameHost/Tables/TableRooms.cs:176-180`),
   for a state the reaper ends within its grace. An alert on that line will ring at each round in doubt, five times a
   player.

For the lead and the owner: a sentence for (1) needs a mark that survives the table (none exists); for (2), "under
review" rather than "contact support" while a `Playing` round of a closed table holds the stack.

---

## FM2-7 (LOW; INFERRED) - "never too high" is false for a seat that lost exactly its hold

**Where.** `Round.cs:835-841` (`Posted`: `GoldSeq + 1` at the hold and again at the settlement), `Contract:626-629`
("a seat that lost exactly its hold has none [no ledger entry] on its main account"), `Fake:738` (the fake adds one to
every seat's sequence at a settlement), `src/Platform.Core/Ledger/LedgerPrimitives.cs:51-52` (`IsNewerThan` wants a
sequence strictly greater).

**The sequence.** A seat sits at sequence s. Hold: the account moves to s + 1; the table shows s + 1. The seat loses
exactly its hold: the settlement posts nothing on its main account - still s + 1 - and the table shows s + 2. The
player moves money in from its safe to go on: the account is at s + 2; the bus brings that news; `IsNewerThan` is false
(equal); dropped. The seat shows the old number until the account moves again. With Tien Len a net of exactly -hold
is a hand in millions; with a game whose hold is its stake's multiple (the toy `LowCardPays`: the loser pays its whole
hold every round) it is every round.

No decision reads it (the eviction reads `Seat.Settled`, the hold its own lock). The comment is the patch's claim, and
P6.L will run this code on the real ledger. **Red test.** `LowCardPays`, the loser; then `BalanceSeen` with the
sit-time sequence + 2: it must be shown. **Direction.** Add one only where the transaction posted on the main account
(`BalanceAfter` differs from what was shown), or make the fake post like the ledger.

---

## FM2-8 (LOW; INFERRED - I ran nothing) - the red run nobody named: suspects

1. **`TableRoomsTests.While_a_table_waits_for_its_hold_whoever_wants_in_waits_five_seconds_...`**
   (`T/TableRoomsTests.cs:269-319`; touched by this batch). `var asleep = host.Time.Asleep` (`:285`), then
   `AsleepAsync(asleep + 3)` (`:289`) - an EXACT count (`StagedClock.AsleepAsync`: `Asleep == loops`). What is counted
   are the timers of `Task.WaitAsync` inside `TableAsk.WithinAsync` (their state is a task). Such a timer is disposed by
   the promise AFTER it has run its continuations - and the continuation of the last answered ask
   (`JoinAsync(1002)`'s confirmation) is the rest of the test method. If that thread is descheduled between yielding
   and its cleanup (a server's scheduler quantum is long; twelve runs at once), the baseline is read with one stale
   timer in it, the timer then goes, and `asleep + 3` is never met: red after 15 s with "The three asks never waited
   for the table". My first suspect.
2. **`TableDirectoryRaceTests`** (new file, three tests): real threads on purpose, 15 s and 30 s of real patience.
3. **Every `StagedClock.InRealTimeAsync` wait** (15 s; `QuietAsync`, `AsleepAsync`, the pool's fill) spins on
   `Task.Yield()`: each waiting test burns a thread-pool thread, and with many runs at once the loops they wait for
   queue behind the spinners. The bound added in this batch, `ArrivedAsync` (20 s), cannot be the one in the
   `TableWorld` tests - there the call stands at the gate before the wait begins (`TurnAsync` runs on the test's own
   thread up to the gate) - only in `TableRoomsTests`, where the table's loop is real.
4. Not a suspect: `ThroughPausesAsync` and the "pause doubles" tests - one thread, one sleeper.

---

## Ending x who -> words

Letters as `Design` §12: o `Upgraded`, p `RoundVoidedByFault`, q `RoundVoidedForUpgrade`, x1 `ClosedByOperator`,
x2 `ClosedByOperatorRefunded`, y `ClosedByFault`, t `ClosedByFaultResultStands`, u `RoundUnderReview`,
z `RoundNotDealt`, d `Busy`. "Frame" = the one leave frame of a bound socket; "notice" = `game.player_notice`, read at
the next lobby login. All READ from `Closing.cs:58-115, 250-284`, `Round.cs:329-341`, the contract's calls.

| Ending | Dealt seat, socket (frame) | Dealt seat, no socket | Viewer, socket (frame) | Notice |
|---|---|---|---|---|
| Table closes, no round (empty; a fault while waiting; hold `Invalid`; a seat without its row; a refusal naming no seat; operator; retire; stop) | Empty: nothing (binding cancelled). Fault: y. Operator: x1. Retire / stop: o | - | the same | none |
| Void committed by this table as it closes | fault, stop: p. Retire limit: q. Operator: x2 | nothing | fault: y. Stop, retire limit: o. Operator: x1 | every seat of the round, the same sentence as its frame (p / q / x2) |
| Round voided by somebody else (settlement refused "voided"; a quarantine finds it voided) | as above by the cause (fault: p) | nothing | y | the voider's own |
| Round settled when the table closes (fault after the COMMIT; any close in the result phase; a void or a quarantine finds it settled) | fault: t. Operator: x1. Stop / retire: o | nothing, ever | y / x1 / o | none |
| Quarantined (void invalid; found quarantined; settlement refused "quarantined") | u | nothing | y / x1 / o | u, every seat of the round |
| In doubt (hold threw after sent / `Conflict` / replayed at once; settlement threw / `Conflict` / no such round; void threw / `Conflict` / no such round) | u - the seats of the hold REQUEST, held or not | nothing now | y / x1 / o | none now. Later, by the resolver: voided -> its "refunded" words, every seat; quarantined -> u; found settled, or no round -> nothing more (FM2-6) |
| Void before any card, applied: the table waits | owner: d, then the ready marks. Others: no frame | nothing | nothing | z, every seat of the hold - read after later rounds (FM2-1) |
| Void before any card, not applied (invalid -> quarantined; threw / `Conflict` -> in doubt): the table closes | u | nothing | y | u if quarantined; else as "in doubt" |
| Settlement refused "fenced" | nothing (no frame, no write) | nothing | nothing | the fencer's sweep |
| The host ends (its token) | nothing | nothing | nothing | the next start's sweep |

Checked against the three questions: no seat that was not in the round reads the round's words (`IsOfTheRound`,
`Round.cs:548`; `_deal` is the request's seats from `Round.cs:201` and empty whenever the table waits); "refunded" is
reached only from a fate `Voided` (`Closing.cs:90`), which only an applied void, a quarantine that read `Voided`, or a
settlement refused as voided produce; "the result stands" only from a fate `Settled`, which needs `_liveRound` null in
`Settling` / `Showing` (set only after `Applied`: `Round.cs:668-671`) or a void / quarantine that read `Settled`.

---

## What I tried and could not break

**The resolver, (a) a healthy round named.** The table's row is handed over at two places only: `Closing.cs:113` and
`TableRooms.cs:203` (a row just opened, no actor, no round). Before `:113` the live round has a KNOWN fate or is in
doubt: `VoidAsync` -> `UntilKnownAsync` never returns `Unknown` / `Unavailable` (`Round.cs:852-872`); the host's token
ends the turn BEFORE the hand-over (`Closing.cs:195` lets it through; nothing after it runs); `Abandon` hands over
nothing (`Closing.cs:121-139`). Retire touches no running round; the retire limit, a stop, an operator's close all void
first. A quarantine moves the status in the statement that closes the table. I found no caller that closes the row of
a table whose actor plays, awaits a settlement, or resends a void.

**(b) a round in doubt never named.** Only FM2-2 (a second fault inside the closing) and the host's own end (left to
the next start, as designed). A hold in doubt that lands after its row was closed: the fake refuses it (`Fake:640`,
`TableNotOpen`, nothing held); in the real store the hold's `FOR SHARE` makes the close wait for it; and were it to
commit all the same, the next pass finds it under a row closed for longer than the grace. The grace is fairness (a
settlement's chance to land), not safety.

**(c) the exclusion, in the fake.** Real: one status, read and written under one lock, in `Settle` (`Fake:709-712`),
`Void` (`:763-766`), `QuarantineAsync` (`:305-307`) and the resolver (`:327-361`, which calls `Void` under that lock).
A settlement after the resolver's void answers "voided"; a void after a settlement answers "settled".

**(d) the notices.** One for every seat of the round, the seat without a socket too (`Fake:779`;
`T/TableActorDoubtTests.cs:95-97`); none for a round found settled (not in the predicate); a round a void already
voided is not in the predicate either, and a replayed void writes nothing (`Fake:752-756`): never twice.

**No void by the table of a round in doubt.** All origins, by line: hold threw after sent (`Round.cs:282-287`), hold
`Conflict` (`:260-268`), replayed on its first attempt (`:209-218`), settlement threw (`:714-720` with `_inDoubt` set at
`:662`), settlement `Conflict` (`:704-709`) and "no such round" (`:691-696`), void refused "no such round" / `Conflict` /
unknown answer / threw (`Closing.cs:180-199`): each reaches `Closing.cs:73` with `_inDoubt` true or a fate `InDoubt`, and
nothing after it calls the store. The in-doubt state is recorded before the rows are given up on every path.

**The void before any card.** Applied -> `_liveRound` null, stage waiting, `_deal` empty, stacks 0 (the fake), the next
start takes a NEW id (`Round.cs:181`). Unknown / unavailable -> resent without an end, stage `Dealing`, nothing told
(a table stands there as long as the database is away; a stop then leaves the round to the next start). Refused
"quarantined" -> closes, u. "No such round" / `Conflict` / a throw -> in doubt, closes, no second void. Invalid ->
quarantine -> closes (or back to waiting only if the quarantine READ `Voided`). No card after a failed check
(`Round.cs:225-229` returns); no return to waiting on any fate but `Voided` (`Round.cs:333-340`). Nobody outside the hold
reads anything of it.

**The rake's base.** The rate is the hold's (`Round.cs:222`, used at `:539`; the fake reads the round's row,
`Fake:728`). The floor is the same expression at the table, in the fake, in `Settlement.RakeOf`
(`src/Games.TienLen/Settlement.cs:340-341`) and, as `numeric`, in the design's CHECK: `Int128`, no overflow up to
3 x (2^53 - 1) x 10,000. Legal ends: the chop review's vector passes every line (nets sum -160, rake 160 = floor(8,000 x
200 / 10,000), base 8,000 <= 300,000, each net >= -100,000) and is pinned to the coin; a rate of 0 passes (0 <= 0); a
played round's base is at least one stake a loser (`Settlement.cs:513-516`: a loser holds 1 to 13 cards), so
"collected nothing" cannot be; an instant win collects 26 stakes a loser; no loser's end bill exceeds 100 cards
(`SeatSettlement`'s guard, `Settlement.cs:84-88`), so the base is within (seats - 1) x hold for two, three and four
seats; the game's rake IS the floor, so the brake's "<=" is met with equality. Illegal ends: a rake one coin above,
a base one coin short, below zero, above the bound - each stops at the table and at the fake. The bound counts the
seats of the DEAL (`_deal`, `round.Seats`; the design's column `dealt`).

**FM-4 at its three places.** `Round.cs:219-224` (state, then the meter), `:274-295` (the three branches), `:668-673`.
**FM-6.** `Seat.Settled` is null after a NotDealt void, after a refused hold and for a seat that only watched: set at
`Round.cs:744` alone, cleared at `:420` and `:815`; no deal can begin between a result and its phase's end. Nobody is
evicted on a stale or absent number. **FM-7.** The transaction id is in all three conflict lines; the quarantine warns
at 1, 2, 4...; a refusal that removes no seat closes the table; the hold's upper bound is checked.

**The fake against this batch's new words.** `EndSeatAsync` ends exactly the row (`Fake:464`); `Collected` is in the
settlement's intent (`:698-699`) and in the brake; the resolver is the predicate and nothing looser. Looser than the
words: FM2-3 (a refused key), FM2-4 (a conflict is not the key's), FM2-7 (the sequence); `RoundsLeft` is never above 0;
`Unknown` carries two of the ledger's three causes; the quarantine (both of them) ends seats by place and player, and
only the round's; without a clock the fake has no grace.

---

## What the store's author (P6.2a) must be told that the contract's words do not yet say

1. **`HoldAsync`, point (2)** is kept by the key's row only against an attempt the database can see. Against one that
   arrives after a later attempt was refused it needs a refusal that is REMEMBERED for the key, or a fence in the
   request - and then `Refused`'s "nothing was written" has to say what is meant (no money, no round). The test:
   FM2-3's.
2. **Closing a table's row IS handing its live round to the resolver.** `CloseTableAsync` has no guard and says
   "whoever asks". Nothing but the registry writer after `TableClosed` (P6.4b), the sweep of earlier epochs, a
   quarantine and `tables-void` for a round it voids may close a row; an "open table without seats" of the CURRENT
   epoch is not garbage.
3. **The grace bounds an ATTEMPT, not a statement**: every statement of a hold's or a settlement's transaction, its
   lock waits and its COMMIT. And it is not what keeps money right: the void's and the settlement's writes of the
   round's status must meet on the round's row (the second one waits, then finds the status moved).
4. **The resolver's pass on an answer the words do not name**: `Conflict` on the void's key (FM2-4), and that
   `RoundsLeft` counts exactly those. The reaper (P6.6) is written against a fake that never answers it.
5. **Where the sweep of a slot meets the resolver** (the contract calls it harmless): the one whose void is a REPLAY
   writes no second "refunded" notice, and no "table closed" notice for those seats either.
6. **The quarantine "ends its open seats"**: every open seat of the table, by row - the fake ends the round's, by key.
7. **A settlement posts nothing on the main account of a seat whose net is -hold** (the contract says so under
   `SettledSeat`): the table's `Posted()` assumes one entry a seat (FM2-7). Fix the table, or say it here.
8. **`VoidAsync`'s `notice` for `NotDealt`** depends on the ruling on FM2-1: if such a void leaves no notice, the
   parameter becomes optional.
9. For P6.3a rather than P6.2a: `TablePolicy.AliveWithin`'s comment (`src/Platform.GameHost/Tables/TablePolicy.cs`)
   still says the rule is "NOT applied by the core" and that "behind it" means "a socket is bound" - both untrue since
   this batch.
