using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.House;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;
using static Platform.GameHost.Realtime.SocketConnection;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

// The card tables at the socket (seam 3, Tables/Abstractions/RoomGateway.cs; docs/THIET-KE-P6.md §5.4, §5.8, §5.9, §5.12;
// docs/HOP-DONG-TIEN-LEN.md §3): frame types 3 JoinRoom, 4 LeaveRoom and 5 RoomPlugin of zone "Simms"; the socket's
// binding to a seat and the watch its table tells through; the recipient check; where a socket on a table server's path
// is met; and what a LogIn of the card-game zone reads of its player's standing with the tables.
//
// A room frame is routed socket -> binding -> table -> game -> cmd, never by cmd alone: a room frame carries no game id and
// command numbers collide across games (CLAUDE.md §8). The socket never touches a table's state: every call goes to
// ITableRooms, and what a table says comes back through the binding's SeatWatch, in turns of this work loop.
internal sealed partial class SocketSession : ISeatSocket
{
    /// <summary>
    /// How long the LogIn of a socket on a table server's path is HELD while that slot is not swept
    /// (<see cref="SlotPathAnswer.HoldLogIn"/>): then the socket closes (1012) and its page tries the same path again
    /// some 10 s later (docs/THIET-KE-P6.md §5.9; the lead, 2026-10-10, after probe S7). Its pings are answered
    /// meanwhile, so the page keeps the ONE socket; and no read of the database is made for it before the slot is swept —
    /// nobody is told "no seat" before their money is back and their notice written.
    /// </summary>
    public static readonly TimeSpan SlotHold = TimeSpan.FromSeconds(20);

    /// <summary>How often a held LogIn asks the door again.</summary>
    public static readonly TimeSpan SlotHoldPoll = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Notices shown at ONE lobby LogIn at the most, the oldest first; the rest come at the next. A LogIn's answer goes out
    /// whole or not at all, and one that does not fit the send queue would close its socket at every login.
    /// </summary>
    public const int NoticesPerLogIn = 16;

    /// <summary>
    /// A PLAYER's JoinRoom frames that reach the tables, over every socket it holds on the host: 4 at once, then one a
    /// second. A page sends one when it sits down and one at each reconnect — two when it sends its join twice
    /// (docs/THIET-KE-P6.md §5.9) — and each is work of a table and, for a pool, statements of the seat registry that do
    /// not pass this gateway's database door. Over it a pool reads "busy" and a table's own id closes the socket: the
    /// join back of a page whose socket was just closed for it finds the budget earned again.
    /// </summary>
    public static readonly RequestBudget JoinBudget = new("table.join", Burst: 4, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>
    /// A PLAYER's LeaveRoom frames that reach the tables, over every socket it holds on the host: 4 at once, then one a
    /// second. Over it the socket is closed — never a refusal: any refusal but the client's own sentence makes its page
    /// leave a seat it still has (docs/HOP-DONG-TIEN-LEN.md §3.2).
    /// </summary>
    public static readonly RequestBudget LeaveBudget = new("table.leave", Burst: 4, TimeSpan.FromSeconds(1), PerPlayer: true);

    // Work of the server's own (as the kick and the lobby's pushes): a seat watch's turn.
    private const long SeatTurn = -5;

    // A path of house rooms only reaches no card table (docs/HOP-DONG-PHONG-NHA.md §4): not even on a host that holds some.
    private readonly RoomServices? _rooms = housePath is null ? services.Rooms : null;

    // The socket's binding to a seat, with the watch and the commands of its table's game: the work loop writes it (the
    // release clears it, once every loop has ended), the read loop reads it to class a room command. One at the most.
    private volatile Room? _room;

    // Work loop only, set by the socket's last LogIn of its card-game zone (AtTheDoorAsync). A SEAT is taken, kept and
    // played through a table server's path alone, while that slot's door says "serve": it is where a page opens its socket
    // to sit down (docs/THIET-KE-P6.md §4.4), and where "nothing before the slot is swept" holds. The lobby's path reads
    // where its player stands — the room to go back to, the notices — and takes no seat.
    private bool _seatsServed;
    private bool _standingRead;

    // The JoinRoom frames of this socket that wait their turn in the work queue, and the room the last one read names:
    // the read loop counts one in, the work loop counts it out as it takes it. A room command that finds its socket
    // unbound while a join for its room is still on its way was sent ahead of that join's snapshot.
    private int _joinsWaiting;
    private long _lastJoinRead;

    /// <summary>The host's tables, when a seat may be taken and played through this socket.</summary>
    private RoomServices? Tables => _seatsServed ? _rooms : null;

    /// <summary>The host's tables, when a LogIn of this socket's card-game zone reads where its player stands with them.</summary>
    private RoomServices? Standings => _standingRead ? _rooms : null;

    TimeSpan ISeatSocket.SinceLastPing => _connection.SinceLastPing;

    CancellationToken ISeatSocket.Stopping => _stopping;

    bool ISeatSocket.TryQueueTurn(SeatWatch watch) => _work.Writer.TryWrite(new Work(SeatTurn, "", NoFrame, default, null, -1, Seat: watch));

    void ISeatSocket.CloseBehind() => _closeRequest.TrySetResult(Closing.SeatBehind);

    /// <summary>
    /// A room frame as it arrives, on the read loop. JoinRoom and LeaveRoom are <see cref="QueueClass.Ordered"/>: they
    /// wait their turn, and a queue full to its capacity closes the socket. A room command is looked up in the commands
    /// of the game of the socket's binding — the binding it has NOW, naming the room the frame names — and waits as that
    /// command says; one that cannot be classed (no binding, another room, no such command of that game, not a room
    /// command at all) may be dropped, and is told in its turn why.
    /// </summary>
    private Closing? OnRoomFrame(long type, string zone, JsonArray items, WebSocketMessageType codec)
    {
        Room? room = null;
        RoomCommand? command = null;
        HouseRoom? house = null;
        HouseRoomCommand? houseCommand = null;
        if (type == TableWire.RoomPluginRequest)
        {
            if (_room is { } bound && Listed(bound, items, out command))
            {
                room = bound;
            }
            else if (_house is { } inHouse && ListedInHouse(inHouse, items, out houseCommand))
            {
                house = inHouse;
            }
        }
        else if (type == TableWire.LeaveRoomRequest)
        {
            // Its game's leave, whatever rid it names, though the binding may be over by its turn (SocketSession.Houses.cs).
            house = _house;
        }

        var ordered = type != TableWire.RoomPluginRequest || command?.Queue == QueueClass.Ordered || houseCommand?.Queue == QueueClass.Ordered;
        if (!ordered && _work.Reader.Count >= ZoneRequestsQueued)
        {
            _metrics.RoomCommand(RoomCommandOutcome.Shed);
            return null;
        }

        var join = type == TableWire.JoinRoomRequest;
        if (join)
        {
            // Before the write: once queued, the work loop may take it at once and count it out.
            TryReadRoomId(items, out var joined);
            Volatile.Write(ref _lastJoinRead, joined);
            Interlocked.Increment(ref _joinsWaiting);
        }

        if (_work.Writer.TryWrite(
            new Work(type, zone, items, codec, null, -1, ReadAt: time.GetTimestamp(), Room: room, RoomCommand: command, House: house, HouseCommand: houseCommand)))
        {
            return null;
        }

        if (join)
        {
            Interlocked.Decrement(ref _joinsWaiting);
        }

        if (!ordered)
        {
            _metrics.RoomCommand(RoomCommandOutcome.Shed);
            return null;
        }

        // Full (or completed: the socket is closing). A move is never dropped because the queue is busy: the socket goes,
        // and its page comes back to a snapshot.
        Log.OverBudget(logger, "queued frames");
        return Closing.TooManyRequests;
    }

    /// <summary>
    /// Whether <paramref name="items"/> is a command of the game of <paramref name="room"/>, sent to that room through a
    /// binding that still lives: <c>[5, "Simms", rid, {cmd, …}]</c> (GamePlayManager.ts:333).
    /// </summary>
    private static bool Listed(Room room, JsonArray items, out RoomCommand? command)
    {
        command = null;
        return room.Watch.IsLive
            && TryReadRoomCommand(items, out var roomId, out var number)
            && roomId == room.Binding.TableId
            && room.Commands.Commands.TryGetValue(number, out command);
    }

    private static bool TryReadRoomCommand(JsonArray items, out long roomId, out long command)
    {
        command = 0;
        return TryReadRoomId(items, out roomId) && items.Count > 3 && items[3] is JsonObject body && FrameValues.TryInteger(body["cmd"], out command);
    }

    private static bool TryReadRoomId(JsonArray items, out long roomId)
    {
        roomId = 0;
        return items.Count > 2 && FrameValues.TryInteger(items[2], out roomId) && roomId > 0;
    }

    /// <summary>
    /// The socket's binding while its watch lives: what a room frame of the socket is taken for. A binding its table has
    /// ended — cancelled, or sealed — binds the socket to nothing from that moment, though a sealed watch still sends
    /// what it held.
    /// </summary>
    private Room? BoundRoom() => _room is { Watch.IsLive: true } room ? room : null;

    /// <summary>
    /// <c>[3, "Simms", rid, pwd]</c> in its turn (docs/THIET-KE-P6.md §5.9; docs/HOP-DONG-TIEN-LEN.md §3.1). ALWAYS
    /// answered, and in one of three ways: <c>[3, true, 0, table, ""]</c>, with the snapshot the table told meanwhile
    /// right behind it; <c>[3, false, 0, 0, words]</c>; or the socket closed (1012).
    /// </summary>
    /// <remarks>
    /// A refusal with words is for a join that named a POOL alone — its page is at the table list, which shows them. A
    /// join that named a table's own id is accepted or its socket is closed, whatever stands in its way (no login, no
    /// tables on this path, a table that did not answer): its page may be AT that table, where the answer is not read at
    /// all and a refusal leaves the table blank for good (BaseFullScreenGameView.ts:158-160); closed, it reconnects and
    /// its cmd 100 tells it where it stands.
    /// </remarks>
    private async Task<Closing?> JoinRoomAsync(Work work, CancellationToken cancellationToken)
    {
        // In its turn: no longer on its way.
        Interlocked.Decrement(ref _joinsWaiting);
        var codec = work.Codec;
        if (!TryReadRoomId(work.Items, out var roomId))
        {
            // Not a room the client could name: no page waits at a table for it.
            return _connection.Reply(codec, TableFrames.JoinRefused(TableWords.Busy));
        }

        var pool = roomId >= TableWire.FirstPoolNumber;
        if (_lobby is not { } session)
        {
            return pool ? _connection.Reply(codec, TableFrames.JoinRefused(IdentityMessages.SessionEnded)) : Closing.JoinUnserved;
        }

        if (Tables is not { } tables)
        {
            // The lobby's path, or a table server's whose slot is gone: no seat is ever taken through it. The table
            // list's page reads "busy" and goes back to the lobby's socket (TableViewController.ts:496-507).
            return pool ? _connection.Reply(codec, TableFrames.JoinRefused(TableWords.Busy)) : Closing.JoinUnserved;
        }

        if (!_playerBudgets.TryTake(JoinBudget, session.PlayerId))
        {
            // Its PLAYER's budget, whichever socket of the player the frame came on: a flood never reaches a table.
            Log.RoomFrameOverBudget(logger, "JoinRoom", roomId);
            return pool ? _connection.Reply(codec, TableFrames.JoinRefused(TableWords.Busy)) : Closing.JoinUnserved;
        }

        // One binding at the most (docs/HOP-DONG-PHONG-NHA.md §3): a house room the socket is bound to goes first, through its
        // game's leave — refused while its player plays, and this join is answered as a join that cannot be served.
        if (_house is { } house)
        {
            if (await house.Game.LeaveAsync(house.Binding, cancellationToken) != HouseLeave.Left)
            {
                return pool ? _connection.Reply(codec, TableFrames.JoinRefused(TableWire.CannotLeaveWhilePlaying)) : Closing.JoinUnserved;
            }

            EndHouse();
        }

        // A new watch for the binding this join may become. The table that accepts the join binds it and tells it the
        // snapshot BEFORE this call returns: its turn waits in the work queue, behind this frame's answer.
        var watch = new SeatWatch(this, time);
        RoomJoin? join = null;
        try
        {
            join = await tables.Rooms.JoinAsync(new RoomJoinRequest(session, roomId, watch), cancellationToken);
        }
        finally
        {
            if (join is not RoomJoin.Joined)
            {
                // A watch whose join was not "joined" is DEAD, not merely forgotten: its table may have bound it, and told
                // it a frame, before the join failed.
                watch.Kill();
            }
        }

        switch (join)
        {
            case RoomJoin.Joined joined:
                // The socket's own from now, in place of what it had — also when the socket is ending under this very
                // answer: its release then tells the table, which answered and holds the seat bound to it.
                Adopt(joined, watch);
                var answered = _connection.Reply(codec, TableFrames.JoinAccepted(joined.Binding.TableId));
                if (answered is null)
                {
                    BuyAtJoin(work.Items, joined.Binding, tables);
                }

                return answered;
            case RoomJoin.Refused when pool && !_dialect.FollowsServerId && !tables.TakesNewSeats():
                // A pool on a host that takes no new seat — its slot retires, or is fenced: a client that joins on the socket
                // it has cannot be sent to the slot that takes them. Closed, it reconnects to the host that does
                // (docs/cong/go88/THIET-KE-BAN-CHOI.md §2, D1).
                Log.NoNewSeatHere(logger, slot ?? 0);
                return Closing.SeatElsewhere;
            case RoomJoin.Refused refused when pool:
                return _connection.Reply(codec, TableFrames.JoinRefused(refused.Words));
            default:
                return Closing.JoinUnserved;
        }
    }

    /// <summary>
    /// The chips a JoinRoom carried — <c>[3, zone, rid, pwd, null, {m}]</c> on a wire whose client buys with its join
    /// (<see cref="Dialects.ISocketDialect.BuysInAtJoin"/>; docs/cong/go88/THIET-KE-BAN-CHOI.md §8, B2b) — handed to the table of the
    /// binding the join just made, as the client's own 699 would be: within the player's budget of a 699, its <c>m</c> as it came. The
    /// table judges it, as it judges a 699 (<see cref="TableCommands.BuyInAtJoin"/>). Behind the join's answer and the snapshot the table
    /// told before it answered: the page reads <c>[3, true, …]</c>, 202 with no chips, then 699. Sunwin's wire reads nothing past
    /// the password.
    /// </summary>
    private void BuyAtJoin(JsonArray items, RoomBinding binding, RoomServices tables)
    {
        if (!_dialect.BuysInAtJoin || items.Count < 6 || items[5] is not JsonObject asked)
        {
            return;
        }

        if (!_playerBudgets.TryTake(TableCommands.BuyInBudget, binding.PlayerId))
        {
            _metrics.RoomCommand(RoomCommandOutcome.OverBudget);
            Log.RoomFrameOverBudget(logger, "JoinRoom's buy-in", binding.TableId);
            return;
        }

        tables.Rooms.Command(binding, TableCommands.BuyInAtJoin, new JsonObject { ["cmd"] = TableWire.BuyIn, ["m"] = asked["m"]?.DeepClone() });
        _metrics.RoomCommand(RoomCommandOutcome.BoughtAtJoin);
    }

    /// <summary>
    /// The binding of an accepted join becomes the socket's, replacing what it had: the watch of the binding before dies
    /// with what it still held — a leave frame of the OLD seat must never follow the snapshot of the new one.
    /// </summary>
    private void Adopt(RoomJoin.Joined joined, SeatWatch watch)
    {
        if (!ReferenceEquals(_room?.Binding, joined.Binding))
        {
            EndRoom();
        }

        _room = new Room(joined.Binding, watch, joined.Commands);
    }

    /// <summary>
    /// <c>[4, "Simms", rid]</c> in its turn (docs/THIET-KE-P6.md §5.12; docs/HOP-DONG-TIEN-LEN.md §3.2). ALWAYS answered:
    /// <c>[4, true, 0, 0, 0, ""]</c>, the refusal in mid-round with the one sentence the client knows, or the socket
    /// closed (1012). Six elements, index 5 a string, whichever it is.
    /// </summary>
    private async Task<Closing?> LeaveRoomAsync(Work work, CancellationToken cancellationToken)
    {
        var codec = work.Codec;
        if (_lobby is not { } session || Tables is not { } tables)
        {
            // Nothing to leave: the page goes back to the table list.
            return _connection.Reply(codec, TableFrames.LeaveAccepted());
        }

        TryReadRoomId(work.Items, out var roomId);
        if (!_playerBudgets.TryTake(LeaveBudget, session.PlayerId))
        {
            // Never a refusal: any but the client's own sentence makes its page leave a seat it still has.
            Log.RoomFrameOverBudget(logger, "LeaveRoom", roomId);
            return Closing.LeaveUnserved;
        }

        var room = BoundRoom();
        switch (await tables.Rooms.LeaveAsync(new RoomLeaveRequest(session, room?.Binding, roomId), cancellationToken))
        {
            case RoomLeave.Left:
                // The socket's binding is over. What its watch still held goes with it — a sealed one's leave frame
                // above all: the page reads ONE leave frame, this answer; a second one would find it at the table list
                // and throw it out to the main lobby (GamePlayManager.ts:709-719).
                EndRoom();
                return _connection.Reply(codec, TableFrames.LeaveAccepted());
            case RoomLeave.RefusedWhilePlaying:
                return _connection.Reply(codec, TableFrames.LeaveRefusedWhilePlaying());
            default:
                return Closing.LeaveUnserved;
        }
    }

    /// <summary>
    /// <c>[5, "Simms", rid, {cmd, …}]</c> in its turn: handed to the table of the socket's binding when that binding is
    /// still the one the frame was read under, its player the one logged in, and the command within that PLAYER's budget
    /// (<see cref="RoomCommand.Budget"/>) — and forgotten: what it causes comes through the binding's watch. Anything
    /// else is dropped, counted and told in one debug line; it never ends a socket and never reaches a game's rules.
    /// </summary>
    /// <remarks>
    /// <para>The budget is spent here, just before the table: per player over every socket the player holds on the host
    /// (<see cref="PlayerBudgets"/>), whatever the budget's own flag says — a seat taken over on another socket earns
    /// nothing. Without it one seat's "ready", echoed to the whole table, filled the watch of a seat still in the quiet
    /// of its snapshot and had THAT seat's socket closed, at will (review rw1, M1).</para>
    /// <para>THE TWO-TAB RULE (docs/THIET-KE-P6.md §5.9, check V34). One command DOES close its socket (1012): one that
    /// comes on a socket bound to no seat, from the player who holds a seat at the room it names
    /// (<see cref="ITableRooms.IsSeatedAt"/>, asked HERE, when the command is handled — a seat taken away or left a moment
    /// ago must not close anything). Another tab of the player took the seat over, silently; dropped, the move the player
    /// made in this tab would be lost and the turn with it — closed, the page reconnects, is sent back by <c>lr</c> and
    /// takes the seat over. It happens only when the player presses something, so two tabs never take the seat from each
    /// other on their own.</para>
    /// </remarks>
    private Closing? RoomCommandInTurn(Work work)
    {
        TryReadRoomCommand(work.Items, out var roomId, out var number);
        string dropped;
        if (work.Room is { } room
            && work.RoomCommand is { } command
            && ReferenceEquals(BoundRoom(), room)
            && _lobby?.PlayerId == room.Binding.PlayerId
            && Tables is { } tables)
        {
            if (_playerBudgets.TryTake(command.Budget, room.Binding.PlayerId))
            {
                tables.Rooms.Command(room.Binding, command.Command, (JsonObject)work.Items[3]!);
                _metrics.RoomCommand(RoomCommandOutcome.Passed);
                return null;
            }

            // A flood, not a move: never answered, never a close.
            dropped = RoomCommandOutcome.OverBudget;
        }
        else
        {
            dropped = WhyNotPassed(work, roomId, number);
        }

        _metrics.RoomCommand(dropped);
        if (dropped == RoomCommandOutcome.SeatNotBound)
        {
            Log.SeatNotBound(logger, roomId);
            return Closing.SeatNotBound;
        }

        Log.RoomCommandDropped(logger, dropped, roomId, number);
        return null;
    }

    /// <summary>
    /// Why a room command is not passed to a table, as the work loop finds things in the command's turn — whatever the
    /// read loop made of it when it arrived.
    /// </summary>
    private string WhyNotPassed(Work work, long roomId, long command)
    {
        if (!TryReadRoomCommand(work.Items, out _, out _))
        {
            return RoomCommandOutcome.Malformed;
        }

        if (_lobby is not { } session)
        {
            return RoomCommandOutcome.NotLoggedIn;
        }

        if (Tables is not { } tables)
        {
            return RoomCommandOutcome.Unserved;
        }

        if (BoundRoom() is not { } bound)
        {
            // Bound to nothing. With a JoinRoom of this very socket for that room still on its way, the page is coming
            // back to its seat and sent this ahead of it (its old end-of-round timer, probe S9-c): closing it would only
            // add one more reconnect. Otherwise it is the two-tab rule's to say.
            if (Volatile.Read(ref _joinsWaiting) > 0 && Volatile.Read(ref _lastJoinRead) == roomId)
            {
                return RoomCommandOutcome.Early;
            }

            return tables.Rooms.IsSeatedAt(session.PlayerId, roomId) ? RoomCommandOutcome.SeatNotBound : RoomCommandOutcome.Unbound;
        }

        if (work.Room is not null)
        {
            // Read under a binding that is over; the socket has another by now — its own join back replaced it, and its
            // page sent this before its new snapshot.
            return RoomCommandOutcome.Unbound;
        }

        if (bound.Binding.TableId != roomId)
        {
            return RoomCommandOutcome.AnotherRoom;
        }

        // Bound to that room by now, and its game has the command: the frame was read before the socket's own JoinRoom had
        // bound it — sent ahead of the table's snapshot, by a timer of the page that is older than its reconnect (probe S9-c).
        return bound.Commands.Commands.ContainsKey(command) ? RoomCommandOutcome.Early : RoomCommandOutcome.Unlisted;
    }

    /// <summary>
    /// A watch's turn: the frames a table told whose time has come, sent in order — each after THE RECIPIENT CHECK (seam
    /// 3; docs/THIET-KE-P6.md §5.4): the binding the table named for it IS this socket's binding, the same object, and
    /// its player is the one logged in to the socket's card-game zone now. A frame that fails it is not sent, is counted
    /// and told as an Error: the watch of a binding dies with it, so a frame that gets this far to the wrong socket is a
    /// fault of the code, never a way things go.
    /// </summary>
    private Closing? SendSeatFrames(SeatWatch watch)
    {
        var due = watch.TakeDue();
        if (due.Count == 0)
        {
            return null;
        }

        // The binding the socket has, when THIS watch is the one it was bound with — live, or sealed and sending its last.
        var mine = _room is { } room && ReferenceEquals(room.Watch, watch) ? room.Binding : null;
        var player = _lobby?.PlayerId;
        var binary = _lobbyCodec == WebSocketMessageType.Binary;
        var frames = new List<Outgoing>(due.Count);
        ToldFrame? astray = null;
        foreach (var told in due)
        {
            if (!ReferenceEquals(told.To, mine) || told.To.PlayerId != player)
            {
                astray ??= told;
                continue;
            }

            frames.Add(new Outgoing(binary ? told.Frame.MessagePack : told.Frame.Json, _lobbyCodec, told.Frame.Type));
        }

        if (astray is { To: var named })
        {
            _metrics.Misdirected(due.Count - frames.Count);
            Log.Misdirected(logger, due.Count - frames.Count, named.TableId, named.Seat, named.PlayerId);
        }

        return frames.Count == 0 ? null : _connection.Enqueue([.. frames]);
    }

    /// <summary>
    /// The socket lets go of its binding — its card-game zone logged out, was kicked or logged in as another login; the
    /// socket ended; another binding took its place; its page left: the watch dies at once, with what waited in it, and
    /// the table is told. ONCE a binding, and whatever the table knows of it already — a binding the table dropped itself
    /// (a seat taken away, a frame its watch refused) it does not hold, and ignores. The seat stays. Work loop, or the
    /// release.
    /// </summary>
    private void EndRoom()
    {
        if (_room is not { } room)
        {
            return;
        }

        _room = null;
        room.Watch.Kill();
        _rooms!.Rooms.Detached(room.Binding);
    }

    /// <summary>
    /// How a LogIn of the card-game zone is met on this socket's path, BEFORE any read of the database for it
    /// (docs/THIET-KE-P6.md §5.9; <see cref="SlotPathAnswer"/>). Null to go on; otherwise how the socket closes.
    /// </summary>
    private async Task<(Closing Closing, string Result)?> AtTheDoorAsync(CancellationToken cancellationToken)
    {
        if (_rooms is not { } rooms)
        {
            return null;
        }

        if (slot is not { } path)
        {
            // The lobby's path: any host answers it — with where its player stands, and without a seat to take.
            (_standingRead, _seatsServed) = (true, false);
            return null;
        }

        var arrived = time.GetTimestamp();
        var told = false;
        while (true)
        {
            switch (rooms.Door.AnswerFor(path))
            {
                case SlotPathAnswer.Serve:
                    (_standingRead, _seatsServed) = (true, true);
                    return null;
                case SlotPathAnswer.ServeWithoutTables:
                    // A slot nobody holds, swept: the LogIn is answered, its cmd 100 carries no lr, and the page that
                    // still kept this path finds its way back to the table list.
                    (_standingRead, _seatsServed) = (false, false);
                    return null;
                case SlotPathAnswer.HoldLogIn when time.GetElapsedTime(arrived) < SlotHold:
                    if (!told)
                    {
                        told = true;
                        Log.LogInHeld(logger, path);
                    }

                    await Task.Delay(SlotHoldPoll, time, cancellationToken);
                    break;
                case SlotPathAnswer.HoldLogIn:
                    Log.SlotNotReady(logger, path);
                    return (Closing.SlotNotReady, LogInResult.SlotNotReady);
                default:
                    // Another process holds that slot — and any answer this build does not know: closed, never served.
                    Log.SlotElsewhere(logger, path);
                    return (Closing.SlotElsewhere, LogInResult.SlotElsewhere);
            }
        }
    }

    /// <summary>
    /// Where the player stands with the tables, in ONE pass through the database door (docs/THIET-KE-P6.md §5.8): the
    /// balances cmd 100 shows, the room its page is sent back to (<c>lr</c>), and the notices it has not read — read in
    /// one round trip (seam 1, <see cref="ISeatRegistry.ReadStandingAsync"/>), in place of the balances' read; a seat row
    /// no memory holds is ended under the same permit (<see cref="ITableRooms.LastRoomAsync"/>). A read that read nothing
    /// is a database that did not answer: the LogIn waits and asks again, as for its other reads.
    /// </summary>
    /// <remarks>
    /// What it costs at the door (<see cref="DatabaseGate"/>): ONE permit of the door's common share — not a lane of the
    /// balances' reader, which such a LogIn no longer asks — for one statement, two when a row is ended, and for
    /// <see cref="DatabaseWork.DatabaseBudget"/> at the most. And never more than
    /// <see cref="DatabaseGate.StandingPermits"/> of them at once on the host: the others wait for a lane, within that
    /// same budget, not at the door (review rw1, M2).
    /// </remarks>
    private async Task<Standing> StandingAsync(RoomServices tables, long playerId, CancellationToken cancellationToken)
    {
        try
        {
            var read = await _database.StandingAsync(
                async token =>
                {
                    if (await tables.Registry.ReadStandingAsync(playerId, token) is not StoreAnswer<PlayerStanding>.Done { Value: var standing })
                    {
                        throw new TimeoutException("The seat registry gave no answer.");
                    }

                    var lastRoom = await tables.Rooms.LastRoomAsync(standing, token);

                    // Notices are shown on the LOBBY's path alone: at a table the toast dies with the change of scene that
                    // follows (docs/THIET-KE-P6.md §5.8). On a table server's path they wait for the lobby's next LogIn.
                    var notices = slot is null && !standing.Notices.IsDefault ? standing.Notices : [];
                    return new Standing(standing.Balances, lastRoom, notices.Length > NoticesPerLogIn ? notices[..NoticesPerLogIn] : notices);
                },
                cancellationToken);
            _metrics.StandingRead(StandingReadOutcome.Read);
            return read;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _metrics.StandingRead(StandingReadOutcome.Unread);
            throw;
        }
    }

    /// <summary>
    /// The standing as a LogIn on the LOBBY's path reads it: asked ONCE, within one database budget, and given up for
    /// that LogIn when it cannot be read — whatever the reason: a store that does not answer, a lane or a permit that
    /// did not come in time, a fault of the store's own. Null then: the LogIn reads its balances as on a host without
    /// tables and is answered without a room to go back to and without notices, and one line says so.
    /// </summary>
    /// <remarks>
    /// The lobby of a host must not wait on its card tables (review rw1, M2): with the retry of a LogIn's other reads, a
    /// standing that could not be read held every lobby LogIn of the host in that loop, for up to ten minutes. What is
    /// lost is recoverable: a player with a seat is led back to it by the stake's tile (cmd 313) or by the page that is
    /// AT the table — whose socket is on the table server's path, where the LogIn does wait: a cmd 100 without
    /// <c>lr</c> there makes the page give its table up. The notices come at the next login.
    /// </remarks>
    private async Task<Standing?> LobbyStandingAsync(RoomServices tables, long playerId, CancellationToken cancellationToken)
    {
        try
        {
            return await StandingAsync(tables, playerId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.StandingUnread(logger, DatabaseWork.Describe(ex));
            return null;
        }
    }

    /// <summary>
    /// The notices a LogIn's answer carried are in the send queue: marked shown. Not sent again whatever becomes of it —
    /// and whatever becomes of the marking: the LogIn is answered, so a marking that fails for ANY reason (no permit
    /// within the budget, a store that does not answer, a fault of the store's own) never closes its socket. At the
    /// worst the player reads those words once more.
    /// </summary>
    private async Task MarkShownAsync(RoomServices tables, ImmutableArray<PlayerNotice> notices, CancellationToken cancellationToken)
    {
        ImmutableArray<long> ids = [.. notices.Select(notice => notice.Id)];
        try
        {
            await _database.BoundedAsync(token => tables.Registry.MarkNoticesShownAsync(ids, token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Log.NoticesNotMarked(logger, DatabaseWork.Describe(ex));
        }
    }

    /// <summary>The socket's binding to a seat: the binding its table made, the watch its table tells through, and the room commands of that table's game.</summary>
    private sealed record Room(RoomBinding Binding, SeatWatch Watch, RoomCommandTable Commands);

    /// <summary>What a LogIn of the card-game zone read of its player: for cmd 100, and the frames behind it.</summary>
    /// <param name="LastRoom"><c>lr</c>: the room the page joins back, or null.</param>
    /// <param name="Notices">The notices to show with this LogIn's answer.</param>
    private readonly record struct Standing(PlayerBalances Balances, TableLastRoom? LastRoom, ImmutableArray<PlayerNotice> Notices);
}
