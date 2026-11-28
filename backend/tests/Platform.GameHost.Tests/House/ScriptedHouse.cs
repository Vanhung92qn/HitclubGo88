using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Protocol.Tables;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests.House;

/// <summary>
/// A house game a test scripts (docs/HOP-DONG-PHONG-NHA.md): it accepts or refuses joins and leaves as told and keeps every
/// call; it answers its lobby requests with what reached it — the server id of the asking socket included — and its room
/// commands with an echo of the body that reached it. What the seam hands a game is seen whole; nothing a game would decide.
/// </summary>
internal sealed class ScriptedHouse(long gameId) : IHouseRoomGame
{
    /// <summary>A bet, as the classic Bầu Cua's 1101: Ordered, its player's budget, answered over it (<see cref="TooFast"/>).</summary>
    public const long Bet = 1101;

    /// <summary>A chat line: Droppable, its player's budget, dropped over it.</summary>
    public const long Chat = TableWire.Chat;

    /// <summary>The room's snapshot, the first frame of a binding's watch: <c>[5, {cmd: 202, rid, pwd}]</c>.</summary>
    public const long Snapshot = TableWire.Snapshot;

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    public static readonly RequestBudget BetBudget = new("scripted.house.bet", Burst: 10, TimeSpan.FromSeconds(1), PerPlayer: true);

    public static readonly RequestBudget ChatBudget = new("scripted.house.chat", Burst: 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    private readonly LobbyAnswer _lobby = new();

    public long GameId => gameId;

    /// <summary>The rooms (300) and quick play (307): a new table (308) of its gid stays the lobby's.</summary>
    public IReadOnlyList<HouseLobbyCommand> Lobby => [new(TableWire.TableList, _lobby), new(TableWire.QuickPlay, _lobby)];

    public IReadOnlyList<HouseRoomCommand> Commands =>
        [new(Bet, QueueClass.Ordered, BetBudget, new BetAnswer(this), Stakes: true), new(Chat, QueueClass.Droppable, ChatBudget, new ChatAnswer(this), Chat: TableFrames.Error)];

    public ConcurrentQueue<HouseJoinRequest> Joins { get; } = new();

    public ConcurrentQueue<HouseRoomBinding> Leaves { get; } = new();

    public ConcurrentQueue<HouseRoomBinding> DetachedBindings { get; } = new();

    public ConcurrentQueue<(HouseRoomBinding Binding, JsonObject Body)> Told { get; } = new();

    public ConcurrentQueue<HouseLobbyRequest> LobbyAsked => _lobby.Asked;

    /// <summary>Every watch the game made for a join it accepted, in order.</summary>
    public ConcurrentQueue<ScriptedHouseWatch> Watches { get; } = new();

    /// <summary>What a join is answered; null — or a script that returns null — accepts it.</summary>
    public Func<HouseJoinRequest, HouseJoin?>? OnJoin { get; set; }

    public Func<HouseRoomBinding, HouseLeave> OnLeave { get; set; } = _ => HouseLeave.Left;

    public ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken)
    {
        Joins.Enqueue(request);
        if (OnJoin?.Invoke(request) is { } scripted)
        {
            return ValueTask.FromResult(scripted);
        }

        var watch = new ScriptedHouseWatch(request.Socket);
        Watches.Enqueue(watch);

        // The snapshot, told BEFORE the join returns, as a game's: it must reach the page behind the join's answer.
        watch.Tell([TableWire.ExtensionResponse, new JsonObject { ["cmd"] = Snapshot, ["rid"] = request.RoomId, ["pwd"] = request.Password }]);
        return ValueTask.FromResult<HouseJoin>(new HouseJoin.Joined(new HouseRoomBinding(request.RoomId, request.Session.PlayerId, watch)));
    }

    public ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken)
    {
        Leaves.Enqueue(binding);
        return ValueTask.FromResult(OnLeave(binding));
    }

    public void Detached(HouseRoomBinding binding) => DetachedBindings.Enqueue(binding);

    /// <summary>The 300 and 307 of its gid: <c>[5, {cmd, gid, sid}]</c> — the server id the seam gave — or, refused, <c>[5, {cmd, mgs}]</c>.</summary>
    private sealed class LobbyAnswer : IHouseLobbyHandler
    {
        public ConcurrentQueue<HouseLobbyRequest> Asked { get; } = new();

        public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken)
        {
            Asked.Enqueue(request);
            var body = request.Request.Body;
            return Task.FromResult(request.Request.Reply(
                [TableWire.ExtensionResponse, new JsonObject { ["cmd"] = body["cmd"]!.DeepClone(), ["gid"] = body["gid"]!.DeepClone(), ["sid"] = request.ServerId }]));
        }

        public Closing? Refuse(HouseLobbyRequest request, Unserved why) =>
            request.Request.Reply([TableWire.ExtensionResponse, new JsonObject { ["cmd"] = request.Request.Body["cmd"]!.DeepClone(), ["mgs"] = $"refused: {why}" }]);
    }

    /// <summary>A bet: kept, and echoed back whole — <c>v: 0</c> as any other. Over its budget: <see cref="TooFast"/>.</summary>
    private sealed class BetAnswer(ScriptedHouse house) : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
    {
        public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
        {
            house.Told.Enqueue((request.Binding, request.Body));
            return Task.FromResult(request.Reply([TableWire.ExtensionResponse, request.Body.DeepClone()]));
        }

        public Closing? Refuse(HouseRoomRequest request) =>
            request.Reply([TableWire.ExtensionResponse, new JsonObject { ["cmd"] = TableWire.Error, ["mgs"] = TooFast }]);
    }

    /// <summary>A chat line: kept, and echoed back.</summary>
    private sealed class ChatAnswer(ScriptedHouse house) : IHouseRoomCommandHandler
    {
        public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
        {
            house.Told.Enqueue((request.Binding, request.Body));
            return Task.FromResult(request.Reply([TableWire.ExtensionResponse, request.Body.DeepClone()]));
        }
    }
}

/// <summary>
/// A house game's watch of one bound socket, as a test drives it: frames told wait in it and ask the socket for a turn; its
/// turn takes them all, in the socket's push codec. Disposed, it takes and tells nothing.
/// </summary>
internal sealed class ScriptedHouseWatch(IHouseRoomSocket socket) : IZoneWatch
{
    private readonly ConcurrentQueue<JsonArray> _waiting = new();
    private int _disposed;

    public string Plugin => "house";

    public IHouseRoomSocket Socket => socket;

    public bool Disposed => Volatile.Read(ref _disposed) == 1;

    /// <summary>One frame for the socket: false when the watch is disposed, or the socket would not queue the turn.</summary>
    public bool Tell(JsonArray frame)
    {
        if (Disposed)
        {
            return false;
        }

        _waiting.Enqueue(frame);
        return socket.Waiting(this);
    }

    public ValueTask<Outgoing[]> TakeAsync(CancellationToken cancellationToken)
    {
        var frames = new List<JsonArray>();
        while (!Disposed && _waiting.TryDequeue(out var frame))
        {
            frames.Add(frame);
        }

        return ValueTask.FromResult(frames.Count == 0 ? [] : SocketConnection.Encode(socket.PushCodec, [.. frames]));
    }

    public void Queued()
    {
    }

    public void Dispose()
    {
        Volatile.Write(ref _disposed, 1);
        _waiting.Clear();
    }
}
