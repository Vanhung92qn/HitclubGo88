using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Protocol.House;

namespace Platform.GameHost.Games.House;

/// <summary>
/// One house-banked game on zone "Simms" (docs/HOP-DONG-PHONG-NHA.md §3): its rooms are the rids of its gid's range
/// (<see cref="HouseRoomId"/>) and every bet stands against the house — the classic Xóc Đĩa (gid 9), the classic Bầu Cua
/// (gid 12). Registered by the game from its own folder; the host reads every one at startup (<see cref="HouseRooms"/>), as
/// the Dual socket's games (Games/Dual). A house room is never a card table: the socket routes its frames by the rid's range,
/// and neither ever sees the other's.
/// </summary>
internal interface IHouseRoomGame
{
    /// <summary>The client's gid: of its rids (§2) and of the lobby requests that name it (<c>body.gid</c>).</summary>
    long GameId { get; }

    /// <summary>
    /// Its answers to the lobby's requests that name its gid — 300 (its rooms), 307 (quick play), 308 (a new table) — those it
    /// serves: a request of its gid it does not serve is answered as for a game without tables.
    /// </summary>
    IReadOnlyList<HouseLobbyCommand> Lobby { get; }

    /// <summary>Its room commands, <c>[5, "Simms", rid, {cmd, …}]</c> from a socket bound to one of its rooms.</summary>
    IReadOnlyList<HouseRoomCommand> Commands { get; }

    /// <summary>
    /// A JoinRoom of one of its rids, in the frame's turn on the socket's work loop: joined — with the binding the socket keeps,
    /// whose watch holds the room's snapshot by the time this returns (it follows the answer) — or refused, with words the
    /// table list shows. A watch made for a join that is refused is the game's to drop.
    /// </summary>
    ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// A LeaveRoom of a socket bound to one of its rooms — or the socket's leaving it for another room, a card table's or
    /// another house room's (§3: never dropped straight): left, or refused while the player plays (its round, its bets).
    /// </summary>
    ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken);

    /// <summary>
    /// The socket let go of <paramref name="binding"/>, its watch disposed already: after a LeaveRoom the game said "left" to,
    /// or without one — its zone logged out, was kicked or logged in as another login; the socket ended; another binding took
    /// its place. Once a binding; one the game no longer holds it ignores. Bets stay in their round. Never waits or throws.
    /// </summary>
    void Detached(HouseRoomBinding binding);

    /// <summary>
    /// The room of this game a LOBBY LogIn of <paramref name="playerId"/> sends its page back to (<c>lr</c> of cmd 100), or
    /// null: one whose socket ended at it without a leave, kept by the game for some time — a page inside a game reconnects
    /// whenever it is shown and goes to the table list without <c>lr</c> (classic Xóc Đĩa, docs/HOP-DONG-XOC-DIA.md §11.4). The
    /// game takes its join back. A card seat that sends the page back comes first. In memory; never waits or throws.
    /// </summary>
    long? AwayRoom(long playerId) => null;
}

/// <summary>One lobby request a house game answers: <c>[6, "Simms", "channelPlugin", {cmd: Command, gid, …}]</c> naming its gid.</summary>
internal sealed record HouseLobbyCommand(long Command, IHouseLobbyHandler Handler);

/// <summary>A house game's answer to a lobby request of its gid: on the socket's work loop, in the request's turn.</summary>
internal interface IHouseLobbyHandler
{
    /// <summary>Runs once the request's queue class, its zone's login and the lobby's budget let it through. Null to go on; otherwise how to close the socket.</summary>
    Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// The answer to a request of its gid not served — its zone not logged in (<c>Request.Session</c> is null then), or over
    /// the lobby's budget — or null to drop it, as the lobby drops a table list over its budget. A quick play or a new table
    /// puts up an overlay with no deadline (GamePlayManager.ts:161-203): answer those.
    /// </summary>
    Closing? Refuse(HouseLobbyRequest request, Unserved why);
}

/// <param name="Request">The lobby request as every zone request is handed over: its session, its body, how to answer it.</param>
/// <param name="ServerId">
/// The server id of the socket that asks (§4): 0 on the lobby's path, the slot on a table server's
/// (<c>/ws/cardgame-s&lt;slot&gt;</c>) — the <c>sid</c> of a row of 300 or of a quick play's <c>ri</c>, so that the page sends
/// its JoinRoom on that same socket (GamePlayManager.ts:94-103, 138-152).
/// </param>
internal readonly record struct HouseLobbyRequest(ZoneRequest Request, long ServerId);

/// <summary>A JoinRoom of a house room as the socket's work loop passes it on.</summary>
/// <param name="Session">The session logged in to the socket's "Simms" zone: the player.</param>
/// <param name="RoomId">Index 2 of <c>[3, "Simms", rid, pwd]</c>: a rid of the game's range.</param>
/// <param name="Password">Index 3, as typed; "" when there is none.</param>
/// <param name="Socket">The socket's side of the watch the game makes for the binding this join may become.</param>
internal sealed record HouseJoinRequest(Session Session, long RoomId, string Password, IHouseRoomSocket Socket);

/// <summary>
/// What a house game's watch of one bound socket needs of that socket (§3): the watch is the game's — an
/// <see cref="IZoneWatch"/>, as the Dual socket's games watch theirs (Xóc Đĩa Tứ Linh's watcher: versions, a fresh snapshot in
/// place of what a socket fell behind on, never a close for it) — and the socket takes what waits in it in turns of its work
/// loop, in order with its replies: the answer to a JoinRoom always goes out before the snapshot the game told meanwhile.
/// </summary>
internal interface IHouseRoomSocket
{
    /// <summary>The frame type the socket's "Simms" zone logged in with: what the game pushes there goes in it (C11).</summary>
    WebSocketMessageType PushCodec { get; }

    /// <summary>
    /// Any thread; never waits and never throws: something waits in <paramref name="watch"/> — queue the turn that takes it.
    /// False when it could not be queued (the work queue is full, or the socket closing): never a close for it. A turn for a
    /// watch that is not the socket's binding's any more takes nothing.
    /// </summary>
    bool Waiting(IZoneWatch watch);
}

/// <summary>
/// A socket bound to a house room: made by the game that accepts the join, kept by the socket — one binding at the most, a
/// card seat's or a house room's — and handed back to the game with each room command and at its end. Compared by
/// reference: one join, one binding.
/// </summary>
internal sealed class HouseRoomBinding(long roomId, long playerId, IZoneWatch watch)
{
    /// <summary>The house room's rid.</summary>
    public long RoomId { get; } = HouseRoomId.Is(roomId) ? roomId : throw new ArgumentOutOfRangeException(nameof(roomId), roomId, "Not a house room id.");

    /// <summary>The player the binding was made for: the one logged in to the socket's "Simms" zone, or nobody's.</summary>
    public long PlayerId { get; } = playerId;

    /// <summary>The game's watch of the socket for this binding: disposed when the binding ends.</summary>
    public IZoneWatch Watch { get; } = watch ?? throw new ArgumentNullException(nameof(watch));
}

/// <summary>What a house game does with a JoinRoom.</summary>
internal abstract record HouseJoin
{
    private HouseJoin()
    {
    }

    /// <summary>
    /// <c>[3, true, 0, rid, ""]</c>, then the snapshot already in the binding's watch. The binding's rid is the one asked
    /// for, its player the session's.
    /// </summary>
    public sealed record Joined(HouseRoomBinding Binding) : HouseJoin;

    /// <summary><c>[3, false, 0, 0, Words]</c>: the table list shows the words.</summary>
    public sealed record Refused(string Words) : HouseJoin;
}

/// <summary>What a house game does with a LeaveRoom — six elements on the wire, index 5 a string, as a card table's.</summary>
internal enum HouseLeave
{
    /// <summary><c>[4, true, 0, 0, 0, ""]</c>: the page goes back; the bets stay in their round.</summary>
    Left = 1,

    /// <summary><c>[4, false, 0, 0, 0, "Bạn không thể rời phòng khi đang chơi"]</c>: the one sentence the client knows.</summary>
    RefusedWhilePlaying = 2,
}

/// <summary>
/// One room command of a house game, declared as a zone request is: how it waits (an <see cref="QueueClass.Ordered"/> one
/// never for a full queue of droppable ones), what it may spend — ALWAYS its player's, over every socket it holds on the host
/// — and who answers. Never folded, never deduplicated (§4): a page that sends one per gate, <c>v: 0</c> included, is
/// answered for each.
/// </summary>
/// <param name="Stakes">
/// A bet: refused, with its words, for a person the admin banned from the game (part B2, gate G3). The moves of a round already bet on
/// (hit, stand, double, insurance) stake nothing new here: the round ends as it would (the owner's Q5).
/// </param>
/// <param name="Chat">
/// A line of chat (part B3, gate C4): the frame a refusal with words is told in — the game's own error; a person whose chat the admin
/// closed, everywhere or in the game, is refused before the handler and its line told to nobody. Null: not a chat.
/// </param>
internal sealed record HouseRoomCommand(
    long Command, QueueClass Queue, RequestBudget? Budget, IHouseRoomCommandHandler Handler, bool Stakes = false, Func<string, JsonArray>? Chat = null);

/// <summary>A house room command's handler: on the socket's work loop, in the command's turn, for the socket's binding.</summary>
internal interface IHouseRoomCommandHandler
{
    /// <summary>Null to go on; otherwise how to close the socket.</summary>
    Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// A room command's handler that answers one over its budget (Bầu Cua: "Thao tác quá nhanh, vui lòng thử lại."; §4, as
/// <see cref="IZoneCommandRefusal"/>): required of an <see cref="QueueClass.Ordered"/> command with a budget. Without it, one
/// over its budget is dropped.
/// </summary>
internal interface IHouseRoomCommandRefusal
{
    Closing? Refuse(HouseRoomRequest request);
}

/// <summary>A house room command as its handler sees it: who sent it, through which binding, what it carries, how to answer.</summary>
/// <param name="ReadAt">When the command's frame was read off its socket: a timestamp of the session's clock.</param>
internal readonly record struct HouseRoomRequest(
    Session Session,
    HouseRoomBinding Binding,
    JsonObject Body,
    WebSocketMessageType Codec,
    SocketConnection Connection,
    ILogger Logger,
    long ReadAt)
{
    /// <summary>Answers in the frame type the command came in.</summary>
    public Closing? Reply(JsonArray frame) => Connection.Reply(Codec, frame);
}
