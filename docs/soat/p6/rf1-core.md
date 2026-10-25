# RF1 - adversarial review of the card-table frame's core (P6.4a): the actor as a concurrent machine, seats and bindings, what each socket is told

Worktree `C:\SourceCode-p6b`, branch `p6/frame-core`, HEAD `0ea2e78`, `git diff main...HEAD`. Read-only: nothing was edited, built or run.
Every statement is marked **READ** (I read the lines) or **INFERRED** (reasoned from what I read; said why).
Paths are relative to `backend/src/Platform.GameHost/Tables/` unless they start with `backend/`, `docs/` or `Client/`.
"TLFS" = `C:\SourceCode\Client\assets\tlmn\_restored_scripts\r000\TienLenFullScreenGameView.ts` (the production client; I opened it for FC-1).

## Verdict

1. **No CRITICAL and no HIGH.** I could not get a frame of one seat to another seat's binding, could not make a player's message end, void or freeze a table, and could not make one socket grow a lane without bound. The structure (one loop, immutable round, a frame that carries its own recipient, bindings compared by reference, claim-or-give-up asks) holds where I pushed it.
2. **Three MEDIUM.** FC-1: an owner's START that the server refuses leaves the real client with no START button and the guest with no READY button - the table cannot start until somebody leaves or reloads. FC-2: a "seat ended" that is still on its way to the database, keyed by (table, place, player), can end the row of the same player's NEXT sitting - a seat in memory without a row, and the table closes on a "fault" at its next deal (the writer is P6.4b: INFERRED). FC-3: the V14 model test's liveness assertion is vacuous for every state reached after a first deal.
3. **Eight LOW** (edge races, a join-back that is not atomic, a round the frame lets live without a clock, test gaps). Before the gateway is built on this core the lead should rule on FC-1 and FC-2, and write down three things the core silently needs from the gateway (section "What the core needs from the gateway").

## Findings

| id | severity | one line |
|---|---|---|
| FC-1 | MEDIUM | A refused START (game switch closed, no round id, table not open, a start that threw) strands the table: the client hid its START button on the click and no frame of the refusal makes it look again; the guest is "ready" with no button either. |
| FC-2 | MEDIUM | A stale `SeatEnded(SeatKey)` in the registry writer's hands ends the NEW row when the same player re-sat at the same place meanwhile (the garbage rule makes the re-seat possible): memory seat without a row -> `NoOpenSeat` -> the whole table closes on a fault; the player can sit at a second table. INFERRED for the writer (P6.4b). |
| FC-3 | MEDIUM (test) | `TableReadyStartModelTests`: `_dealt` is never reset, so `DriveToADealAsync` returns true for every path that already contains a deal - "from every state ... a round is dealt" is unproven for all post-round states. |
| FC-4 | LOW | After a stand-up inside the deal, the table awaits the second hold with a Glance published BEFORE the removal: `IsSeatedAt` / `IsHeld` still say "seated" for the seat just taken away -> the gateway closes its socket in mid scene change (ruling C15 says drop) and a login is sent back to a seat that is gone. |
| FC-5 | LOW | The dealing set is `owner || Ready`, never `IsBound`: a seat whose watch refuses a frame inside the stand-up loop is still Ready when the next hold is built, and is dealt in with nobody behind it. |
| FC-6 | LOW | A join back is not atomic: the old binding is cancelled, "ready" and "leaving" are cleared and the new watch is bound BEFORE the game's view is built; if the view fails, the working socket is silently unbound and the table keeps telling a watch the contract says "was told nothing and is discarded". The Tiến Lên layer can hit this easily (rmT above 20,000). |
| FC-7 | LOW | `TableDirectory.Open` races `Retire` / `StopAsync` / `Dispose`: a table opened across the announcement never hears it (`StopAsync` can wait for ever), and a loop that ends before `_tables[id] = ...` leaves a dead table in the pool. |
| FC-8 | LOW | A round with no clock and no end is accepted: `Elapsed` answering `Keep` (the clock is already consumed) or any step answering `None` without `Finished`. With the seat to act absent the table stays in Playing and its dealt seats cannot leave - the one stage the table cannot leave by itself. |
| FC-9 | LOW | A dealt seat a game lets go in mid-round (`Leaving`) is still "seated" for `IsSeatedAt` and for `lr`: a stray tap of the leaving page gets its socket closed (1012), the login is sent back, and the join back un-leaves the seat. Not reachable with Tiến Lên (`MayLeave` is false for a dealt seat). |
| FC-10 | LOW (test) | The V31 fuzz: about 80 % of the 30,000 frames are fired at a table whose round is already over (INFERRED from the generator's odds); the clock never moves, the mailbox never holds two messages, no seat-life-cycle message is in the stream. |
| FC-11 | LOW (tests) | Six assertions that prove less than their names (the closed-switch test presses START a second time by fiat; `RecordingWrites.Late` is never used; "taken away" is tested with an own leave only; a stale non-null binding in a leave; the quiet of another seat; another player's reservation). |

---

## FC-1 (MEDIUM) - a refused START strands the table on the real client

**Where.** `TableActor.Round.cs:118-134` (`StartAsync`), `:160-164` (no round id -> `BackToWaiting(owner, Busy)`), `:192-199` (hold refused `GameClosed` / `TableNotOpen`), `:226-233` (an exception before the hold was sent: stage back to Waiting, rethrown), `:242-249` (`BackToWaiting`: one `cmd 1` to the owner, nothing else), `TableActor.cs:384-394` (`CommandFailed`: `cmd 1` "busy"). All READ.

**The client (READ, TLFS).**
- `:244-255` - the START button's click handler: `l.btn_begin.node.active = false, l.sendReady()` (and the same inside the "Có người chơi chưa sẵn sàng" popup's OK). The click HIDES the button before the server has said anything.
- `:1460-1462` `checkBeginButtonState()` is the only code that shows it again, and it has exactly three callers: `:622` (a 203 that names me), `:631` (a `cmd 5` of somebody ELSE while I am the host), `:1456` (`removePlayer`, a `200 t=2`).
- `cmd 1` (`ERROR_MESSAGE`, around `:790`) is a toast and nothing else.
- The guest's READY button was hidden by its own echo (`:631`, `this.isMe(e) && (this.btn_ready.node.active = false)`) and comes back only at a 202 (`prepareNewGame`).
- The documents say the same: `docs/soat/p6/phep-thu-client.md:226` ("chạm => đúng một `cmd 5`, nút tự ẩn"), `:236-238` ("`btn_begin` chỉ đổi trong `checkBeginButtonState` (...), trong cú bấm của chính nó, `initUI` và `startGame`"); `docs/HOP-DONG-TIEN-LEN.md:405-407`; and the author's own page model, `TableReadyStartModelTests.cs:117` (`PressedStart() => StartButton = false`).

**Sequence.**
1. Table of two. A owns it, B said "ready": B's page shows its mark and no READY button; A's page shows START.
2. One of: the operator closes the game's switch; the pool of round ids is empty (the database was away for a moment); the hold answers `TableNotOpen`; `HoldFor` / `ParametersOf` throws.
3. A taps START. The page hides the button (TLFS:254) and sends `cmd 5`.
4. The table: `OnReadyAsync` -> `StartAsync` -> `DealAsync` -> refusal -> `BackToWaiting`: stage Waiting, `[5,{cmd:1,mgs}]` to A. B stays `Ready` / `ReadyTold`. No 203, no `cmd 5`, no `200 t=2`, no 202 is told to anybody.
5. A reads a toast ("Game đang tạm dừng để bảo trì..." or "Hệ thống đang bận, vui lòng thử lại.") and has NO button. B has its mark and no button.
6. The switch is opened again / the pool is filled. Nothing changes on either page. Nobody can press anything that deals. The table starts again only when somebody leaves and comes back, reloads, or (table of four) a third player sits down AND says ready.

A refusal that removes a seat is fine: the `200 t=2` makes A's page look at its button again (`removePlayer`, TLFS:1456). "Nobody ready" is fine too (nothing is ready to start with). The dead end is exactly "refused, and a ready seat is still there".

**Why MEDIUM and not HIGH.** It needs a refusal (an operator's action or a fault), and leaving or reloading recovers. But it is routine, not exotic: closing the switch is the documented way to stop new rounds, and the design's planned early refusal at the start (`docs/THIET-KE-P6.md:1344-1347`, "bản đệm của host ... chỉ để từ chối sớm ... Không đủ => `cmd 1 {mgs}` cho chủ bàn", P6.6) adds one more door to the same dead end. Every waiting table whose owner tried START while the game was closed stays stuck after it reopens. The 15 s "owner sat still" rule of P6.4b would move the ownership eventually; the design says that clock does not run while the frame itself refuses the start.

**Why the tests do not catch it.**
- `backend/tests/Platform.GameHost.Tests/Tables/TableActorHoldTests.cs:134-156` (`While_the_games_switch_is_closed_the_owner_reads_so_the_table_keeps_waiting_and_deals_as_soon_as_it_is_open`) opens the switch and calls `world.ReadyAsync(owner)` again - a START the real page can no longer send. It is the door the author warned about, turned toward the client: the test presses a button that is not there. Same in `:237-250` (no round id).
- The V14 model (`TableReadyStartModelTests`) does model the click hiding the button, but its store never refuses a hold and its pool is never empty, so no path contains a refused start with a ready seat.

**Red test (words).** (a) In `TableActorHoldTests`' closed-switch test: after the refusal the owner's socket must have read, after the `cmd 1`, one `[5,{cmd:5,uid}]` for each seat that is still ready. (b) In the page model: add the action "the next hold is refused (game closed) / the pool has no id" before a `start`; the invariant "everybody presses what they are shown and a round is dealt" must still hold once the store is healthy.

**Smallest fix I see (the lead decides).** After every refused start that leaves the table waiting - `BackToWaiting`, the `_retiring` branch, and `CommandFailed` for the owner's `cmd 5` - tell the owner the replay (`ReplayReady(owner)`): a "ready" of somebody else ARRIVING is one of the three moments the client looks at its button (TLFS:631). It is the replay rule the frame already has; no new frame, no client patch.

---

## FC-2 (MEDIUM) - a removal still on its way to the database ends the row of the player's next sitting

**Where (READ).**
- A seat is given up memory first and its KEY is handed over: `TableActor.Seats.cs:229` `_registry.SeatEnded(new SeatKey(TableId, seat.Place, seat.PlayerId))`; also `TableRooms.cs:241-245` (`Seating.Unknown`) and `:257-259` (a confirmation declined or given up).
- The garbage rule ends a row directly, in the asking socket's turn: `TableRooms.cs:59` (`LastRoomAsync`) and `:167` (`JoinPoolAsync`).
- The seam: `backend/src/Platform.Infrastructure/Tables/TableStoreContract.cs:393-403` - `EndSeatAsync(SeatKey)` "Ends the open row of seat, if there is one: exactly that table, place and player", called by the writer "at least once ... again after every Unavailable until answered - it never drops one".
- `RegistryWrites.cs` (`IRegistryWrites.SeatEnded(SeatKey)`): no row id, no generation. `Seating.Seated` returns none either.
- The design wrote something else: `docs/THIET-KE-P6.md:1196` - the writer runs `UPDATE ... SET left_at ... WHERE id = $1 AND left_at IS NULL` on a "dòng ghế" (a row id). The seam that was frozen and the core that was built identify a sitting by (table, place, player), which the same player can occupy twice.

**Sequence** (the writer is not written yet - the steps marked * are INFERRED from the contract's words above).
1. A sits at place 0 of table T, P at place 1 (row R1 = (T, 1, P), open).
2. P leaves (a tab that comes back to a waiting table sends LeaveRoom by itself - F10). `RemoveSeat`: place 1 is free in memory, `SeatEnded((T,1,P))` goes to the writer.
3. * The writer's `EndSeatAsync` gets `Unavailable` (a database blip) and sleeps its pause before sending the same key again.
4. P taps the stake tile again. Its open row sends it back to T by its real id (design section 5.8, step 4 of 313); `JoinBackAsync` finds no seat and closes the socket; the next login's `LastRoomAsync` finds "a row no memory holds" and ends it at once (`TableRooms.cs:59`, the database is back). No `lr`; P taps the tile again: `JoinPoolAsync` -> `Match` picks T (waiting, the fullest) -> `OnReserve` gives the lowest free place, 1 -> `SeatAsync((T,1,P))` -> row R2, open, the SAME key -> `Confirm` -> P is seated in memory.
5. * The writer wakes and sends its pending `EndSeatAsync((T,1,P))`: "exactly that table, place and player" - it ends R2.
6. Now a seat is in memory with no open row. The invariant the contract names ("a seat in memory has an open row", `TableStoreContract.cs:365`) is broken, silently. Then: P's next login reads no seat -> no `lr` -> a page at the table gives the table up (F9) while the seat stays; P may sit at a second table (no open row, so "one table per account" does not bite); and the first deal that includes P answers `SeatHoldFault.NoOpenSeat`, which `StandUpAsync` treats as a fault of the table (`TableActor.Round.cs:259-266`): every seat at T reads "Bàn đã đóng do sự cố máy chủ..." and is put out.

The same shape without any blip: `Seating.Unknown` or a declined `Confirm` hands the key over (`TableRooms.cs:244`, `:258`), the player retries, the garbage rule and the new insert win the race against the writer's queue.

**Why MEDIUM.** It needs the writer to be behind by a few seconds while the join's own statements succeed (the tail of a database blip, or a backlog). The design says exactly this fault must be survived ("DB sập 20 s => dòng ghế mở thêm 20 s ... DB về là bộ ghi làm nốt"). The damage falls on other players (a table closed on a "fault") and on the "one table per account" rule.

**Why the tests do not catch it.** `RecordingWrites` (`backend/tests/Platform.GameHost.Tests/Tables/TableWorld.cs:140-196`) writes to the fake store in the same call - "a registry writer that is never behind". It has a knob for the other case, `Late` (`:145`), and no test sets it (READ: `grep` over `backend/tests` finds no use). The fake store ends a row by key too (`FakeTableStore.cs:376-386`), so it would show the bug the moment a test let the writer be late.

**Red test (words).** `Writes.Late = true`; P leaves a table another seat keeps open; P joins the pool again (the garbage rule ends the old row, P gets the same place); then replay what the writer still holds (`store.EndSeatAsync(key)` for each recorded `SeatsEnded`); assert P still has an open row, and that the owner's next start deals instead of closing the table.

**Directions (the lead decides - a frozen seam is involved).** The writer ends by the row's own id (what the design wrote: `Seating.Seated` would carry it and `SeatEnded` would hand it over); or the table refuses to reserve a place for a (place, player) whose removal the writer has not acknowledged; or the garbage rule does not run for a key the writer still holds. The second and third need no seam change.

---

## FC-3 (MEDIUM, test) - V14's "a round is dealt from every state" is vacuous after the first deal

**Where (READ).** `backend/tests/Platform.GameHost.Tests/Tables/TableReadyStartModelTests.cs`: `_dealt` is a field of the model table (`:389`), set in `SettleAsync` whenever any page was dealt a hand (`:412-414`), and never reset. `DriveToADealAsync` (`:363-383`) returns `true` as soon as `_dealt` is true after pressing a START, and `return _dealt` at its end.

**Sequence.** `ReplayAsync(path)` builds a fresh table and plays the path; `DoAsync` ends in `SettleAsync`, which plays every dealt round to the end of its result phase. If the path contains one successful `start`, `_dealt` is already true when the search calls `DriveToADealAsync()` (`:51`). From there the method cannot return false: with a START shown it returns true right after pressing it, whatever the server answered; with no button shown at all it falls through three passes and returns `_dealt`, true.

So for every path that contains a deal - every path from length 4 on that pressed START (`join, join, ready 1, start 0`), from length 3 with "auto ready" - the assertion "nobody can press anything that gets a round dealt" can never fail. The states it is blind to are the post-round ones: the end of the result phase, the "ready" said during it and told at its end, the viewers' fresh snapshot, an owner taken away after the round. The violations list (a hand dealt to a page that does not show itself ready) is still checked there; the liveness is not.

**What I did about it.** I walked the post-round states I could think of by hand (owner dropped during the round; a viewer that said ready in mid-round; "auto ready" firing at the page's own result timer before the server's phase ends; an owner removed at the end of the phase) and found no dead end. That is reading, not proof - I could not run the test with the fix.

**Red test.** Count the deals before the drive and require one more after it (or reset `_dealt` on entry). Whether the search then stays green is unknown.

---

## FC-4 (LOW) - the Glance is stale while the second hold of a deal is awaited

**Where (READ).** `TableActor.Round.cs:144-145` (`_stage = Dealing; Publish()` - the only publish of `DealAsync`), `:200-206` (a refusal for some seats -> `StandUpAsync` -> `continue`), `:256-294` (`StandUpAsync` -> `RemoveSeat`, no publish), `:181` (the next hold is awaited). `TableActor.Seats.cs:212-231` (`RemoveSeat`: seal, null the place, hand the key over, tell the others - no publish). `TableRooms.cs:118` (`IsSeatedAt` reads the Glance), `:263-266` (`IsHeld`).

**Sequence.** A (owner), B and C ready. A starts. The hold is refused for B (cannot cover). `RemoveSeat(B, words)`: B's socket gets its ONE leave frame and has no binding from that moment; the loop goes on and awaits the second hold for A and C. Until that hold answers - milliseconds on a good day, the whole of a database blip on a bad one, the table resends for as long as it takes - the published Glance still lists B:
- B's page shows the table for another 0.8-1.4 s and its socket stays open for 1.5-2.6 s (probe S8); a room frame it sends finds `IsSeatedAt(B, T) == true`, and the gateway closes that socket (1012) instead of dropping the frame. The ruling C15 (design section 5.9, case (i)) says a 1012 here "làm client nối lại giữa lúc nó đang đổi cảnh" and must not happen; `TableRooms.cs:111-117` promises "its seat is gone, so this answers false for it".
- B's next login: `LastRoomAsync` -> `IsHeld` true -> `lr` to a seat that is gone -> join back declined -> socket closed again.
- B tapping a stake tile: "Bạn đang ngồi ở một bàn khác."

The author's own lesson (NHAT-KY, "Glance phải được công bố trước khi trả lời một câu hỏi làm đổi ghế") was applied to asks (`Answer()` publishes first) and not to a seat taken away by the table. At the end of a result phase the same order (seal, then publish at the end of the turn) is only microseconds wide; inside the deal it spans an await.

**Tests.** `TableRoomsTests.Whether_a_player_is_seated_at_a_table_..._stops_being_true_the_moment_the_seat_is_taken_away` (`:398-423`) exercises a seat given up by its own leave, which goes through `Answer()`.

**Red test.** Three seats, the first hold refused for one, the store's gate closed on the second hold: while the table waits, `Rooms.IsSeatedAt(removed, table)` must be false and `Glance.Free` must count the place. Fix: publish in `RemoveSeat`.

---

## FC-5 (LOW) - a seat whose watch died inside the stand-up loop is dealt in

**Where (READ).** `TableActor.Round.cs:153` `Seated().Where(seat => seat == owner || seat.Ready)` - no `IsBound`. `TableAudience.cs:181-201` (`Send` -> `Lose`: the line is dropped and the place queued; `Ready` is cleared only when `UpkeepAsync` calls `Unbound`, at the END of the turn - `TableActor.cs:337-341`).

**Sequence.** A (owner), B, C ready. The hold is refused for B. `RemoveSeat(B)` tells everybody `200 t=2`; C's watch refuses that frame (its socket fell behind or just died; the gateway's "detached" is not here yet). `Lose(C)`: C has no line, but `C.Ready` is still true. The loop builds the next hold from `owner || Ready`: C is in it. If C's login is still live the hold commits and C is dealt in to a round nobody is behind: the machine plays its turns and it pays for a round its page never drew.

The design's rule (section 5.10, the lead's): "Một ghế không có ai phía sau không bao giờ được chia". The same exposure exists by design for a socket that dies while the hold is awaited, and for a half-open one (C5, not applied), so this adds a narrow door, not a new kind.

**Tests.** `TableActorSeatsTests.A_seat_whose_watch_refuses_a_frame_is_unbound_at_once...` makes the watch refuse in an earlier turn, so `UpkeepAsync` has cleaned up before the start.

**Red test.** As that test, but the first frame the dying watch is told is the `200 t=2` of a seat stood up inside the deal: the second hold must not name it. Fix: `&& IsBound(seat)` in the filter (it makes the rule structural).

---

## FC-6 (LOW) - a join back changes the seat before it knows it can answer

**Where (READ).** `TableActor.Seats.cs:102-112`: `_audience.Bind(...)` (cancels the old watch, `TableAudience.cs:50`), `Unbound(seat)` (clears "ready", may order a fresh 202 for the others), `seat.Leaving = false`, `seat.LoginId = ...`, and only then `TellSnapshot` -> `round.ViewOf(...)` (`:334`), which may throw; `TableActor.cs:384-394` then declines the ask and `TableRooms.cs:141` answers `Close`. `OnConfirm` (`:65-81`) has the same order: the reservation is removed, the seat placed and bound before any frame is built.

**Sequence.** The guest is dealt in and plays on socket 1. A second socket of the same player (a second tab, or the client's own second JoinRoom - probe S5 saw two) joins back; the round's view throws. Result: socket 1's watch is cancelled (its page is not told and is no longer bound - "a room frame it sends later finds it unbound"), socket 2 is closed, and the audience holds a binding the gateway never adopted, on a watch the contract (`Abstractions/RoomGateway.cs:225-226`) says "was told nothing and is discarded". The table goes on telling that watch the round's frames, the seat's private ones among them, until it refuses one; the recipient check must drop each (an Error line "never normal" each time, if the watch is not dead). The seat is absent meanwhile: the machine plays its turns.

**Why it is not theoretical for Tiến Lên (INFERRED - P6.5a is not written).** `backend/src/Platform.Protocol/TienLen/TienLenFrames.cs:228-230` throws when `rmT` is above 20,000. The core hands `ClockLeft()` (`TableActor.Round.cs:468-469`) as it is: up to 21,000 for a plain turn, 23,500 for the first turn, and 600 more when the frame topped the clock up for a quiet - more than "the clock the round last asked for", which is what `ITableRound.ViewOf` documents. A game layer that passes it through unclamped fails every join back in the first seconds of a turn, and each failure unbinds the socket that worked.

**Tests.** `TableHiddenCardsTests.A_round_that_answers_with_the_view_of_another_seat_fails_that_join_back...` asserts that nothing was told and the table lives; it does not look at the seat's first socket (cancelled) or at the binding left behind.

**Red test.** After the failed join back: the first socket's watch is not cancelled, its next move reaches the rules, and the watch of the failed join is told nothing more. Fix: build the view (it is pure) before touching the audience; and say in `ViewOf`'s contract that `clockLeft` may exceed the round's own clock.

---

## FC-7 (LOW) - opening a table races the host's announcements

**Where (READ).** `TableDirectory.cs:107-127` (`Open`: checks `_closedToSeats`, builds the actor, adds it to the pool under the lock, then `_tables[tableId] = new Held(table, pool, Task.Run(() => RunAsync(table)))`), `:130-134` / `:151-156` (`Retire` / `StopAsync`: set the flag, then enumerate `_tables.Values`), `:159-164` (`Dispose`), `:174-191`, `:204-218` (`Forget`).

**Sequences.**
1. A join passes the `_closedToSeats` check; `Retire()` sets the flag and tells every table; the join then inserts its table. That table never hears `Retire`: it takes the seat it was opened for and plays on a retiring host until the limit.
2. The same with `StopAsync()`: `Tell(Stop)` enumerated before the insert, `Task.WhenAll(_tables.Values...)` after it - the stop waits for a loop nobody told to stop, for ever (until the caller disposes).
3. `Task.Run` starts the loop before `_tables[tableId]` is assigned. A loop that ends at once (the host was disposed in between: `_stop.Token` on a disposed source throws inside `RunAsync`, the `finally` runs `Forget`) finds nothing to remove; the assignment then registers a table whose loop is dead: it stays in `_tables` and in its pool, is matched for joins, and never answers.

All three are shutdown or retire-edge races, microseconds wide. No test runs `Open` against `Retire` / `StopAsync`. Fix: re-check the flags after the insert (post the pending `Retire` / `Stop`, or undo), and assign `_tables` before the loop starts.

---

## FC-8 (LOW) - a round with no clock and no end is accepted

**Where (READ).** `TableActor.Round.cs:481-487`: `_roundClock = null` BEFORE `round.Elapsed(...)`, then `Commit(moved, Checked(moved), ...)`; `Commit` (`:439-456`): `Keep` changes nothing - the clock stays null. `Checked` (`:362-385`) rejects eight impossible steps (the tests' `WrongSteps`) but not this one, nor `ClockRequest.None` with `Finished == null`.

**Sequence.** A game's `Elapsed` answers `Moved(..., Keep, ..., Finished: null)` ("keep the running clock" - which has just run out). The step is told, the round is swapped, and the table is in Playing with no deadline anywhere. If the seat to act is absent, nothing ever happens again: the dealt seats cannot leave (`MayLeave` false -> the refusal -> the client reconnects and resumes into the same frozen round), the owner cannot change, and only a retire limit, a stop or an operator ends it. It takes a wrong game, not a player; but `Checked` exists exactly to turn a wrong game into a fault of the table (void, close), and this is the one wrong step that produces a state the table cannot leave by itself.

**Red test.** A ninth `WrongSteps` case for the clock path: "the clock ran out and the round keeps it" -> the table closes on a fault and the round is voided, like the other eight.

---

## FC-9 (LOW) - a seat that left a round its game lets it leave is still "seated" for the gateway

**Where (READ).** `TableActor.Seats.cs:143-151` (`Leaving = true`, the binding cancelled, the place and the row kept until the settlement), `:104` (`OnRejoin` clears `Leaving`), `TableActor.cs:404-420` (`Look`: the seat is still in `Players`), `TableRooms.cs:118`, `:263-266`.

**Sequence** (a game whose `MayLeave` is true for a dealt seat - the toy `LowCardPays`; never Tiến Lên). The seat leaves in mid-round and is answered `[4,true,0,0,0,""]`; its page starts leaving but keeps its slot socket for 1.5-2.6 s and still sends what the player taps (probe S8). That frame comes from a socket bound to nothing whose player `IsSeatedAt` the table -> 1012 in mid scene change (again what C15 rules out). The reconnect's login gets `lr` (`IsHeld` is true); a page still at the table scene joins back; `OnRejoin` sets `Leaving = false`: the player who left is seated again, and at the end of the result phase the seat is not given up. The comment at `:145-146` says the player "may come back to it meanwhile" - by choice, I assume, not by a stray tap. For the lead: either a leaving seat is not "seated" for `IsSeatedAt` / `lr`, or the design says a leave in mid-round can be undone by any later login.

A smaller cousin: `Glance.Players` counts reservations, so `IsSeatedAt` is true during the milliseconds between a reservation and its confirmation. I found no path where a second socket knows the table's id that early; noted only.

---

## FC-10 (LOW, test) - what the V31 fuzz fires at, and what it cannot see

**Where (READ).** `backend/tests/Platform.GameHost.Tests/Tables/TableActorTotalityTests.cs:183-273`, generator `:357-381`.

- **Most frames hit a finished round (INFERRED from the odds; I did not run it).** While the round is on, 12 % of the frames are a valid move of the seat in turn (`pick < 12 && !Over`); six such moves end the round (3 seats x 2 turns), so a round lasts about 50 frames. The other ~200 of each 250 are fired at a table that sits in its result phase for the rest of the stream (the clock never moves, so the phase never ends): there a game command is dropped at the stage check and never reaches a round. The test's own final assertion (`valid >= seeds x rounds x 6`) requires every round to have ended inside the stream. "30,000 frames fired at tables in mid-round" (the journal and the commit) is nearer 6,000; garbage that reaches `ITableRound.Handle` (a dealt seat x the game's command) is in the hundreds.
- **Invisible to it:** time (no `ClockDue` between frames: a move racing its clock, a stale deadline, a machine's move are never in the stream); the lanes (one frame, one drain: the mailbox never holds two messages, so the order of the lanes and the share are not exercised); every message that is not a room command (leave, join back, detach, reserve, confirm, balance news) interleaved with garbage; and anything both twins do alike - the twin is the same code, so the comparison is differential in the garbage only.
- "Byte for byte" is the decoded frame's JSON text (`:258-260`); the watch does compare the two codecs of each frame.

**Red test.** Keep the table in mid-round (stop feeding valid moves after five, or deal again), let the clock move by random amounts between frames, post two or three frames before each drain, and mix in leave / join back / detach from the same generator.

---

## FC-11 (LOW, tests) - assertions that prove less than their names

1. `TableActorHoldTests.While_the_games_switch_is_closed_..._deals_as_soon_as_it_is_open` (`:134-156`) and `With_no_round_id_left...` (`:237-250`): the owner "starts" a second time by a direct post. See FC-1.
2. `RecordingWrites.Late` (`TableWorld.cs:145`) is used by no test: the registry writer is never behind anywhere. See FC-2.
3. `TableRoomsTests.Whether_a_player_is_seated_..._the_moment_the_seat_is_taken_away` (`:398-423`): only a seat given up by its own leave. A seat the TABLE takes away (the case C15 is about) publishes later. See FC-4.
4. `TableActorSeatsTests.A_leave_from_a_socket_that_was_replaced...` (`:218-235`) passes `Binding: null` only. The line under test is `!ReferenceEquals(holder, leave.Binding)` (`TableActor.Seats.cs:132`); a mutation to `leave.Binding is null` stays green, and with it a leave that still carries the OLD binding object (the gateway has not yet seen the cancel) would free the seat the other tab plays.
5. `TableActorSeatsTests.A_turn_that_begins_in_the_quiet...` (`:406-436`) pins "the seat's own quiet lengthens its turn". "The quiet of seat X never lengthens seat Y's turn" is not pinned: taking the quiet of any seat (or the latest) instead of the timed seat's passes, because the only other turn in the test begins after every quiet is over.
6. `OnConfirm`'s second guard, `held.PlayerId != confirm.Session.PlayerId` (`TableActor.Seats.cs:59`): no test confirms a live reservation with another player's session. Defensive only (`TableRooms` cannot build such a message).

---

## What I tried and could not break

**Hidden cards (READ: `TableAudience.cs` whole, `TableActor.Seats.cs:311-346`, `TableActor.Round.cs:362-465`).**
- A private narration goes to `_lines[frame.Seat]` and nowhere else; the seat comes from the frame, and `Prepare` rejects one for a seat outside the deal. The line at a dealt seat's place cannot change hands while the round is on: every removal of a seat is gated by "waiting, showing, or not dealt" (`OnLeave`), by the stand-up before any card exists, by the end of the result phase, or by the table closing; a dealt seat a game lets go keeps its place (`Leaving`). So "a socket that left and whose place was taken by another player" cannot meet a private frame.
- A replaced socket: `Bind` cancels the old watch before the new line exists; there is no path that tells the old watch again, and a command or a "detached" through the old binding object is nothing (`SeatOf` compares references).
- A viewer, a seat confirmed in mid-round: a new `Seat` is never `Dealt`; it gets the frame's plain snapshot and the game is not asked (`ViewOf` is called at one place, for `seat.Dealt` only, and the answer must name that seat).
- `AllExcept` is computed over the lines at the moment of telling, inside the same turn as the step - no stale list. Its frame is a `TableFrame`.
- Every `Tell`, `TellSnapshot` and `Seal` names the binding stored WITH the watch (`Line(Binding, Watch)`, three call sites): the table cannot say "this binding's frame, through that watch". The check itself is the gateway's and does not exist yet.
- "A frame queued before a rebind and delivered after it" lives entirely inside `ISeatWatch` (the gateway). The table holds no queue of its own.

**Totality.** Every player's message runs under one catch (`TableActor.cs:229-239`); the round is swapped only in `Commit`, after the step was checked and encoded. Out of order, repeated, from a viewer, from a replaced or foreign binding, from a seat not dealt, at any stage: dropped or refused, never thrown (READ through `OnRoomCommandAsync` / `OnReadyAsync` / `OnLeave` / `OnRejoin` / `OnConfirm` / `OnReserve`). The upkeep after a player's message IS on the fault path (`TableActor.cs:252-259`), but I found nothing a player controls that makes it throw. A game's exception in `Handle` fails that command (sender reads "busy", an Error with the type and no message, the clock untouched); in `Elapsed` or `Begin` it closes the table and voids the round. The difference follows the design. What the frame cannot promise alone: that no sequence of VALID moves leads a game to a state whose `Elapsed` throws - a player who found one could void rounds by letting the clock run; that is a check for the game layer's own fuzz (P6.5).

**The lanes.** The players' lane is 256 with 32 a player, counted while queued (READ `TableMailbox.cs`); the internal lane only gets what the table scheduled itself, one "detached" a binding, and the host's few. While a hold or a settlement is awaited nothing is handled; afterwards the internal lane first, then the players' in order. I went through each late message: a leave asked before the deal is refused with the client's own sentence after it (as section 5.12 wants); a "ready" from a removed seat finds no binding; a confirmation whose reservation lapsed is declined and its row handed over; a join back queued across the deal gets the game's view; a second START of the owner is dropped; a move queued across the settlement is dropped. An ask the asker gave up is never applied (`TryClaim`), and one the table claimed is always answered in the same turn (all four handlers are synchronous; a throw declines). The order of the lanes can put a "detached" or a clock before a player's frame that arrived first; that only happens when both wait, i.e. during an await or a stalled loop, and the 1 s margin of the turn covers the clock case.

**Clocks.** Deadline ids are unique for the host, and a table acts only on the id it holds for its stage; a rebind does not touch the round's clock; a new round and a result phase have new ids; closing clears both. Two due at once are two messages. One that fires during an awaited hold waits in the internal lane. "The clock broke" can only come from `ClockDue` throwing, which is an enqueue under a lock - a healthy table is not closed by it. The clock loop does not lose a wake-up (the queue is read again after the signal is consumed). The quiet: nothing the table tells a binding after its join snapshot bypasses `watch.Tell` - except the sealing frame (the author's open point C4).

**Seats, owner, ready.** Two reserves for the last place are serialized, and the second goes to the next table. A lapse and a confirmation that wait together: the lapse wins, the join reads "busy", the row is handed over. One player at two tables is stopped by the database's index alone (the fake re-implements it by hand; P6.2a must prove it). The owner leaving or dropping in each stage gives `200 t=2` (if it left) -> `203` -> `202` -> the replay, and never while a round is played or shown; with no socket anywhere the owner stays, or a new one is named silently and reads `C` in its own snapshot. A "ready" taken back with its socket gives the others one fresh 202 and the replay; the seat that came back gets one snapshot. Every dealt seat's page has read its own echo since its last 202 (F13): I found no path that clears a page's marks without replaying them. A start with nobody ready reads sentence g. Viewers get `202 gS:3` at the deal, the result, and a waiting snapshot with the marks at the end of the phase. Compared with C1-C18: C1/C2, C4 (the number), C6, C7, C13, C16, C18 are as ruled; C5 is not applied (declared); C15 fails in the windows of FC-4 and FC-9.

**Join back.** After a replacement the old socket can neither move (binding by reference) nor leave the seat (the leave is answered "left" and touches nothing while another socket holds the seat). The snapshot by stage is as section 5.11: waiting and showing give the plain waiting snapshot (never "resume" in a result phase); playing gives the game's view of that seat with the clock's remainder, or the plain "a round is on" for a seat that watches.

**The Glance.** One immutable record swapped with `Volatile.Write` - no torn read. A closing or retiring table is not matched (`TakesSeats`). "Free before the registry knows" is in the contract (`PlaceTaken`), except for FC-2.

**Stopping.** Cancellation is only observed at an await; every synchronous stretch (a whole `Commit`, the sealing of every seat) completes or does not start, so nothing is half-told and nothing is told twice. A closed table answers what waited and refuses what comes after. Stale deadlines of a closed table are dropped when they come due.

## What the core needs from the gateway (to write into P6.3a)

1. **`Seal` behind the quiet.** The table seals a seat without knowing whether its snapshot's quiet is over (a seat removed at the end of a result phase it has just joined back into; a table that closes right after a join). If the watch does not hold the sealing frame behind the quiet, the page is thrown out to the main lobby with no words (probe S8-b2). The author raised this (C4); the frozen comment of `Seal` does not say it.
2. **A watch whose join was not `Joined` must be dead** (`Tell` returns false), not merely dropped: the table may have bound it before failing (FC-6).
3. **A `Joined` that reaches a socket already gone must be reported with `Detached(binding)`** (or its watch must refuse): the table answered and the seat is bound to it.
4. `Tell` / `TellSnapshot` / `Seal` / `Cancel` must never throw: a throw inside `Deliver` leaves a step half-told and the round not swapped.

## Where the fakes are more forgiving than the contract

- **`RecordingWatch` has no capacity.** The contract's watch holds 64 frames and closes its socket when it falls behind; the fake takes everything unless a test sets `Refuses` by hand, and only one test does, before a turn. A watch that starts refusing in the middle of one narration is never played.
- **It has no quiet.** Frames told after `TellSnapshot` are recorded at once, and so is the sealing frame: no test can see a frame sent inside the quiet, or a leave frame that overtakes it.
- **It checks no recipient.** It records the binding each frame named; five assertions in the whole suite read that list. It never has a socket whose player changed.
- **`Seal` on a refusing watch still records the last frame**; the contract's dead watch takes nothing.
- **A watch of a failed join is simply forgotten by the test**, not dead: what the table tells it afterwards is not looked at (FC-6).
- **The gateway half of every race is perfect.** `DetachAsync` always kills the watch first and delivers "detached" at once; every `Joined` is adopted; no socket dies while its ask waits.
- **`RecordingWrites` writes in the same call**; the order and the delay of the registry writer do not exist in any test (FC-2).
- **`FakeTableStore`** answers at once and on the caller's thread; its "one table per account" and "one player per place" are hand-written checks.
- **Turns are taken by hand.** Outside `TableRoomsTests` every table is drained on the test's thread and the clock is fired by the test: the mailbox, the clock loop and the askers never truly run against each other there.
