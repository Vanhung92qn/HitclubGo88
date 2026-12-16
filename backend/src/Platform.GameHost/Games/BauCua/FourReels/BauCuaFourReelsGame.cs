using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Hosting;
using Platform.Protocol.BauCua.FourReels;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Games.BauCua.FourReels;

/// <summary>
/// The generation-B Bầu Cua (2012, FourReels; docs/cong/go88/HOP-DONG-BAU-CUA.md) on zone "Simms" of the Hitclub and Go88 clients'
/// card socket: one house room of 2012's range, named 14 by the client. The lobby's 300 lists that room alone — the client joins
/// the first row at once (§2) —, 307 answers it; a join binds the socket to the room, whose narrator tells it the rounds
/// (<see cref="BauCuaFourReelsNarrator"/>); a bet on one gate (1400) or several at once (1409, "đặt lại" and "x2") goes through the
/// family's bet writer, taken or refused whole; a chat line (102) is told to the room; 1415 reads the jackpot's pops. Copied from
/// the classic version's game (BauCuaClassicGame): its schedule, stakes, round driver, stores and bet writer are the family's
/// parts under gid 2012 (<see cref="BauCuaFourReelsServiceCollectionExtensions"/>). While the game's switch is closed (game-switch
/// 2012), a join is refused with the words of maintenance (§2).
/// </summary>
internal sealed partial class BauCuaFourReelsGame(
    BauCuaFourReelsNarrator narrator,
    IGameSwitches switches,
    DatabaseWork database,
    BauCuaFourReelsBetCommand bet,
    BauCuaFourReelsRebetCommand rebet,
    BauCuaFourReelsChatCommand chat,
    BauCuaFourReelsJackpotHistoryCommand jackpotHistory,
    TimeProvider time,
    ILogger<BauCuaFourReelsGame> logger) : IHouseRoomGame
{
    /// <summary>What the page is told of the game while its room is not served (§2, §11): the classic version's words.</summary>
    public const string NotServed = "Bầu Cua đang bảo trì, mời bạn quay lại sau.";

    /// <summary>
    /// Bets per PLAYER, a 1400 or a 1409 alike, over every socket it holds on the host: the classic version's (10 at once, then one
    /// every 200 ms) — each chip clicked is a 1400; "đặt lại" and "x2" are one 1409 (BCC:1366-1431). Over it, "too fast" (E8-f).
    /// </summary>
    public static readonly RequestBudget Bets = new("baucua fourreels bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Chat lines per PLAYER: the classic version's — three at once, then one every 2 s; over it a line is dropped without a word.</summary>
    public static readonly RequestBudget Chats = new("baucua fourreels chat", 3, TimeSpan.FromSeconds(2), PerPlayer: true);

    /// <summary>The jackpot's history per PLAYER: five at once, then one every 250 ms (the client asks at most once a second); over it, dropped.</summary>
    public static readonly RequestBudget Queries = new("baucua fourreels queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    private readonly LogThrottle _switchFailures = new(time, TimeSpan.FromSeconds(10));

    /// <summary>The canonical gid, 2012: its room is of its range (docs/HOP-DONG-PHONG-NHA.md §2); the client names it 14.</summary>
    public long GameId => BauCuaFourReelsWire.GameId;

    public IReadOnlyList<HouseLobbyCommand> Lobby { get; } =
    [
        new(TableWire.TableList, new BauCuaFourReelsRoomsCommand(narrator)),
        new(TableWire.QuickPlay, new BauCuaFourReelsQuickPlayCommand()),
    ];

    public IReadOnlyList<HouseRoomCommand> Commands { get; } =
    [
        // Ordered, never dropped: a chip clicked is drawn when its answer comes.
        new(BauCuaFourReelsWire.SelfBet, QueueClass.Ordered, Bets, bet, Stakes: true),
        new(BauCuaFourReelsWire.Rebet, QueueClass.Ordered, Bets, rebet, Stakes: true),
        // Droppable: nothing waits for a chat line, nor for the jackpot's history.
        new(TableWire.Chat, QueueClass.Droppable, Chats, chat, Chat: BauCuaFourReelsFrames.Error),
        new(BauCuaFourReelsWire.JackpotHistory, QueueClass.Droppable, Queries, jackpotHistory),
    ];

    /// <summary>
    /// The one room (<see cref="BauCuaFourReelsWire.RoomId"/>) is joined: with the game's switch open, the socket is told the rounds
    /// from now on, its first turn the room as it stands; else the join is refused with the words of maintenance — the client
    /// shows them, its player stays on the empty scene and leaves by itself (§2). Another rid of the game's range is no room.
    /// </summary>
    public async ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.RoomId != BauCuaFourReelsWire.RoomId)
        {
            return new HouseJoin.Refused(HouseFrames.NoSuchRoom);
        }

        if (!await ServedAsync(cancellationToken))
        {
            return new HouseJoin.Refused(NotServed);
        }

        var session = request.Session;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Socket);
        watcher.Start();
        return new HouseJoin.Joined(new HouseRoomBinding(request.RoomId, session.PlayerId, watcher));
    }

    /// <summary>Always left: the house pays each gate alone, so a bet stays in its round whoever leaves (§2).</summary>
    public ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken) => ValueTask.FromResult(HouseLeave.Left);

    /// <summary>Nothing to let go of: the binding's watch was disposed, and with it the socket's place in the narrator.</summary>
    public void Detached(HouseRoomBinding binding)
    {
    }

    /// <summary>
    /// Whether the room is served: the game's switch read at the join — one row by its key —, open. A switch that cannot be read
    /// shows the game closed: the page comes back later, never into a room nobody can say is played.
    /// </summary>
    private async Task<bool> ServedAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(BauCuaFourReelsOptions.GameId, token), cancellationToken) is { Open: true };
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

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bau Cua FourReels' switch could not be read at a join: {Reason}; the room is shown closed; {HeldBack} more such failures since the last line")]
        public static partial void SwitchUnread(ILogger logger, string reason, long heldBack);
    }
}

/// <summary>
/// 300 of the client's gid 14 (§2): ONE row — the room —, as the card tables' rows are spelled (<see cref="ServerFrames.TableList"/>):
/// <c>gid</c> 14, <c>rid</c> the room, <c>b</c> and <c>mM</c> the least stake, <c>sid</c> the asking socket's server, <c>Mu</c> the
/// seats, <c>uC</c> the players in the room here, no password. Sent while the game is closed too: the join's refusal then says why.
/// </summary>
internal sealed class BauCuaFourReelsRoomsCommand(BauCuaFourReelsNarrator narrator) : IHouseLobbyHandler
{
    public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Request.Reply(ServerFrames.TableList(
        [
            new TableRow(
                Inc: 0,
                GameId: BauCuaFourReelsWire.ClientGameId,
                RoomId: BauCuaFourReelsWire.RoomId,
                Bet: BauCuaFourReelsWire.Stake,
                ServerId: request.ServerId,
                MaxUsers: BauCuaFourReelsWire.Seats,
                UserCount: narrator.PlayersHere,
                MinMoney: BauCuaFourReelsWire.Stake,
                MinBuyIn: 0,
                MaxBuyIn: 0,
                HasPassword: false,
                IsBigTable: false,
                ChanModes: null),
        ])));

    /// <summary>Not served — not logged in, or over the lobby's budget: dropped, as the lobby drops a table list; the client asks again.</summary>
    public Closing? Refuse(HouseLobbyRequest request, Unserved why) => null;
}

/// <summary>
/// 307 of the client's gid 14 — which no path of the client sends (§2) —, answered as a house room's: the room (<c>ri</c>, the
/// client's gid 14) on the asking socket's server; refused with the words of why, the overlay having no deadline.
/// </summary>
internal sealed class BauCuaFourReelsQuickPlayCommand : IHouseLobbyHandler
{
    public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Request.Reply(TableFrames.TableFound(
            TableWire.QuickPlay,
            new TableTicket(BauCuaFourReelsWire.RoomId, request.ServerId, BauCuaFourReelsWire.ClientGameId, BauCuaFourReelsWire.Stake, BauCuaFourReelsWire.Seats))));

    public Closing? Refuse(HouseLobbyRequest request, Unserved why) =>
        request.Request.Reply(ServerFrames.NoTable(TableWire.QuickPlay, why == Unserved.OverBudget ? BauCuaMessages.TooFast : BauCuaMessages.SessionEnded));
}
