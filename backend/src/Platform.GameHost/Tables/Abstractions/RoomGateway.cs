using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tables;

// SEAM 3 of the card-table frame (docs/THIET-KE-P6.md §5.9, §5.4; frozen at P6.0c, REVISION 2 of 2026-10-10 by the lead's
// decision - ISeatWatch.SinceLastPing and SlotPathAnswer.HoldLogIn; and four sentences made exact; REVISION 3 of 2026-10-27,
// the p6-framework-2 pack - the booking of a table of a game that buys in, cmd 315 and 316: ITableRooms.BookAsync and
// Unbook, RoomBookRequest, RoomBooking; docs/THIET-KE-VI-BAN.md §8 K4): where the socket gateway
// (Platform.GameHost/Realtime) and the tables (Platform.GameHost/Tables) meet. The gateway implements ISeatWatch; the
// tables implement ITableRooms and ITableDoor. Neither side sees more of the other.
//
// The frame types this is about - 3 JoinRoom, 4 LeaveRoom, 5 RoomPlugin, zone "Simms" - are the ones the session's read
// loop ignores today (SocketSession.OnFrame, `default: Log.IgnoredType`). The work loop that exists stays what it is: ONE
// frame at a time, in order, per socket; a frame that may wait for the database or for a table waits THERE and nowhere
// else; whatever the server pushes to a socket is a work item of its own (as the balance push and Tài Xỉu's watch are).
//
//   read loop (never waits)   [3] and [4]: Ordered - queued, and a full queue closes the socket.
//                             [5]: looked up in the RoomCommandTable of the socket's binding; a command it does not list
//                             is queued as droppable and dropped in its turn on the work loop, where the reason can be
//                             told.
//   work loop                 [3] -> ITableRooms.JoinAsync, then [3, true, 0, table, ""] or [3, false, 0, 0, words] or a
//                             close; [4] -> LeaveAsync; [5] -> its player's budget (spent by step P6.3b), then Command;
//                             a SeatWatch's turn ->
//                             the RECIPIENT CHECK, then the send queue.
//
// THE RECIPIENT CHECK. Every frame a table tells a socket names the binding it is for. In the watch's turn, before a
// frame reaches the send queue, the work loop requires BOTH: that binding IS the socket's current binding (the same
// object), and its PlayerId is the player logged in to the socket's "Simms" zone now. Anything else - the zone logged
// out, or in as somebody else, the seat bound elsewhere - and the frame is dropped, counted (tables.private.misdirected)
// and logged as an Error: it is never normal. The table never sends past this check: it has no other way to a socket.
//
// Changing a signature of this file turns Platform.Architecture.Tests red (FrozenSeamsTests): it goes through the lead.

/// <summary>
/// ONE attachment of a socket to a seat. A new object at every accepted JoinRoom — compared by REFERENCE, never by value:
/// a message about an old binding of the same table, seat and player must not touch the new one. A socket has one binding
/// at most; a seat has one at most, and a newer one replaces it without a word to the socket replaced.
/// </summary>
internal sealed class RoomBinding(long tableId, int seat, long playerId)
{
    /// <summary>The table's own id: the <c>rid</c> every room frame of the socket must name.</summary>
    public long TableId { get; } = tableId;

    public int Seat { get; } = seat;

    /// <summary>The player the seat belongs to: the only player a frame told to this binding may reach.</summary>
    public long PlayerId { get; } = playerId;
}

/// <summary>
/// One frame, encoded ONCE in both codecs before any of it is told — so that telling cannot fail half-way through a
/// narration, and every recipient of a public frame gets the same bytes. Neither array is ever written again.
/// </summary>
/// <param name="Type">Index 0 of the frame (3, 4 or 5), for the meters.</param>
internal sealed record WireFrame(byte[] MessagePack, byte[] Json, long Type);

/// <summary>
/// The frames of ONE binding on their way to its socket: implemented by the gateway, created by the socket's work loop for
/// each JoinRoom it passes on, written by the table that accepts the join. At most 64 frames wait in it. It dies with its
/// binding, and what still waits in it dies too — a frame told to an old binding is never sent on a newer one.
/// </summary>
/// <remarks>
/// <para>Every member may be used from any thread, never waits and NEVER THROWS: a table tells a whole step's frames in
/// one go, and a throw in the middle would leave the step half told and its round not swapped. What cannot be done is
/// answered (<c>false</c>) or simply not done.</para>
/// <para><c>to</c> is the binding the table means: the gateway keeps it with the frame for the recipient check. A
/// table tells a watch nothing before it has accepted the join that brought it.</para>
/// <para>A WATCH WHOSE JOIN WAS NOT <see cref="RoomJoin.Joined"/> IS DEAD — <see cref="Tell"/> answers false from then on —
/// not merely forgotten: the table may have bound it before its join failed. And a <see cref="RoomJoin.Joined"/> that
/// reaches a socket already gone is reported with <see cref="ITableRooms.Detached"/> for its binding: the table
/// answered, and the seat is bound to it.</para>
/// </remarks>
internal interface ISeatWatch
{
    /// <summary>
    /// Queues <paramref name="frame"/> behind the frames told before it and asks the socket's work loop for a turn.
    /// </summary>
    /// <returns>
    /// False when the frame was NOT taken: the watch is dead (cancelled, sealed, its socket gone), or the seat fell behind —
    /// 64 frames waiting, or the socket's work queue refused the turn. A seat that fell behind is never left with a gap:
    /// the watch closes its socket (1012) by itself, and the client's reconnect brings a fresh snapshot.
    /// </returns>
    bool Tell(RoomBinding to, WireFrame frame);

    /// <summary>
    /// As <see cref="Tell"/>, for the snapshot that answers a JoinRoom: it goes out at once, and every frame told in the
    /// <paramref name="quiet"/> after it is held until that time has passed, then sent in order — the client drops what
    /// reaches it while it is still switching to the table's scene.
    /// </summary>
    bool TellSnapshot(RoomBinding to, WireFrame snapshot, TimeSpan quiet);

    /// <summary>
    /// The table takes the seat away, or closes: the frames already waiting are sent in order, then
    /// <paramref name="last"/>, then nothing ever again — and the socket has no binding from that moment. The gateway does
    /// not report this end back (<see cref="ITableRooms.Detached"/> is for ends the SOCKET caused).
    /// </summary>
    /// <remarks>
    /// <para><paramref name="last"/> is held by the quiet of a snapshot as any frame is (<see cref="TellSnapshot"/>): a table
    /// seals a seat without knowing whether its snapshot's quiet is over, and a leave frame that reaches a page still
    /// switching to the table's scene throws its player out to the main lobby with no words.</para>
    /// <para>A watch that already holds its 64 frames still takes <paramref name="last"/> — one frame over the limit, the
    /// last it ever takes — and sends it behind them. Only a dead watch takes nothing (its socket is closing or gone: the
    /// page reconnects and its cmd 100 carries no lr), and a turn the socket's work queue refuses closes the socket
    /// (1012) as for any frame: a seat taken away never leaves its page at a table that is gone without a word.</para>
    /// </remarks>
    void Seal(RoomBinding to, WireFrame last);

    /// <summary>
    /// The binding is over without a word: another socket took the seat, or the seat left. Nothing more is taken, and
    /// what waits is dropped. The socket is not told and not closed; a room frame it sends later finds it unbound.
    /// </summary>
    void Cancel();

    /// <summary>
    /// How long ago the binding's socket last proved a LIVE PAGE: its last PING (frame type 7) — or its opening, when it
    /// has sent none yet. <see cref="TimeSpan.MaxValue"/> once the watch is dead (cancelled, sealed, its socket gone).
    /// </summary>
    /// <remarks>
    /// A ping, not any frame: a hidden tab sends no ping, yet with "auto ready" on it still answers every snapshot with
    /// a "ready". A table deals to a seat — and lets its owner start — only while this is within its policy; a socket
    /// that is half open stays "bound" for tens of seconds and is silent from its first lost ping. Read-only; any
    /// thread; never waits.
    /// </remarks>
    TimeSpan SinceLastPing { get; }
}

/// <summary>A room command of a table's game as the socket's loops must treat it.</summary>
/// <param name="Queue">
/// <see cref="QueueClass.Ordered"/> for a move and for "ready": never dropped because the work queue is busy — a move
/// dropped is a turn and money lost; a queue full to its capacity closes the socket. <see cref="QueueClass.Droppable"/>
/// for chat and reports.
/// </param>
/// <param name="Budget">
/// Spent per PLAYER, over every socket it holds on the host. Over it the frame is dropped and counted, never answered and
/// never a close: it is a flood, not a move.
/// </param>
internal sealed record RoomCommand(long Command, QueueClass Queue, RequestBudget Budget);

/// <summary>
/// The room commands of ONE game: the frame's own — 5 ready, 102 chat, 106 report — and the game's
/// (<see cref="ITableGame.RoomCommands"/>). Built once a game by the tables, handed to a socket with its binding, and
/// read on the socket's read loop. A room frame is routed socket → binding → table → game → cmd, never by cmd alone.
/// </summary>
internal sealed record RoomCommandTable(int GameId, FrozenDictionary<long, RoomCommand> Commands);

/// <summary>A JoinRoom as the socket's work loop passes it on.</summary>
/// <param name="Session">The session logged in to the socket's "Simms" zone: the player, and the login a hold will check.</param>
/// <param name="RoomId">Index 2 of <c>[3, "Simms", rid, pwd]</c>: a pool number, or a table's own id.</param>
/// <param name="Watch">A new watch of this socket, for the binding this join may become.</param>
internal sealed record RoomJoinRequest(Session Session, long RoomId, ISeatWatch Watch);

/// <summary>What the gateway does with a JoinRoom.</summary>
internal abstract record RoomJoin
{
    /// <summary>
    /// The socket is bound: the gateway makes <paramref name="Binding"/> and the request's watch the socket's own,
    /// replacing what it had, and answers <c>[3, true, 0, Binding.TableId, ""]</c>. The snapshot (202) is already in the
    /// watch: it follows the answer, always.
    /// </summary>
    public sealed record Joined(RoomBinding Binding, RoomCommandTable Commands) : RoomJoin;

    /// <summary>
    /// <c>[3, false, 0, 0, Words]</c>. Only for a join that named a POOL, or a table the player BOOKED
    /// (<see cref="ITableRooms.BookAsync"/>): its page is at the table list, which shows the words. Any other join that named
    /// a table's own id is never refused — its page may be AT that table, where the answer is not read at all and a refusal
    /// leaves the table blank for good.
    /// </summary>
    public sealed record Refused(string Words) : RoomJoin;

    /// <summary>
    /// The socket is closed (1012) and nothing is answered: a join that named a table's own id and cannot be accepted —
    /// the seat could not be served in time, is no longer there, or the room is another table server's. The client
    /// reconnects, and its cmd 100 tells it where it stands.
    /// </summary>
    public sealed record Close : RoomJoin;
}

/// <summary>
/// A BOOK_ROOM, <c>[6,"Simms","channelPlugin",{cmd:315,rid}]</c>, as the zone's handler passes it on: sent by a page of a
/// game that buys in, on the socket of the table server the room is at (AloneBookRoomView.ts:76-91; GamePlayManager.ts:
/// 44-92), from a row of its table list or from the <c>ri</c> of 307, 308 or 313 (TableViewController.ts:418-433).
/// </summary>
/// <param name="Session">The session logged in to the socket's "Simms" zone.</param>
/// <param name="RoomId"><c>rid</c>: a table's own id (a row of the table list), or a pool number (a <c>ri</c>; a row of a stake no table serves).</param>
internal sealed record RoomBookRequest(Session Session, long RoomId);

/// <summary>What the zone's handler answers a BOOK_ROOM with.</summary>
internal abstract record RoomBooking
{
    /// <summary>
    /// <c>{cmd:315, tfb, rid, b, MMBI, mMBI, sid, hpwd}</c>: a place is kept for the player at the ticket's table — its own
    /// id, whatever the request named — for at least <paramref name="For"/> (<c>tfb</c>, how long the page's popup
    /// stands), and the page's "VÀO BÀN" joins that id. A seat the player already has there is "booked" as it is: its join
    /// is a join back.
    /// </summary>
    public sealed record Booked(TableTicket Ticket, TimeSpan For) : RoomBooking;

    /// <summary><c>[5,{cmd:1, mgs: Words}]</c>: the page is at the table list, which shows them (TableViewController.ts:445).</summary>
    public sealed record Refused(string Words) : RoomBooking;
}

/// <summary>A LeaveRoom as the socket's work loop passes it on.</summary>
/// <param name="Binding">The socket's current binding, or null.</param>
/// <param name="RoomId">Index 2 of <c>[4, "Simms", rid]</c>.</param>
internal sealed record RoomLeaveRequest(Session Session, RoomBinding? Binding, long RoomId);

/// <summary>What the gateway does with a LeaveRoom. Always six elements, index 5 a string.</summary>
internal enum RoomLeave
{
    /// <summary>
    /// <c>[4, true, 0, 0, 0, ""]</c>: the page goes back to the table list. The seat is gone — or was never this socket's
    /// to give up (another socket of the player holds it: it is not touched).
    /// </summary>
    Left = 1,

    /// <summary>
    /// <c>[4, false, 0, 0, 0, "Bạn không thể rời phòng khi đang chơi"]</c>: the seat is dealt in to a round that is running.
    /// The client reconnects and resumes.
    /// </summary>
    RefusedWhilePlaying = 2,

    /// <summary>
    /// The socket is closed (1012): the table could not answer in time. Never another refusal — any other text with
    /// <c>false</c> makes the client leave a table at which it still has a seat.
    /// </summary>
    Close = 3,
}

/// <summary>How a socket that arrives on a table server's path is met — decided before any read of the database for it.</summary>
internal enum SlotPathAnswer
{
    /// <summary>The path is this host's slot and its door is open.</summary>
    Serve = 1,

    /// <summary>
    /// Closed at once (1012): ANOTHER slot that a process holds — the socket strayed here, or that slot is restarting, or
    /// died and is not fenced yet. This host can never answer for it; the client tries the same path again.
    /// </summary>
    CloseForNow = 2,

    /// <summary>
    /// Another slot that nobody holds and that is swept: the socket is served WITHOUT tables — its LogIn is answered and
    /// its cmd 100 carries no <c>lr</c> — so that a page still on that path finds its way back to the table list.
    /// </summary>
    ServeWithoutTables = 3,

    /// <summary>
    /// The socket is ACCEPTED and its LogIn WAITS: this host's own slot, still sweeping its earlier epochs — or another
    /// slot that nobody holds and that is not swept yet. This host will itself answer once the slot is swept: the door is
    /// asked again meanwhile, the socket's pings are answered (its page keeps the one socket and does not retry), and no
    /// read of the database is made for the LogIn before the answer changes. 20 s at most, then closed (1012).
    /// </summary>
    HoldLogIn = 4,
}

/// <summary>The table host's door, as the socket endpoint asks it when a socket opens on a slot's path.</summary>
internal interface ITableDoor
{
    /// <summary>Any thread; never waits and never reads the database: it answers from what the host knows.</summary>
    SlotPathAnswer AnswerFor(int slot);
}

/// <summary>
/// The tables of a host, as a socket's work loop reaches them. Implemented by the tables; a call for a table goes to that
/// table's actor, in the actor's own turn — the socket never touches a table's state.
/// </summary>
internal interface ITableRooms
{
    /// <summary>
    /// The room a player logging in to the "Simms" zone must be sent back to (<c>lr</c> of cmd 100), or null: only a
    /// seat whose join back is certain to be accepted or ended cleanly — the table's slot holds it and is ready. A seat
    /// row at a table of THIS host that no memory holds (nor reserves) is garbage: it is ended here, in this call, and the
    /// answer is null.
    /// </summary>
    /// <remarks>Work loop, inside the LogIn's turn. May wait for the database (ending a row), within the turn's budget.</remarks>
    ValueTask<TableLastRoom?> LastRoomAsync(PlayerStanding standing, CancellationToken cancellationToken);

    /// <summary>
    /// A JoinRoom: a pool number is matched into a table and a seat taken (reserved by the table, written to the registry,
    /// confirmed) or refused with words; a table's own id is a join BACK, accepted only for a player whose seat is in
    /// memory, with no check of its balance — and otherwise answered by closing the socket, never by a refusal.
    /// </summary>
    /// <remarks>
    /// Work loop; the socket waits for the answer. It comes within 5 s whatever the table is doing — a table waiting for
    /// its hold or its settlement lets the join wait, never the round. A watch of a join that is not
    /// <see cref="RoomJoin.Joined"/> is discarded DEAD (<see cref="ISeatWatch"/>): it may have been bound, and told a frame,
    /// before its join failed.
    /// </remarks>
    ValueTask<RoomJoin> JoinAsync(RoomJoinRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// A BOOK_ROOM: a place is reserved for the player — at the table named, or at a table of the pool named, found or
    /// opened as a join into a pool finds one — and KEPT for the booking's time, so that the page's JoinRoom of that
    /// table's own id takes it (<see cref="JoinAsync"/>); or refused with words. A player has one booking at most: a new
    /// one gives the earlier place back. A pool only for a game whose rules buy in (<see cref="TableRules.BuyIn"/>); a
    /// table's own id at any game — the page of a game that holds per round never books, its bots book the very table
    /// they are sent to (docs/THIET-KE-BOT-GAME-BAI.md §4.7).
    /// </summary>
    /// <remarks>
    /// Work loop; the socket waits, 5 s at most for each table it asks. Nothing here decides money: the join reads the
    /// player again, and the buy-in that follows (699) is the store's, under its lock.
    /// </remarks>
    ValueTask<RoomBooking> BookAsync(RoomBookRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// A CANCEL_BOOKING_ROOM, <c>{cmd:316, rid}</c> (AloneBookRoomView.ts:141-146): the place the player booked at that
    /// table is given back. Never answered; a booking that is not there is nothing.
    /// </summary>
    /// <remarks>Work loop; never waits.</remarks>
    void Unbook(long playerId, long roomId);

    /// <summary>A LeaveRoom, from a bound socket or not: decided by the seat's game (it may refuse in mid-round).</summary>
    /// <remarks>Work loop; the socket waits, 5 s at most. On <see cref="RoomLeave.Left"/> the socket's binding is over.</remarks>
    ValueTask<RoomLeave> LeaveAsync(RoomLeaveRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// A room command of a BOUND socket that named its binding's table, within its player's budget: handed to the table
    /// and forgotten. The answer, if any, comes through the binding's watch. A table whose lane for players is full
    /// drops it and counts it; a binding that is no longer the seat's is ignored.
    /// </summary>
    /// <remarks>Work loop; never waits. <paramref name="body"/> is the client's object as it came.</remarks>
    void Command(RoomBinding binding, long command, JsonObject body);

    /// <summary>
    /// Whether the player has a seat at that table on this host. For a room frame from a socket that is NOT bound: when
    /// the player does, the gateway closes that socket (1012) — its page reconnects, is sent back and takes the seat over
    /// — instead of letting the move it sent vanish; when not, the frame is dropped and counted.
    /// </summary>
    /// <remarks>Any thread; never waits.</remarks>
    bool IsSeatedAt(long playerId, long tableId);

    /// <summary>
    /// The SOCKET ended a binding: it closed, its "Simms" zone logged out, was kicked, or logged in as another player.
    /// The gateway has already killed the binding's watch, in the same turn. The seat stays; its readiness is lost.
    /// </summary>
    /// <remarks>Work loop, or the socket's release. Never waits and never fails: it goes to the table's inner lane, which has no limit.</remarks>
    void Detached(RoomBinding binding);
}
