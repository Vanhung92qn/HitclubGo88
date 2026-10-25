# RF2 - round 2 of the adversarial review of the card-table frame's core (P6.4a): ONLY the patches that answered round 1

Worktree `C:\SourceCode-p6b`, branch `p6/frame-core-r1`, HEAD `f89c549`, `git diff d222d8f f89c549`. Read-only: nothing was edited, built or run
(every "red / green" below about a mutation is INFERRED from reading the assertions, and says so).
Every statement is **READ** (I read the lines) or **INFERRED** (reasoned from what I read).
Paths are relative to `backend/src/Platform.GameHost/Tables/` unless they start with `backend/`, `docs/`, `e2e/`.
"Tests/" = `backend/tests/Platform.GameHost.Tests/Tables/`. "TLFS" = `C:\SourceCode\Client\assets\tlmn\_restored_scripts\r000\TienLenFullScreenGameView.ts` (the production client, opened again for C and for 1(c)).

## Verdict

1. **No CRITICAL, no HIGH.** The fixes of FC-1...FC-11 and of FM-2 / FC-5 / C5 hold where I pushed them: I could not get a seat dealt with nobody behind it past the two checks, could not end the row of a live sitting through the actor or through the garbage rule AS CODED, could not find a refused start that leaves the owner's page without its button while a seat is ready, and found no await and no second binding in the reordered join back.
2. **Two MEDIUM, both at the edges this batch moved.** FC2-1: `SeatMayExist` is written three times and means two things - the design's table, the contract's sentence on `Seating.Unknown` and the fake writer end the row found BY THE KEY (FC-2 again, by the back door), and the one text that asks memory first lets the look be dropped while the caller's own reservation is still published (a place that answers "place taken" until the absent player asks again; the pool's joins are sent there and read "busy"). FC2-2: the recorded "gap" of the ready-but-silent seat is a STUCK TABLE, not a gap of words, and two things the core does today make it worse (it passes the ownership to a silent seat, and matchmaking keeps feeding the table).
3. **Six LOW**: `StopAsync` can return before a table opened across it has ended (my first suspect for the unnamed red run); the owner's liveness is read twice in one lap; the replay after a refusal is pinned at four doors of seven; the reservation clause of the garbage rule runs in no test; three sentences the next author would build wrongly on; what the rewritten fuzz and the watch fake can no longer / still not see.

## Findings

| id | severity | one line |
|---|---|---|
| FC2-1 | MEDIUM | `SeatMayExist(SeatKey)`: design `THIET-KE-P6.md:1330`, contract `TableStoreContract.cs:396-402` and the fake `Tests/TableWorld.cs:112-124` end the open row found by (table, place, player) - the same player's NEW sitting once it retried (FC-2 by the back door); `RegistryWrites.cs:22-28` alone asks memory first, and then a look that meets the caller's own not-yet-released reservation (`TableRooms.cs:242` then `:246`) ends nothing and nothing says it looks again -> garbage row -> `PlaceTaken` -> `TableRooms.cs:228` answers "busy" without trying another table. INFERRED for the writer (P6.4b); READ for the texts and the fake. |
| FC2-2 | MEDIUM (HIGH if it reaches players without a rule) | A seat that is ready and not alive is never dealt, never removed, replayed as "ready" (`Seats.cs:384`) and still TAKEN as ready (`Round.cs:98-102`): at a full table START is offered and can never deal. Stuck table. The ownership passes to a silent seat (`Seats.cs:252,262` ask "bound", not "alive") and `Match` (`TableDirectory.cs:91-105`) sends newcomers to it. |
| FC2-3 | LOW | `TableDirectory.StopAsync` reads the tables (`:194`) BEFORE the openings (`:199`): a table registered between the two reads is missed and the stop returns while its loop still runs. `Tests/TableDirectoryRaceTests.cs:32-47` is exactly this race, hit by chance. |
| FC2-4 | LOW | The owner's liveness is read at `Round.cs:166` and again at `:174`: between the two it may flip, the owner drops out of `dealing`, and a round is dealt WITHOUT its owner - what `docs/THIET-KE-P6.md:1474` says cannot be. |
| FC2-5 | LOW (tests) | The replay after a refused start is asserted at 4 doors (game closed, table not open, no round id, a throw before the hold). At the three doors this batch ADDED - owner not alive `Round.cs:168`, nobody ready-and-alive `:177`, void before any card `:336` - each call can lose its replay with every test green. INFERRED. |
| FC2-6 | LOW (tests) | `TableRooms.cs:273` `|| glance.Reserved.Contains(...)` is executed by no test with a row behind it. Without it the garbage rule ends a row between its INSERT and its Confirm (two tabs): a seat in memory without its row - FC-2's end state. INFERRED. |
| FC2-7 | LOW (words) | (a) `TablePolicy.cs:31-38` still says the liveness rule is "NOT applied by the core" and offers the alternative the lead REJECTED (the gateway ends a silent binding). (b) Seam 2 `Abstractions/TableGame.cs:223-224` still says `ClockRequest.None` = "No clock: the running one is dropped"; `Round.cs:481-486` now makes that step a failed command or a voided round. (c) `docs/THIET-KE-P6.md:1528` "the START button has not shown at all then" is false for an owner that joined back in the result phase. |
| FC2-8 | LOW (tests) | The fuzz fires 0 frames at a table that is settling, showing a result, evicting or dealing again (it was ~80 %), and plays one round a table. `RecordingWatch.SinceLastPing` is a constant a test sets: it never moves with the clock, cannot differ between two reads of one turn, is set in 5 lines of one file, never in the fuzz or the page model. |

---

## FC2-1 (MEDIUM) - `SeatMayExist`: three texts, two behaviours; one ends the wrong row, the other may end none

**The three texts (READ).**
- `docs/THIET-KE-P6.md:1330` (the ONE write protocol, column "Hong thi"): the work loop hands `SeatMayExist(table, seat, player)` to the writer - "the writer FINDS that player's open row at exactly that place and ends it BY ROW ID". No word about memory.
- `backend/src/Platform.Infrastructure/Tables/TableStoreContract.cs:396-402` (`Seating.Unknown`): "whoever reads the player's open row (the registry writer, told to look; the player's next login, tile or join) gets its id with it and ends THAT row." No word about memory either (the general rule at `:435-438` has it).
- `RegistryWrites.cs:22-28`: "ends the open row it finds at that table, by the row's id, UNLESS a seat in memory keeps that id or the player has a reservation there."
- And the executable one, `Tests/TableWorld.cs:112-124`: "As the writer will: it looks for the row by where it would be, and ends what it finds by the row's id" - `store.OpenRowOf(seat)` then `EndSeatAsync(row)`. Memory is not asked.

**(a) The back door - FC-2 again** (the writer built from the design, the contract's sentence or the fake):
1. P joins a pool; table T; reservation #1, place 1 (`Seats.cs:34-43`). `SeatAsync` (`TableRooms.cs:239`): the INSERT commits, its answer is lost -> `Seating.Unknown`. Row R1 = (T, 1, P) is open.
2. `TableRooms.cs:242-247`: `Release` posted, `SeatMayExist((T,1,P))` handed over, P reads "busy". The writer is behind (the same blip).
3. P taps again. `ReadStandingAsync` -> R1; `IsHeld(R1)` false; `EndSeatAsync(R1.Id)` (`TableRooms.cs:169`); `Match` -> T; reservation #2 - place 1 again, the lowest free; `SeatAsync` -> R2 = (T, 1, P); Confirm -> the seat keeps R2.
4. The writer looks: P's open row at (T, 1) is R2. It ends R2 "by the row's id".
5. A seat in memory without its row: P is not sent back at its next login, may sit at a second table, and the next deal that names P answers `NoOpenSeat` -> the whole table closes on a "fault" (`Round.cs:352-358`). FC-2's end state, reached with ids.
"By id" protects only when the id was learnt BEFORE the sitting ended. Here it is learnt by a lookup through the very key seam revision 2 says never names a sitting (`TableStoreContract.cs:343-345`: "Nothing is ever ENDED by this key").

**(b) The look that ends nothing** (the writer built from `RegistryWrites.cs:22-28`):
1. As (a) 1-2. At `TableRooms.cs:246` the reservation #1 is still published: its `Release` was only POSTED at `:242` (players' lane; `TryPost`'s answer is ignored - a full lane drops it and the reservation lives to its 5 s clock). An idle table takes the release in microseconds; a table waiting for its hold or settlement takes nothing until the ledger answers - and an INSERT whose answer was lost and a slow ledger have the same cause.
2. The writer reads P's standing (R1 open), looks at the glance: "the player has a reservation there" -> by the words it does not end R1. Nothing says it looks again. (Second way to the same place: the read is answered BEFORE the unknown INSERT commits - "reads the player's standing until it is answered" is one answered read.)
3. P went away after "busy". R1 stays open at (T, 1) with no seat and nobody looking. The garbage rule only runs on P's own asks.
4. Every join matched to T is given place 1 (`Seats.cs:34`), its INSERT answers `PlaceTaken`, and `TableRooms.cs:228` returns that refusal - "Hệ thống đang bận" - without asking another table. T is waiting with a free place, so `Match` (`TableDirectory.cs:91-105`: waiting first, fewest free, lowest id) names it for the next join too. Until P asks again or the host restarts.
Before this batch the unknown row went to the writer as `SeatEnded(key)`: ended unconditionally, "at least once, until answered". The lateness was bounded by the database; now it is bounded by a player's return.

**Why the tests miss both.** `RecordingWrites.SeatMayExist` writes in the same call and asks no memory; `CatchUpAsync` (`Tests/TableWorld.cs:143-155`) replays `RowsEnded` and `TablesClosed`, never `LookedFor`; the one test of `Seating.Unknown` (`Tests/TableRoomsTests.cs:123-153`) has a writer that is never late and a table that is idle.

**Red tests (words).** (1) `Writes.Late = true`; `NextSeating = Unknown`; the join reads "busy"; the same player joins again and sits at the same place; the writer catches up INCLUDING its looks: the player's open row is still the second one and the owner's next start deals. (2) The table stands in a hold (`Store.Gate`); a join gets `Unknown`; the writer looks now (reservation still published) and again after the gate opens: the row is ended without the player asking again; a third player's join into that pool sits.

**Directions (the lead decides; P6.4b builds it).** One text, said once: the writer READS FIRST, then asks ONE glance "does a seat keep this id / has this player a reservation here", ends by id only on "neither"; a look that met a reservation, or found no row, is repeated after the reservation's life (and after the longest an INSERT can still commit) - it is never dropped. Or hand the reservation's own id with the look. And make the fake do exactly that, with `CatchUpAsync` replaying looks.

---

## FC2-2 (MEDIUM) - the ready-but-silent seat: a stuck table, and two things the core adds to it

**Where (READ).** A "ready" is taken from any bound seat, alive or not: `Round.cs:98-102`. Not dealt: `:174`. Fewer than two -> `RefuseStart(owner, NobodyReady)`: `:175-179`. Replayed as ready: `Seats.cs:384` (`seat.Ready`, no liveness). Nothing removes it: no rule in this step (`docs/THIET-KE-P6.md:1556-1559`, `:1652` - recorded by the author for P6.4b). The ownership asks "bound": `Seats.cs:252`, `:262`.

**What each page shows** (client READ; probes S2, S11):
- **Owner (visible).** The silent seat's ready mark is on; START is up (TLFS:1460-1462: host, not playing, one mark). Tap: START hides (TLFS:254), `cmd 5`; the page reads the toast "Chưa có người chơi nào sẵn sàng." - under a seat marked ready - and ~80 ms later START again (the replayed `cmd 5` of that very seat; S11). Every tap, for ever.
- **Silent seat (hidden tab).** Engine paused, no ping (S2), frames still taken. It said "ready" before it was hidden, or says it by "auto ready" after every 202 (S2, S11-g). Its mark is on, it has no button. When its player comes back to the tab at a waiting table the client LEAVES by itself (TLFS:520-522; S2: the first frame is `[4]`). So this seat never plays here: hidden it is not dealt, visible it is gone.
- **Table of four, three such guests:** the same with three marks; `Free` is 0, nobody else can sit. This is the state the question asked about: START offered, can never deal, three seats "ready".

**Which it is: a stuck table.** No page is dead (the author is right: the button comes back). But the TABLE cannot start for as long as the tabs stay hidden - on a desktop that is unbounded: the browser answers the WebSocket keep-alive of a hidden tab, so the socket never ends - and no clock of the frame ends it. The only exits are human: the owner leaves, or a hidden player returns (and thereby leaves). "Solo" (two seats) is the client's default list (`docs/THIET-KE-P6.md` F22), so one guest who presses READY and switches tab freezes its table.

**What the core adds today** (not P6.4b's future policy - present code):
1. *The exit makes it worse.* The owner leaves -> `EnsureOwner` gives the table to the next BOUND seat (`Seats.cs:259-263`): the hidden page. A hidden owner never sends `cmd 5` (S11-g), and if it did `Round.cs:166` refuses it. The table now WAITS with a free place.
2. *Matchmaking feeds it.* `Match` prefers a waiting table, the fullest (`TableDirectory.cs:91-105`): the next newcomer of that pool is seated there, says ready, and waits for an owner that is not there. Each zombie table takes one newcomer after another (each can leave; the next arrives).
3. *The rule that would clean it cannot fire.* The planned "not ready for 60 s while somebody waits" does not see a seat that IS ready; the planned "owner sat still 15 s" passes the ownership to "the next seat present" - bound, i.e. possibly the silent one again.

**Before this batch** the silent seat was dealt in (FM-2 / C5), the machine played it and it was removed at the end of that result phase ("played no move"): the table healed in one round at the absent player's cost. The lead ruled that out, rightly; what replaced it has no end.

**Tests.** `Tests/TableActorAliveTests.cs:77-90` pins "nobody is ready" and no hold - the words only. The page model has no liveness (FC2-8).

**Red test (words).** Table of two, the guest ready and silent; the owner starts: afterwards no page shows a seat "ready" that the next start would not deal - and, the owner having left, the table is not owned by a seat that is not alive nor matched to a newcomer.

**Directions (the lead decides).** The smallest that closes it with mechanisms the frame already has: (i) a "ready" from a seat that is not alive is not taken (`Round.cs:98-102`; the hidden auto-ready answer to a 202 then changes nothing); (ii) at a start refused for "nobody ready", every ready seat that is not alive loses its mark exactly as a lost socket does (`_readyTakenBack` -> one fresh 202 + replay) - the owner's words become true and the seat becomes "not ready", which the 60 s rule removes; (iii) `EnsureOwner` asks "alive". P6.4b must not open without one of these written down.

---

## FC2-3 (LOW) - a stop can return before a table opened across it has ended

**Where (READ).** `TableDirectory.cs:192-207`: `loops = _tables.Values...` (`:194`); if empty, `Volatile.Read(ref _opening) > 0` (`:199`); else `return`. `Admit` registers the table (`:149`), posts the announcement (`:155-158`), returns; `Open`'s `finally` decrements `_opening` (`:124`).

**Sequence.** The stop's loop reads the tables: empty (A). The opening thread registers its table (B), posts `Stop` to it, decrements `_opening` (C). The stop's loop reads the openings: 0 (D) -> returns. A < B < C < D: the table was told to stop and its loop has not run yet. "This returns once every table's loop has ended" (`:181-183`) is false; the caller goes on (the writer's drain, the process exit) while that table still closes - its `TableClosed` is handed to a writer that may already have drained: an open table row for the next start-up's sweep. A shutdown edge, no money (a table that fresh has no round).

**The right order** is the other one: openings first, tables second. An opening that will register passed the `_closedToSeats` check before the stop set it, so it incremented `_opening` before the stop's loop began; "0 openings" read FIRST means every such table is registered (or already gone) when the tables are read after it.

**Why the tests miss it - and sometimes do not.** `Tests/TableDirectoryRaceTests.cs:32-47` runs `StopAsync` inside the table's construction; its loop then spins on `Task.Yield()` on another thread while the test thread finishes `Admit`. B-to-C is a few hundred nanoseconds; A-to-D is of the same order. When the spinner is preempted between its two reads the test's line 44 (`Assert.True(table.Glance.Closed)`) is red. See "Suspects".

**Red test (words).** 10,000 openings each racing one `StopAsync`: after the stop's task completes, `Glance.Closed` for the table - or a hook that parks the stop between its two reads.

---

## FC2-4 (LOW) - the owner's liveness is read twice in one lap

**Where (READ).** `Round.cs:166` `if (!IsAlive(owner))`; `Round.cs:174` `Seated().Where(seat => (seat == owner || seat.Ready) && IsAlive(seat))`. Each `IsAlive` is a fresh read of a value another thread writes (`TableAudience.cs:60`, `Abstractions/RoomGateway.cs:111-121`: "any thread").

**Sequence.** A owns the table, B and C are ready and alive. A's last ping is 11.9999 s old (or A's socket ends this instant: its watch answers `MaxValue`, its "detached" is on its way). `:166` reads "alive". `:174` reads "not alive": `dealing` = [B, C], two is enough, the hold names B and C, both are alive after it, and the round is dealt to B and C. The owner watches the round it started.
What follows: `docs/THIET-KE-P6.md:1474` - "the owner is always dealt the round it starts, so in mid-round the owner can never LEAVE" - no longer holds: a seat that is not dealt may leave (`Seats.cs:144-148`), `_owner` becomes null with a round on, snapshots told meanwhile mark nobody as owner, and the owner's own `cmd 5` in mid-round is taken as a "ready" (`Round.cs:109-121`). `EndShowingAsync` repairs it. Nobody is dealt in with nobody behind; no money is wrong.

**Why the tests miss it.** `RecordingWatch.SinceLastPing` cannot change between two reads of one turn (FC2-8).

**Red test (words).** A watch whose `SinceLastPing` answers the policy's limit at its first read of a turn and 1 ms more at the second; the owner starts with two seats ready: no hold is sent (or the hold names the owner). Fix: read once a lap (`dealing` from one pass, and `!dealing.Contains(owner)` -> refuse).

---

## FC2-5 (LOW, tests) - the replay is pinned at four doors of seven

Every door that refuses a start and leaves the table waiting (READ):

| Door | Where | Owner reads | Replay asserted |
|---|---|---|---|
| the owner was stood up by the refusal | `Round.cs:157-162` | its leave frame | - (nobody to tell; upkeep passes the ownership: 203, 202, marks) |
| owner not alive | `Round.cs:166-170` | "busy" + marks | **no** (`Tests/TableActorAliveTests.cs:93-113`: the words only) |
| fewer than two ready AND alive | `Round.cs:175-179` | "nobody is ready" + marks | **no** (`:77-90`; the other tests of this door have no ready seat left) |
| no round id | `Round.cs:181-185` | "busy" + marks | yes (`Tests/TableActorHoldTests.cs:263`) |
| a throw before the hold is sent | `Round.cs:289-294` -> `TableActor.cs:396-414` | "busy" + marks | yes (`:284`) |
| game closed | `Round.cs:233-237` | words b + marks | yes (`:159-161`, and "to the owner only") |
| table not open | `Round.cs:238-242` | "busy" + marks | yes (`:184`) |
| hold applied, a seat no longer alive, void applied | `Round.cs:329-338` | "busy" + marks | **no** (`Tests/TableActorAliveTests.cs:118-184`, `Tests/TableRoomsTests.cs:270-319`) |
| start in the result phase | `Round.cs:103-107` | "busy", no replay (by design) | - |

Surviving mutation, the same at `:168`, `:177`, `:336` (INFERRED - not run): replace `RefuseStart(owner, words)` by `BackToWaiting(); _audience.Tell(owner.Place, TableFrames.Error(words));`. The page model (V14) reaches none of the three (no liveness in it). The author's 97 mutations may not have had these call sites.
Order and recipient at every door: the error first, then one `cmd 5` a ready seat, to the owner's place alone (`Round.cs:317-318`, `Seats.cs:382-388`) - READ. The `_retiring` branch the author removed IS unreachable: a waiting table closes in the very turn that hears `Retire` (`TableActor.cs:321-323`, `Closing.cs:58-115` has no await without a live round), a table in play closes inside `EndShowingAsync` before the turn ends (`Round.cs:788-792`), and no message is handled inside a deal.

**Red test (words).** At each of the three doors: the owner's last frames are `[cmd 1, cmd 5 ...]`, and no other seat read a `cmd 5`.

---

## FC2-6 (LOW, tests) - the reservation clause of the garbage rule runs in no test

**Where (READ).** `TableRooms.cs:269-273`: held = `glance.Keeps(row.Id) || glance.Reserved.Contains(row.Key.PlayerId)`. The second half is what covers a row between its INSERT and its Confirm. No test reads a row while only a reservation exists (`grep` over Tests/: `Reserved` is reached through `Glance.Holds` in `TableActorSeatsTests`, never through `IsHeld`).

**What the clause prevents.** Two tabs of one player. Tab 1: reservation, INSERT committed (row R), Confirm on its way. Tab 2 logs in (or taps a tile): its standing shows R; without the clause R is "garbage" and is ended (`TableRooms.cs:61` / `:169`); tab 1's Confirm succeeds; the seat keeps a row that is closed. FC-2's end state again.

**Mutation (INFERRED):** drop `|| glance.Reserved.Contains(row.Key.PlayerId)`: all green.

**Red test (words).** A reservation answered, the row written, the Confirm not yet posted: `LastRoomAsync` and a second `JoinAsync` of that player end nothing; then the Confirm succeeds and the seat's row is open.

---

## FC2-7 (LOW, words) - three sentences the next author would build wrongly on

(a) **`TablePolicy.cs:31-38`** (file not touched by the batch): "NOT applied by the core: the gateway sees pings and a table does not - how a table learns of a binding that fell silent (the gateway ends it, or the table asks its watch) is the one question of step P6.4a still with the lead. Until then 'behind it' means 'a socket is bound'". The core applies it (`Round.cs:137`); and "the gateway ends it" is the alternative the lead rejected in so many words (`docs/soat/p5/findings.md`, ruling 1: "a socket left open and unbound drops its player's moves without telling it"). `ISeatWatch.SinceLastPing`'s remark sends its reader to "its policy" - here.

(b) **Seam 2, `Abstractions/TableGame.cs:223-224`**: `ClockRequest.None` - "No clock: the running one is dropped", with no condition; `:220-221` `Keep` - "the running clock runs on untouched". `Round.cs:481-486` now throws for `None` without `Finished`, and for `Keep` when no clock runs: from `Handle` that is the PLAYER's command failed ("busy", every time), from `Begin` / `Elapsed` the table closed and the round voided. Right for the frame (FC-8); but the game layer's author (P6.5a) reads a seam that still allows it. One sentence on `None` ("only with `Finished`") and one on `Elapsed` ("its clock is consumed: `For`, or the end - never `Keep`").

(c) **`docs/THIET-KE-P6.md:1528`**: "in the result phase the owner's start reads words d with no replay: the START button has not shown at all then". It has, for an owner that joined back during the phase: its snapshot is followed by the marks said during the phase (`Seats.cs:330-335`; `Seats.cs:384` replays every `Ready`, told or not), and a `cmd 5` of somebody else arriving at a waiting host page shows START (TLFS:628-633). The press reads "busy" and hides the button; the marks come again when the phase ends (`Round.cs:798-804`: the owner is `Dealt` and bound). The behaviour is right - I could not break it - the sentence is not. Same paragraph family: `:1474` (FC2-4).

---

## FC2-8 (LOW, tests) - what the fuzz no longer sees, and what the watch fake still forgives

**The fuzz (READ `Tests/TableActorTotalityTests.cs:239-534`).** Every step asserts "in play, fewer than six moves, no settle call" (`:290`) and the generator spends the last move only after the stream (`:303-304`, `:400-404`). So the end of a round happens once a table, in `FinishAndCompareAsync`, by the clock alone, and stops at the first settle call (`:494-498`): the result phase is entered and never left. Fired at a table that is settling, showing, evicting, waiting again or dealing again: **0 frames, 0 leaves, 0 detaches, 0 joins back** (round 1: ~80 % of the frames, garbage and well-formed, hit the result phase). One round a table: nothing is carried from a round to the next.
The class that is invisible now and was at least shot at before: *what a player's frame or a seat's coming and going does between the END of a round and the next deal* - a "ready" said in the phase and told at its end (told twice? to a seat that left?), a join back in the phase and the marks it is replayed, a leave or a drop of a seat the end of the phase is about to judge, the owner's hand-over at the end, `Dealt` / `Leaving` / `Settled` / `ReadyTold` / `QuietUntil` surviving into the next deal, and the liveness rule at that next deal. All of it rests on about ten example tests. Also never in the stream: a watch that refuses in the middle of a narration, a seat a game lets go (`MayLeave` is false in the fuzzed game), `SinceLastPing`.

**`RecordingWatch` (READ `Tests/RecordingWatch.cs`).** Beyond the eleven lines the author lists at `docs/THIET-KE-P6.md:2070-2090` (no recipient check, a failed join's watch not dead, a perfect gateway):
- `SinceLastPing` is `LastPingAgo`, a constant a test sets (`:76-78`), "a live page by default". It does not grow when the world's clock moves (a test that advances 30 s between a "ready" and a start deals as if everybody had just pinged), cannot differ between two reads of one turn (FC2-4), and is read on the test's own thread. Set at 5 lines of `TableActorAliveTests`, nowhere else.
- A NEW watch always starts at zero: "a join back on a socket whose last ping is 11 s old" does not exist.
- `Seal` records the last frame of a watch that is full (`:111-119` asks `Dead`, not capacity).
- `Record` asserts inside `Tell` (`:152-155`): a fake that can throw where the seam says "never" - stricter, but a failure there reads as a table fault.

**The page model (READ `Tests/TableReadyStartModelTests.cs`).** FC-3 is fixed and I could not make it vacuous: `_dealt` is reset at `:441` and set only when a page READ a hand frame afterwards (`:510-512`); every action ends in `SettleAsync`, which reads every bound page to the end and plays a dealt round out, so no hand of the path leaks into the drive; the drive presses only buttons the model shows (`:445-457`). "From the state under test" means "from this state once the store is healthy" (`HealAsync` at `:442`, said at `:439-440`). What it does not reach: liveness (no page is ever silent - FC2-2 and three doors of FC2-5 are outside it), a seat that watches (nobody joins in mid-round: `SettleAsync` is atomic), any action during a round or its result phase, refusals other than game closed / no round id.

---

## What I tried and could not break

**1. Liveness.**
(a) *Who is dealt.* One list a lap: the count (`Round.cs:175`), the deal (`:187`), the hold (`:196-198`) and the check after it (`:225`) all read `dealing`; a lap after a stand-up rebuilds it from nothing (`:155`, `:251`). The count cannot say "enough" and the lap deal fewer; a seat the count excluded is in no hold. The one inconsistency is the owner's double read (FC2-4). A seat whose watch refused a frame inside the stand-up loop has no line (`TableAudience.cs:213-217`) and reads `MaxValue` (`:60`) while still `Ready`: FC-5 is closed structurally.
(b) *The owner.* An owner that is not alive reads "busy" and the marks (`Round.cs:166-170`). Locked out for good: I could not. The client pings 5 s after each pong and gives the socket up 5 s after an unanswered ping (`docs/THIET-KE-P6.md` F36), so a visible page's pings are 5-10 s apart; a new socket counts from its opening and pings at 5 s; a held LogIn has its pings answered (S7); a page that was hidden and returns at a waiting table leaves by itself. What is left is the gateway's reading of the seam's words (section below).
(c) See FC2-2.
(d) *After the hold.* The dead seat's "detached" is handled after the void (internal lane, next message): once - `Unbound` takes the mark back, one fresh 202 and the replay for everybody bound (`TableActor.cs:313-320`, `:361-364`). If the dead seat is the owner, `RefuseStart`'s frame is refused, the seat is unbound through `TakeLost`, the ownership passes in that turn's upkeep, and the late "detached" names a binding nobody holds (`TableAudience.cs:37-40`). No second loss of "ready", no second 203. What the owner reads in the first case - `cmd 1`, `cmd 5` of the dead seat, then a 202 that wipes it - ends with START up over no mark: the accepted ruling 5.
(e) *Viewers.* `IsAlive` is evaluated for the owner and for seats with `Ready` only (`&&` short-circuits at `:174`) and for `dealing` at `:225`. Never for a seat that watches.

**2. A sitting is its row.**
(a) One place creates a seat (`Seats.cs:66`, from `Confirm.SeatRowId`, from `Seating.Seated`); a join back creates none. Given up by id: `Seats.cs:238`, `Closing.cs:109`, `TableRooms.cs:260`; `Abandon` hands nothing, by design. FC-2's own sequence replayed (leave; writer late; garbage rule ends R1; the player sits again at the same place, R2; the late end arrives): it names R1, finds it closed, touches nothing (`Tests/TableRoomsTests.cs:362-395` plays it). The fake's ids are a sequence, never reused (`Tests/FakeTableStore.cs:69`, `:447`, `:521`).
(b) The garbage rule AS CODED: I could not make it end a live row. It reads the database first and memory second (`TableRooms.cs:164-169`; `LastRoomAsync` gets a standing read earlier) and decides on ONE glance (`:272-273`). A reservation is published before its asker hears of it (`Seats.cs:43`, `:168-172`), and is replaced by the seat that keeps the row in one publish (`Seats.cs:65-81`: no publish between the removal and the seat). So for a row that committed before it was read: a glance with neither a seat keeping it nor a reservation of its player means the reservation is gone from memory and its Confirm WILL be declined - the row is garbage. A reservation that lapsed at 5 s while the INSERT was slow is that case, and both ends name the same id. The hole is the writer's version of the rule (FC2-1) and the missing test (FC2-6).
(c) The glance is one immutable record (`TableActor.cs:422-459`); `IsHeld` reads it once. `LastRoomAsync` reads it a second time for "leaving" (`TableRooms.cs:55`): the worst is an `lr` to a seat that went in between -> join back declined -> socket closed -> the next login says the truth.

**3. The replay.** Doors, order, recipient: FC2-5's table. Nothing to replay when no seat is ready: the owner keeps no button until a "ready" arrives - which is the next thing that can happen. A start pressed in the last instant of the result phase: handled before the phase ends it reads "busy" and the marks follow when the phase ends; handled after, it is a start. The reverse order cannot be (one loop).
**S11** (READ `e2e/probes/s11.mjs`, `docs/soat/p6/phep-thu-client.md:540-572`): the real client against frames the PROBE sends by hand (`world.toSeat`) - the stub refuses nothing by itself, so S11 proves the client's half; that the core sends those frames is the unit tests' half (FC2-5). The A/B is sound: case a (error alone: 2.5 s later no button, nothing sent) and case b from that very state (one `cmd 5`: the button is back). The mutation `start-stays-up` (`e2e/probes/page-probe.mjs:412-422`) puts the button back after `sendReady`: it shows the probe sees "the button did not hide" (6 of 15 checks), not "the replay did not bring it back" - b, c, d, e stay true under it. The control carries that half; a fifth mutation ("a `cmd 5` of somebody else no longer looks at the button") would be the direct one.

**4. FC-6.** `OnRejoin` is synchronous; the view is built at `Seats.cs:107` before `Bind` at `:109`; a throw leaves the old binding, the "ready" and the watch untouched and declines the ask (`TableActor.cs:402`). No moment with two bindings: `Bind` cancels and replaces in two statements (`TableAudience.cs:50-52`). `ClockLeft` is capped at what the round asked (`Round.cs:602-611`); `rmT` at 20,000; the client clamps too (`min(rmT / 1000, 20)`, `docs/HOP-DONG-TIEN-LEN.md:661`). The bar under-reports by at most the server's own margin (1 s; 3.5 s in a first turn); the page does nothing when the bar ends (F17) and the turn is still open: nobody is cut off, and the machine never moves under a running bar.

**5. FC-7.** Retire across an opening: `_announced` is written before the tables are enumerated (`TableDirectory.cs:221-225`) and read after the registration (`:155`): told by one or by both. Dispose across an opening: the token is captured at construction (`:50`), the loop starts only after the registration (`:148-150`), ends at once and removes itself (`:244-247`). A table in the pool whose loop has not started takes a `Reserve` in its lane and answers when it does. Stop across an opening: FC2-3.

**6. FC-8 / FC-9 / FC-4.** An instant win and any step with `Finished` pass (`Round.cs:483` asks `Finished is null` first). The frame-side rejection is right; the words are FC2-7(b). A leaving seat is out of `Seated`, in `Rows` and `LeavingRows` (`TableActor.cs:437-446`): not "seated" for the gateway, no `lr`, not garbage, no join back (`Seats.cs:98`), its player refused elsewhere while its money is held. `RemoveSeat` publishes before the hand-over and before the others are told (`Seats.cs:237-239`).

## What the gateway's author (P6.3a) must be told that the seam's words do not yet say

1. **`SinceLastPing` is the SOCKET's, not the watch's.** One timestamp a socket, written by the read loop when a type 7 frame ARRIVES - not when its pong is queued or sent, not behind a budget or the work queue - and read by every watch that socket ever made. "Its opening" is the moment the WebSocket was accepted: not the watch's creation (every JoinRoom makes a new watch; a hidden page that answers a 202 would be "alive" for 12 s each time), not the LogIn's answer.
2. **A watch answers for its socket from the moment it is created**, before the socket has adopted its binding: the table binds first and may ask in its very next message. A watch that says `MaxValue` until adoption makes a seat that has just come back "not alive".
3. **Do not end, cancel or close a silent binding.** `TablePolicy.cs:35-37` still offers it (FC2-7a). The table decides on the number alone.
4. **A watch that refused a frame (fell behind) is dead for this property too**, before its socket has closed. (The table does not depend on it - it drops the line - but the words list three deaths and `Tell` lists four.)
5. **Answer pings from the read loop.** The client's next ping is 5 s after the PONG: every second a pong waits is a second added to the gap the table measures.
6. **`IsSeatedAt` is asked at the moment the frame is handled, never cached**: it is false the instant a seat is taken away or left in mid-round (FC-4, FC-9), and that is what keeps a 1012 out of a change of scene.
7. **`Detached` once a binding, also for a binding the table has already dropped** (a refused frame, a seal race): the table ignores a binding it does not hold.
8. **Opening a table starts its loop on the caller's context** (`TableDirectory.cs:228-233` awaits where `Task.Run` used to be): `Open` must be called with no synchronization context and the default scheduler, as a socket's work loop is today.
For P6.4b (the registry writer and the idle policy): FC2-1's directions, and FC2-2's three points.

## Suspects for the unnamed red run (1 in 27, 12 runs at once)

1. **`TableDirectoryRaceTests.A_stop_waits_for_the_loop_of_a_table_that_was_being_opened_when_it_was_called`**, line 44 or 45. A REAL race in `StopAsync` (FC2-3), not a slow machine: the stop's loop spins on another thread while the test thread registers the table; a preemption between its two reads - more likely with twelve runs on the box - lets it return before the table has handled its `Stop`. New in this batch; "may be mine" fits.
2. **`TableRoomsTests.While_a_table_waits_for_its_hold_whoever_wants_in_waits_five_seconds...`**, line 289: `AsleepAsync(asleep + 3)` is an EXACT count on a clock the host's `TableClock` loop also sleeps on (`TableClock.cs:132`, on the 5 s deadlines the two joins' reservations left behind - a deadline is never cancelled). If that loop has not reached its sleep when the baseline is read, the count ends at +4 and the wait runs its 15 s out. Changed in this batch.
3. **Every test that waits with `StagedClock.InRealTimeAsync`** (a busy `Task.Yield` loop, 15 s) for a loop that needs the same thread pool: all of `TableRoomsTests` through `QuietAsync` (`:759`), the other two of `TableDirectoryRaceTests` (`:28`, `:60`), `TableHostPartsTests:209-220`, `:275-309`. Twelve processes of spinners can starve the loops they wait for.
4. Less likely: the tests bounded by `Store.ArrivedAsync()` on real loops (`TableRoomsTests:282`, `:333`, `:437`) - 20 s is long, and on a hand-driven table the call has arrived before the wait begins.
Not suspects: the fuzz and the page model (seeded, hand-driven, no thread, no real time).

## Passing on (not mine; one line each)

- Money reviewer: `FaultAsync` measures before it closes (`Closing.cs:37-39`); a meter listener that throws there - FM-4's class, in the fault path - leaves `Round.cs:276-288` with a table in `Dealing` and a live round nobody will move. INFERRED.
- Money reviewer: the notice of a void before any card says "the round just now" and is read at the player's next LOBBY login - after any number of rounds at the same table.
- P6.3b: for a game that lets a dealt seat leave, the lobby's 313 (step 4, `docs/THIET-KE-P6.md:1261-1263`) reads the open row and sends the player back to a seat that is "leaving": socket closed at every tap until the round settles. Not reachable with Tiến Lên.
