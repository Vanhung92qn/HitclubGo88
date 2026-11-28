using System.Text.Json.Nodes;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua.Classic;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.BauCua.Classic;

/// <summary>
/// Bầu Cua Classic (gid 12) on the house rooms of zone "Simms" (docs/HOP-DONG-BAU-CUA.md §9, docs/HOP-DONG-PHONG-NHA.md): its
/// one room, answered to quick play on its own socket (ws_bc, <see cref="BauCuaClassicServiceCollectionExtensions"/>), where the
/// rounds are told (<see cref="BauCuaClassicNarrator"/>) and bets, chat lines and the players' list are answered. While the
/// game's switch is closed (game-switch 12), a join is shown the game closed once, and the page goes back to the lobby
/// (<see cref="BauCuaClassicClosedWatch"/>).
/// </summary>
internal sealed partial class BauCuaClassicGame(
    BauCuaClassicNarrator narrator,
    IGameSwitches switches,
    DatabaseWork database,
    BauCuaClassicBetCommand bet,
    BauCuaClassicChatCommand chat,
    TimeProvider time,
    ILogger<BauCuaClassicGame> logger) : IHouseRoomGame
{
    /// <summary>What the page is told of the game while its room is not served: a dialog, then back to the lobby.</summary>
    public const string NotServed = "Bầu Cua đang bảo trì, mời bạn quay lại sau.";

    /// <summary>
    /// Bets per PLAYER, over every socket it holds on the host: Lộc Thú's (10 at once, then one every 200 ms) — each chip clicked
    /// is a SELF_BET, and "đặt lại" sends one for each of the six gates. Over it, the bet is answered "too fast" (E8-f).
    /// </summary>
    public static readonly RequestBudget Bets = new("baucua classic bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Chat lines per PLAYER: Lộc Thú's and the card tables' — three at once, then one every 2 s; over it a line is dropped without a word.</summary>
    public static readonly RequestBudget Chats = new("baucua classic chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>The players' list paged, per PLAYER: five at once, then one every 250 ms; over it a page is dropped.</summary>
    public static readonly RequestBudget Pages = new("baucua classic players", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    private readonly QuickPlay _quickPlay = new();
    private readonly LogThrottle _switchFailures = new(time, TimeSpan.FromSeconds(10));

    public long GameId => BauCuaClassicWire.GameId;

    /// <summary>Quick play only: the client sends nothing else to the lobby (BauCuaFullScreenGameView.ts:441-449).</summary>
    public IReadOnlyList<HouseLobbyCommand> Lobby => [new(TableWire.QuickPlay, _quickPlay)];

    public IReadOnlyList<HouseRoomCommand> Commands { get; } =
    [
        // Ordered, never dropped: a chip clicked is drawn when its answer comes.
        new(BauCuaClassicWire.SelfBet, QueueClass.Ordered, Bets, bet, Stakes: true),
        // Droppable: nothing waits for a chat line, nor for a page of the players' list.
        new(TableWire.Chat, QueueClass.Droppable, Chats, chat, Chat: BauCuaClassicFrames.Error),
        new(BauCuaClassicWire.HiddenUserOnline, QueueClass.Droppable, Pages, new BauCuaClassicHiddenPlayersCommand()),
    ];

    /// <summary>
    /// The one room (<see cref="BauCuaClassicWire.RoomId"/>) is joined. With the game's switch open, the socket is told the
    /// rounds from now on, its first turn the room as it stands; else its watch holds an empty room — nothing invented: no
    /// round, no player, no result, the chips alone — and the notice that the game is closed (the lead, 2026-10-16): the
    /// client takes its join timer down with the room, puts the notice up and leaves. Another rid of the game's range is no
    /// room: refused as the seam refuses a rid of no game.
    /// </summary>
    public async ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RoomId != BauCuaClassicWire.RoomId)
        {
            return new HouseJoin.Refused(HouseFrames.NoSuchRoom);
        }

        var session = request.Session;
        if (!await ServedAsync(cancellationToken))
        {
            var closed = new BauCuaClassicClosedWatch(
                request.Socket,
                BauCuaClassicFrames.JoinTableInfo(new BauCuaClassicTable(BauCuaClassicPhase.Waiting, 0, [], [], 0)),
                BauCuaClassicFrames.Closing(NotServed));
            return new HouseJoin.Joined(new HouseRoomBinding(request.RoomId, session.PlayerId, closed));
        }

        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Socket);
        watcher.Start();
        return new HouseJoin.Joined(new HouseRoomBinding(request.RoomId, session.PlayerId, watcher));
    }

    /// <summary>Always left: the house pays each gate alone, so a bet stays in its round whoever leaves (docs/HOP-DONG-BAU-CUA.md §9).</summary>
    public ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken) => ValueTask.FromResult(HouseLeave.Left);

    /// <summary>Nothing to let go of: the binding's watch was disposed, and with it the socket's place in the narrator.</summary>
    public void Detached(HouseRoomBinding binding)
    {
    }

    /// <summary>
    /// Whether the room is served: the game's switch read at the join — one row by its key —, open. A switch that cannot be
    /// read shows the game closed: the page comes back later, never into a room nobody can say is played.
    /// </summary>
    private async Task<bool> ServedAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(BauCuaClassicOptions.GameId, token), cancellationToken) is { Open: true };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            if (_switchFailures.TryWrite(out var heldBack))
            {
                Log.SwitchUnread(logger, DatabaseWork.Describe(ex), heldBack);
            }

            return false;
        }
    }

    /// <summary>
    /// QUICK_PLAY of gid 12: the one room, at the asking socket's server id (ws_bc's own, <see cref="BauCuaClassicWire.ServerId"/>).
    /// Not served — its zone not logged in, or over the lobby's budget — it is answered without <c>ri</c>: the client takes its
    /// overlay down and shows <c>mgs</c> (BauCuaFullScreenGameView.ts:482-487).
    /// </summary>
    private sealed class QuickPlay : IHouseLobbyHandler
    {
        public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(request.Request.Reply(BauCuaClassicFrames.RoomFound(request.ServerId)));

        public Closing? Refuse(HouseLobbyRequest request, Unserved why) =>
            request.Request.Reply(
            [
                TableWire.ExtensionResponse,
                new JsonObject
                {
                    ["cmd"] = TableWire.QuickPlay,
                    ["mgs"] = why == Unserved.OverBudget ? BauCuaMessages.TooFast : BauCuaMessages.SessionEnded,
                },
            ]);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua Classic's switch could not be read at a join: {Reason}; the room is shown closed; {HeldBack} more such failures since the last line")]
        public static partial void SwitchUnread(ILogger logger, string reason, long heldBack);
    }
}
