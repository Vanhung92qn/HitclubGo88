using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Games.House;
using Platform.GameHost.Tables;
using Platform.Protocol.House;
using Platform.Protocol.Tables;
using Log = Platform.GameHost.Realtime.SocketLog;

namespace Platform.GameHost.Realtime;

// The house-banked games' rooms at the socket (docs/HOP-DONG-PHONG-NHA.md §3, §4): frame types 3 JoinRoom, 4 LeaveRoom and 5
// RoomPlugin of zone "Simms" whose rid is of the house rooms' range (HouseRoomId) go to the house game of that range, never to
// the card tables — and a LeaveRoom from a socket bound to a house room goes to its game whatever rid it names (Bầu Cua sends
// -1). The socket never touches a room's state: every call goes to the game, and what the game tells comes back through its
// watch of the binding (an IZoneWatch), in turns of this work loop. A socket holds ONE binding at the most — a card seat's or
// a house room's — and gives one up for another only through the old one's own leave, which may refuse while it plays. On a
// path of house rooms only (ws_bc) every room frame is a house room's, and no card table is ever reached.
internal sealed partial class SocketSession : IHouseRoomSocket
{
    /// <summary>
    /// A PLAYER's JoinRoom frames of house rooms over every socket it holds on the host: 4 at once, then one a second, as
    /// <see cref="JoinBudget"/>. Over it the join is refused with "busy" — the table list shows it — never a close.
    /// </summary>
    public static readonly RequestBudget HouseJoinBudget = new("house.join", Burst: 4, TimeSpan.FromSeconds(1), PerPlayer: true);

    /// <summary>
    /// A PLAYER's LeaveRoom frames of house rooms: 4 at once, then one a second. Over it the socket is closed — never a
    /// refusal, as for a card table's (<see cref="LeaveBudget"/>): any refusal but the client's own sentence leaves its page
    /// out of a room it is still in.
    /// </summary>
    public static readonly RequestBudget HouseLeaveBudget = new("house.leave", Burst: 4, TimeSpan.FromSeconds(1), PerPlayer: true);

    // Work of the server's own: a turn of a house room's watch.
    private const long HouseTurn = -6;

    // The host's house games, when it has any.
    private readonly HouseRooms? _houses = services.Houses is { Any: true } houses ? houses : null;

    // The socket's path when it is one of house rooms only.
    private readonly HouseSocketPath? _housePath = housePath;

    // The socket's binding to a house room, with its game: the work loop writes it, the read loop reads it to class a room
    // command and a LeaveRoom. One at the most, and never beside a card seat's (_room).
    private volatile HouseRoom? _house;

    WebSocketMessageType IHouseRoomSocket.PushCodec => _lobbyCodec;

    bool IHouseRoomSocket.Waiting(IZoneWatch watch) => _work.Writer.TryWrite(new Work(HouseTurn, "", NoFrame, default, null, -1, Watch: watch));

    /// <summary>
    /// Read loop: whether the socket takes a room frame of zone "Simms" at all — on a host that holds card tables (as before
    /// house rooms), on a path of house rooms only, or a house room's frame on any path of a host with house games. Any other
    /// is ignored with one debug line, as on a host before card tables.
    /// </summary>
    private bool TakesRoomFrame(long type, JsonArray items) =>
        _rooms is not null || _housePath is not null || (_houses is not null && OfHouseRoom(type, items));

    /// <summary>Read loop: a house room's frame — its rid of the range, or a LeaveRoom of a socket bound to a house room now.</summary>
    private bool OfHouseRoom(long type, JsonArray items) =>
        (type == TableWire.LeaveRoomRequest && _house is not null) || (TryReadRoomId(items, out var roomId) && HouseRoomId.Is(roomId));

    /// <summary>
    /// Work loop: whether a room frame is a house room's, in its turn. On a path of house rooms only, every one. Otherwise a
    /// room command read under a house binding, or one whose rid is of the range; a JoinRoom whose rid is; a LeaveRoom of a
    /// socket bound to a house room when it was read or now — or of a house rid from a socket bound to nothing (§4: answered
    /// "left"). Nothing is a house room's on a host without house games: its room frames go where they always went.
    /// </summary>
    private bool OfHouse(Work work)
    {
        if (_housePath is not null || work.House is not null)
        {
            return true;
        }

        if (_houses is null)
        {
            return false;
        }

        var houseRid = TryReadRoomId(work.Items, out var roomId) && HouseRoomId.Is(roomId);
        return work.Type == TableWire.LeaveRoomRequest ? _house is not null || (_room is null && houseRid) : houseRid;
    }

    /// <summary>
    /// Read loop: whether <paramref name="items"/> is a command of the game of <paramref name="house"/>, sent to that room:
    /// <c>[5, "Simms", rid, {cmd, …}]</c>.
    /// </summary>
    private bool ListedInHouse(HouseRoom house, JsonArray items, out HouseRoomCommand? command)
    {
        command = null;
        return TryReadRoomCommand(items, out var roomId, out var number)
            && roomId == house.Binding.RoomId
            && (command = _houses?.Command(house.Game.GameId, number)) is not null;
    }

    /// <summary>
    /// <c>[3, "Simms", rid, pwd]</c> of a house room in its turn (§4). ALWAYS answered, never with a close: <c>[3, true, 0,
    /// rid, ""]</c> with the game's snapshot right behind it — the first turn of the binding's watch — or <c>[3, false, 0,
    /// 0, words]</c>: no game's room here ("Phòng không tồn tại": a gid not registered or not on this path, a card room on a
    /// path of house rooms only), the zone not logged in, the player's budget spent, the binding the socket has refusing to
    /// be left while it plays, or the game's own words.
    /// </summary>
    private async Task<Closing?> HouseJoinAsync(Work work, CancellationToken cancellationToken)
    {
        // In its turn: no longer on its way.
        Interlocked.Decrement(ref _joinsWaiting);
        var codec = work.Codec;
        if (!TryReadRoomId(work.Items, out var roomId)
            || !HouseRoomId.Is(roomId)
            || _houses?.Game(HouseRoomId.GameOf(roomId)) is not { } game
            || (_housePath is { } path && !path.Games.Contains(game.GameId)))
        {
            return _connection.Reply(codec, TableFrames.JoinRefused(HouseFrames.NoSuchRoom));
        }

        if (_lobby is not { } session)
        {
            return _connection.Reply(codec, TableFrames.JoinRefused(IdentityMessages.SessionEnded));
        }

        if (!_playerBudgets.TryTake(HouseJoinBudget, session.PlayerId))
        {
            // Its PLAYER's budget, whichever socket of the player the frame came on: a flood never reaches a game.
            Log.RoomFrameOverBudget(logger, "JoinRoom", roomId);
            return _connection.Reply(codec, TableFrames.JoinRefused(TableWords.Busy));
        }

        // Banned from this game by the admin (part B2, gate G3): refused with its words, the binding the socket has untouched.
        if (_restrictions?.Refusal(session.PlayerId, (int)game.GameId) is { } banned)
        {
            return _connection.Reply(codec, TableFrames.JoinRefused(banned));
        }

        // One binding at the most: the one the socket has goes first, through its own leave (§3). Refused, it stays bound —
        // and the page that asked for this room reads why. The same room again is a join back, not a move: nothing to leave.
        if (_room is { } seat)
        {
            switch (await _rooms!.Rooms.LeaveAsync(new RoomLeaveRequest(session, seat.Binding, seat.Binding.TableId), cancellationToken))
            {
                case RoomLeave.Left:
                    EndRoom();
                    break;
                case RoomLeave.RefusedWhilePlaying:
                    return _connection.Reply(codec, TableFrames.JoinRefused(TableWire.CannotLeaveWhilePlaying));
                default:
                    // The table could not answer in time: closed, as its own leave would be (LeaveRoomAsync).
                    return Closing.LeaveUnserved;
            }
        }
        else if (_house is { } before && before.Binding.RoomId != roomId)
        {
            if (await before.Game.LeaveAsync(before.Binding, cancellationToken) != HouseLeave.Left)
            {
                return _connection.Reply(codec, TableFrames.JoinRefused(TableWire.CannotLeaveWhilePlaying));
            }

            EndHouse();
        }

        var password = work.Items.Count > 3 && FrameValues.TryText(work.Items[3], out var typed) ? typed : "";
        switch (await game.JoinAsync(new HouseJoinRequest(session, roomId, password, this), cancellationToken))
        {
            case HouseJoin.Joined { Binding: var binding } when binding.RoomId == roomId && binding.PlayerId == session.PlayerId:
                // The socket's own from now, in place of what it had. The snapshot is in the binding's watch, and its turn
                // waits behind this answer.
                AdoptHouse(game, binding);
                return _connection.Reply(codec, HouseFrames.JoinAccepted(roomId));
            case HouseJoin.Joined { Binding: var wrong }:
                // A fault of the game: a binding of another room or player is never this socket's.
                wrong.Watch.Dispose();
                game.Detached(wrong);
                throw new InvalidOperationException(
                    $"House game {game.GameId} bound a join of room {roomId} by player {session.PlayerId} to room {wrong.RoomId} of player {wrong.PlayerId}.");
            case HouseJoin.Refused { Words: var words }:
                return _connection.Reply(codec, TableFrames.JoinRefused(words));
            default:
                throw new InvalidOperationException($"House game {game.GameId} answered a join with nothing it may answer.");
        }
    }

    /// <summary>
    /// <c>[4, "Simms", rid]</c> of a house room in its turn (§4). ALWAYS answered: from a socket bound to a house room, whatever
    /// rid it names, its game's leave — <c>[4, true, 0, 0, 0, ""]</c>, or the refusal in mid-round with the one sentence the
    /// client knows; from a socket bound to none, <c>[4, true, 0, 0, 0, ""]</c>. Over its player's budget the socket is closed,
    /// never refused (as a card table's).
    /// </summary>
    private async Task<Closing?> HouseLeaveAsync(Work work, CancellationToken cancellationToken)
    {
        var codec = work.Codec;
        if (_house is not { } house || _lobby is not { } session)
        {
            // Nothing to leave: the page goes back.
            return _connection.Reply(codec, TableFrames.LeaveAccepted());
        }

        TryReadRoomId(work.Items, out var roomId);
        if (!_playerBudgets.TryTake(HouseLeaveBudget, session.PlayerId))
        {
            Log.RoomFrameOverBudget(logger, "LeaveRoom", roomId);
            return Closing.LeaveUnserved;
        }

        switch (await house.Game.LeaveAsync(house.Binding, cancellationToken))
        {
            case HouseLeave.Left:
                EndHouse();
                return _connection.Reply(codec, TableFrames.LeaveAccepted());
            case HouseLeave.RefusedWhilePlaying:
                return _connection.Reply(codec, TableFrames.LeaveRefusedWhilePlaying());
            default:
                throw new InvalidOperationException($"House game {house.Game.GameId} answered a leave with nothing it may answer.");
        }
    }

    /// <summary>
    /// <c>[5, "Simms", rid, {cmd, …}]</c> of a house room in its turn (§4): handed to the game of the socket's binding when that
    /// binding is still the one the frame was read under, its player the one logged in, and the command within that PLAYER's
    /// budget — over it, answered when its handler answers what it refuses, dropped otherwise. Never folded, never
    /// deduplicated. Anything else is dropped, counted and told in one debug line; it never ends a socket.
    /// </summary>
    private async Task<Closing?> HouseCommandInTurnAsync(Work work, CancellationToken cancellationToken)
    {
        TryReadRoomCommand(work.Items, out var roomId, out var number);
        string dropped;
        if (work.House is { } house
            && work.HouseCommand is { } command
            && ReferenceEquals(_house, house)
            && _lobby is { } session
            && session.PlayerId == house.Binding.PlayerId)
        {
            var request = new HouseRoomRequest(session, house.Binding, (JsonObject)work.Items[3]!, work.Codec, _connection, logger, work.ReadAt);
            // A bet at a room the player sat in before the admin banned it from the game (gate G3): refused with its words, a toast.
            if (command.Stakes && _restrictions?.Refusal(session.PlayerId, (int)house.Game.GameId) is { } banned)
            {
                return _connection.Reply(work.Codec, TableFrames.Error(banned));
            }

            // A line of chat of a person whose chat the admin closed, everywhere or in the game (part B3, gate C4): the game's own error.
            if (command.Chat is { } chat && _restrictions?.ChatRefusal(session.PlayerId, (int)house.Game.GameId) is { } muted)
            {
                return _connection.Reply(work.Codec, chat(muted));
            }

            if (command.Budget is not { } budget || _playerBudgets.TryTake(budget, session.PlayerId))
            {
                _metrics.RoomCommand(RoomCommandOutcome.Passed);
                return await command.Handler.HandleAsync(request, cancellationToken);
            }

            _metrics.RoomCommand(RoomCommandOutcome.OverBudget);
            if (command.Handler is IHouseRoomCommandRefusal refusal)
            {
                return refusal.Refuse(request);
            }

            Log.RoomCommandDropped(logger, RoomCommandOutcome.OverBudget, roomId, number);
            return null;
        }

        dropped = WhyNotPassedToHouse(work, roomId, number);
        _metrics.RoomCommand(dropped);
        Log.RoomCommandDropped(logger, dropped, roomId, number);
        return null;
    }

    /// <summary>Why a house room command is not passed to its game, as the work loop finds things in the command's turn.</summary>
    private string WhyNotPassedToHouse(Work work, long roomId, long command)
    {
        if (!TryReadRoomCommand(work.Items, out _, out _))
        {
            return RoomCommandOutcome.Malformed;
        }

        if (_lobby is null)
        {
            return RoomCommandOutcome.NotLoggedIn;
        }

        if (_house is not { } bound)
        {
            // With a JoinRoom of this very socket for that room still on its way, the page sent this ahead of it.
            return Volatile.Read(ref _joinsWaiting) > 0 && Volatile.Read(ref _lastJoinRead) == roomId ? RoomCommandOutcome.Early : RoomCommandOutcome.Unbound;
        }

        if (work.House is not null)
        {
            // Read under a binding that is over: the socket has another by now.
            return RoomCommandOutcome.Unbound;
        }

        if (bound.Binding.RoomId != roomId)
        {
            return RoomCommandOutcome.AnotherRoom;
        }

        // Bound to that room by now: read before the socket's own JoinRoom had bound it.
        return _houses?.Command(bound.Game.GameId, command) is not null ? RoomCommandOutcome.Early : RoomCommandOutcome.Unlisted;
    }

    /// <summary>
    /// A turn of a house room's watch: what waits in it, sent whole in the zone's push codec — when it is the watch of the
    /// socket's binding NOW, whose player is the one logged in. The turn of a watch whose binding is over takes nothing: the
    /// game's watch of an old binding was disposed with it, and a frame told for it never reaches a newer one.
    /// </summary>
    private async Task<Closing?> SendHouseFramesAsync(IZoneWatch watch, CancellationToken cancellationToken)
    {
        if (_house is not { } house || !ReferenceEquals(house.Binding.Watch, watch) || _lobby?.PlayerId != house.Binding.PlayerId)
        {
            return null;
        }

        var frames = await watch.TakeAsync(cancellationToken);
        if (frames.Length == 0)
        {
            return null;
        }

        var closing = _connection.Enqueue(frames);
        if (closing is null)
        {
            watch.Queued();
        }

        return closing;
    }

    /// <summary>The binding of an accepted join becomes the socket's, in place of what it had: the binding before ends.</summary>
    private void AdoptHouse(IHouseRoomGame game, HouseRoomBinding binding)
    {
        if (!ReferenceEquals(_house?.Binding, binding))
        {
            EndHouse();
        }

        _house = new HouseRoom(game, binding);
    }

    /// <summary>
    /// The socket lets go of its house binding — its game said "left"; its card-game zone logged out, was kicked or logged in
    /// as another login; the socket ended; another binding took its place: the watch is disposed at once, with what waited
    /// in it, and the game is told. ONCE a binding. Work loop, or the release.
    /// </summary>
    private void EndHouse()
    {
        if (_house is not { } house)
        {
            return;
        }

        _house = null;
        house.Binding.Watch.Dispose();
        house.Game.Detached(house.Binding);
    }

    /// <summary>The socket's binding to a house room, with the game whose room it is.</summary>
    private sealed record HouseRoom(IHouseRoomGame Game, HouseRoomBinding Binding);
}
