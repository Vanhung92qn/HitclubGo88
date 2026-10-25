# rw1 — review of P6.3a, the gateway for card rooms

Reviewed: worktree `C:\SourceCode-w`, branch `p6/gateway`, tip `6a55e04` (diff `27d64d4...6a55e04`). One round, read-only.
Probes: scratch worktree `C:\SourceCode-rv2` (detached at `6a55e04`, left in place), one untracked file
`backend/tests/Platform.GameHost.Tests/Rooms/ReviewProbeTests.cs` — 5 probes, all green, each asserting the behaviour
described below. Only that class was run. Nothing committed anywhere.

## Count

| CRITICAL | HIGH | MEDIUM | LOW |
|---|---|---|---|
| 0 | 0 | 2 | 12 |

No way found to show a hidden card, to act at another player's seat, or to change a byte, a close code or a timing of
login, the mini-game zone or Tài Xỉu on a host that registers no `RoomServices`. Both MEDIUM findings are conditions on
REGISTERING `RoomServices` on a host players reach, not defects of what a host does today.

---

## M1 — one seat can have another seat's socket closed at will; nothing budgets a room frame in this step — CONFIRMED

**Where.** `Realtime/SocketSession.Rooms.cs:255-267` (a listed `[5]` goes to its table unbudgeted — the remark says so),
`Realtime/SeatWatch.cs:60, 173, 197-201` (64 frames, the 65th kills the watch and closes its socket),
`Tables/TablePolicy.cs:29` (600 ms of quiet after a join's snapshot), `Tables/TableActor.Round.cs:120-125` (at a waiting
table every "ready" of a seat that is not the owner is told to ALL seats, repeated or not),
`Realtime/SocketConnection.cs:58-60` (40 frames at once, then 10 a second, per SOCKET).

**The case (table of two, waiting).** V, the owner, joins back (a reload, a reconnect in place): snapshot, then its quiet.
G, the guest, sends 36 × `[5,"Simms",rid,{cmd:5}]` on its bound socket, then `[3,"Simms",rid,""]` on a second socket of
its own that is logged in (its own seat taken over, a fresh frame budget) and 34 more. Every echo is held in V's watch
until V's quiet ends; the 65th closes V: 1012 "seat behind". V reconnects, joins back — and is in its quiet again. With
the 16 sockets a login may hold (10 frames a second each, sustained) G fills any 600 ms window, and at a newcomer's
FIRST sit-down G is told the instant the quiet begins (`200 t=1`).
Probes: `One_seat_with_two_sockets_closes_the_other_seats_socket_at_a_table_of_two`;
`Two_seats_close_a_third_seats_socket_with_ready_echoes_told_into_the_quiet_of_its_snapshot` (two seats, one socket
each, 33 frames each — inside their frame budgets; both senders stay open).

**What the player sees.** Thrown off a waiting table over and over; never dealt in. No card, no money: only the Waiting
stage echoes a "ready" to all (in play a dealt seat's "ready" is dropped, a refused move is told to its sender alone).

**Same root, INFERRED.**
- `[3]` has no budget either (`SocketSession.Rooms.cs:150-202`), and a pool join is 1–4 statements
  (`Tables/TableRooms.cs:165-170, 196, 248`) the gateway does not put behind its database door: one login = 16 sockets,
  one statement in flight each, 10 joins a second each — against a pool that has 8 connections to spare and that Tài
  Xỉu's bet writer shares (design §2.2).
- Until `IsSeatedAt` is used, the moves of the tab in use (the socket that was replaced) vanish without a word.

**Smallest fix I would accept.** No code in this step. A written gate: **P6.3b — the per-player budgets of `[3]` and
`[5]`, and the two-tab rule — lands before `RoomServices` is registered on any host players reach** (P6.L on a rig is
fine). With the budgets as declared (`Tables/TableCommands.cs:15`: ready 3 then 1 a second, per player) the worst case
is about a dozen frames a quiet. Optional, in the core: a "ready" from a seat already marked and told goes to its sender
only.

On the question as asked: the **1008** close cannot be forced on another player — a work queue takes at most ONE turn a
watch from the table side, everything else in it is its own page's. The **1012** close can, as above.

---

## M2 — doubt (b): every lobby LogIn on a host with tables pays a statement and a permit of its own — INFERRED

**Where.** `Realtime/SocketSession.cs:539-547`, `Realtime/SocketSession.Rooms.cs:434-450`.

**What changes.** On a host with tables the standing read replaces the LogIn's share of the COALESCED balance read —
for every lobby login, card player or not. The balances' reader holds 4 permits at the most however many ask, and in a
herd sends 0.14–0.18 statements an ask (`Realtime/BalanceReader.cs:16-26`); the standing read is 1.0 statement a login
and may hold every permit of the door's common share at once. At a colour switch the door therefore sees about 2
passes a lobby login where it sees about 1.15 today, and the 4-lane cap that keeps admission and authentication served
is gone for this read. That is the shape V16 run 1 measured (design §2.4, lines 299-301: one more read a login, 24 / 24
at 200 logins a second) and §5.8 (lines 1303-1305) rules out. "No permit more" was written when the balance read WAS one
permit a login; perf 2 / 3 moved the baseline. The author's test (`Rooms/RoomLogInTests.cs:27`) compares ONE login,
where both hosts make two passes; it says nothing of a herd.

**Second effect.** The lobby's login now depends on the card store. A standing that cannot be read (card tables slow, a
DDL queued in front of them) keeps every lobby LogIn of that host in its retry loop — pings answered, no `[1,true]`, up
to ten minutes, then 1013 — whoever the player is. Tài Xỉu's own zone logs in as before; it meets this only at the
shared door.

**What bounds it.** One permit, 5 s at the most (the wait included), one a socket at a time; a failure takes the retry
path the balance read took. No correctness issue; a garbage row ended under the same permit and budget is fine (a budget
that runs out in the middle is read again at the next attempt).

**Smallest fix I would accept.** None now — no host registers `RoomServices`. Before one that serves players does:
either a batch read in seam 1 behind a `CoalescingReader` (the `BalanceReader` pattern; the seam is frozen, so the
lead's call), or the colour-switch herd measured WITH `RoomServices` registered, and the number accepted in writing.

---

## The author's three doubts

**(a) a table's turn competes for the 16 places — holds, no change asked.** A watch has one turn in the queue at the
most (`SeatWatch.cs:204-213`); the other server-side items are one each (balances `LobbyDirectory.cs:176-212`, ticker
`SocketSession.cs:237-250`, a kick); frames that may be dropped stop at 8 (`SocketSession.cs:92`). A queue is full when
the table tells only if the page itself has a dozen Ordered frames waiting — and then its own next Ordered frame closes
it (1008) anyway. I found no way for another player to fill it. 1012, reconnect, snapshot is the designed outcome.

**(b)** is M2.

**(c) the lobby path serves room frames — LOW today; decide it in P6.3b.** `SocketSession.Rooms.cs:381-386`: on the
lobby's path `_tablesServed = true` and no door is asked. So "nothing for a socket before its slot is swept" exists on
slot paths only: through `/ws/cardgame` a LogIn runs the garbage rule and a `[3]` reaches `ITableRooms` whatever state
the host's OWN slot is in. Whether that bites is P6.6's wiring (`TableDirectory` "exists once swept", but `RoomServices`
is fixed when `SocketServices` is built). CONFIRMED sub-fact (probe
`A_lobby_login_on_a_host_whose_slot_was_claimed_anew_ends_the_open_seat_row_of_the_newer_epoch`):
`TableRooms.LastRoomAsync` through `TableDirectory.HeldAs` (`Tables/TableDirectory.cs:99`) ends an open row of ANY
other epoch of the host's own slot number — an older one (the sweep's work) or a newer one (the host was replaced).
The real client never sends `[3]` on the lobby path (`ri.sid` and `lr.sid` always name a `servers[]` slot, §4.4).
No hidden-card or wrong-seat consequence. Smallest fix: when P6.3b maps the slot paths, the lobby path keeps the
standing read (`lr`, notices) and takes no seat (a pool: "busy" with words; a table's own id: 1012), the tests move to
slot paths; and one guard in the core — a row of the own slot whose epoch is not the host's is not this host's to end.

---

## LOW (one line each, not developed)

1. Core, CONFIRMED by the probe above: `LastRoomAsync` / `JoinPoolAsync` end an open row of the own slot at ANOTHER epoch (`TableRooms.cs:52-62, 170`; `TableDirectory.cs:99`) — a host that was replaced would end a live row; needs two processes of one slot, which compose does not give.
2. The one thing that moves on a host WITHOUT tables: meter tags — request types 3 / 4 / 5 count as `join` / `leave` / `room` and response types 3 / 4 as `join` / `leave` instead of `other` (`RealtimeMetrics.cs:226-247`).
3. `MarkShownAsync` (`SocketSession.Rooms.cs:456-467`, called at `SocketSession.cs:570-574`) catches only its own time-out: anything else the registry throws closes the socket 1011 AFTER its LogIn was answered, and the notices come again at the next login; its wait is inside the LogIn's turn and duration.
4. `SinceLastPing` counts from the socket's opening (`SocketConnection.cs:78`): a fresh socket whose LogIn took more than ~7 s with no ping loop running is "silent" until its first ping (5 s after `[1,true]`), and a "ready" sent in that window is dropped unechoed — the seam's own definition; only with a slow database.
5. A `[5]` classed under the binding a re-join on the SAME socket then replaces is dropped as "unbound" (`SocketSession.Rooms.cs:262`) — the window is the join's wait; the page gets a new snapshot behind it (the author's test pins this as intended).
6. A page's own `[4]` crossing a seal on the wire reads TWO leave frames (the sealed one already sent, then the answer, `SocketSession.Rooms.cs:236-241`) and is thrown to the main lobby without words; inherent to "always answered".
7. `LeaveRoomAsync` answers "left" without telling any table when `Tables` is null (`SocketSession.Rooms.cs:226-230`) — also for a socket still bound whose later LogIn was met with `ServeWithoutTables`; the seat stays and `lr` pulls the page back.
8. `Adopt` (`SocketSession.Rooms.cs:210-215`) keeps the old watch alive when a table hands back the SAME binding object with a new watch: frames through the old one would be counted "misdirected". The real table never does (a new binding at every `Bind`).
9. Every held LogIn is released within one 250 ms poll of the door opening (`SocketSession.Rooms.cs:402-410`), unspread: the herd M3 is to measure arrives at the database door in one beat.
10. A queue full of moves closes with 1008 "too many requests" (`SocketSession.Rooms.cs:102-103`), the other card closes with 1012; the client reconnects on any close today (`GameNetworkHandler.ts` onclose reads no code).
11. A LogIn without a signature on a slot's path is answered `[1,false,…]` before the door is asked (`SocketSession.cs:477-482`), and the mini-game zone logs in there without the door at all.
12. For P6.L / the core: the socket's stop token flows into the seat INSERT (`TableRooms.cs:248`) — the real store must answer `Seating.Unknown` on it, not throw, or `SeatMayExist` is never asked and the place reads "taken" until its player asks again; and a `TableAsk` already claimed is waited for without a bound (`TableMessages.cs:137-139`), so a socket's work loop outlives a table loop stopped mid-turn (host stop only).

---

## Tried and could not break

- **A frame to the wrong socket.** The check (`SocketSession.Rooms.cs:317-349`) is the last step: after it only
  `SocketConnection.Enqueue`, synchronous, whole or nothing, on this socket's own send queue. It requires the watch to
  be the socket's, the binding to be the same object, and the player to be the one logged in. Binding replaced with a
  frame held (same socket, twice, in mid-round — probe
  `A_join_back_on_the_same_socket_while_a_frame_is_held_for_the_binding_before_sends_nothing_of_it`, both codecs: no
  frame of the old binding, no "misdirected", the next move taken); a second join behind the first; a join refused or
  closed after the table bound and told (the watch is killed in the `finally`); logout, kick, another login, the same
  player under another login between `Tell` and the turn (`EndRoom` kills the watch on the work loop before `_lobby`
  changes; the check is a second barrier); two sockets of one player; a sealed or dead watch with frames queued; a
  re-login in the other codec (the codec is read at the send, both encodings exist). A frame that fails the check leaves
  a count without tags and a line with table, seat, player and a number — nothing of the frame; no exception.
- **A command to the wrong table or seat.** Routed by the binding OBJECT end to end (`Listed` on the read loop,
  `ReferenceEquals(BoundRoom(), room)` plus the player on the work loop, `TableAudience.SeatOf` by reference at the
  table). Another table's `rid`, a command of another game, before the join's answer, after `Left`, after the watch
  died, zone logged out or in as somebody else: all dropped, counted, no close, never at a game's rules. A leave and a
  join back act on `Session.PlayerId` alone.
- **Liveness.** Stamped at two places only, both in `SocketConnection.ReadFrame` (lines 326, 354), with the time taken
  right after the receive (line 262), before the pong is queued; behind the socket's frame budget only (over it the
  socket closes, nothing is dropped silently). No other frame moves it. A watch answers its socket's number from its
  creation, `MaxValue` once sealed, cancelled, killed or behind — before its socket has closed. A busy work queue cannot
  make a live page look silent.
- **The life of a binding.** `Detached` once a binding (`_room` is cleared first; the release runs after every loop
  ended), never for a watch that was not `Joined`; a `Joined` that reaches a socket already gone is adopted and told
  detached by the release; the snapshot's turn is queued behind the join's own work item, so `[3,true,…]` always goes
  first, and a turn the queue refuses closes the socket rather than lose it; a seal on a full watch keeps its last
  frame; each join has its own watch, so a second join neither shortens nor doubles a quiet. The wake of a quiet
  re-arms itself if its timer fires early.
- **A host with no `RoomServices`.** Types 3 / 4 / 5 fall to the old `default` (the `when _rooms is not null` guard);
  the LogIn takes the old balance read; `EndRoom` and the door return at once; DI gives `SocketServices` a null for the
  optional parameter. Nothing else moves but the tags of LOW 2.
- **The slot path.** `Serve`, `ServeWithoutTables`, `HoldLogIn`, `CloseForNow` and an unknown value each end where the
  design says; the door is asked before any read; a held LogIn keeps the login deadline off, its pings are the read
  loop's, a socket that ends during the hold ends the hold; no seat, no command and no `Detached`-less leave of a real
  seat go through a path served without tables (but see LOW 7).
