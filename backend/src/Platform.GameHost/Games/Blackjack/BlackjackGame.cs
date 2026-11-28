using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Games.Blackjack;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games.Blackjack;
using Platform.Protocol.Blackjack;
using Platform.Protocol.House;
using Platform.Protocol.Tables;
using IRandomSource = Games.Blackjack.IRandomSource;

namespace Platform.GameHost.Games.Blackjack;

/// <summary>The words of a refusal a player reads (docs/THIET-KE-BLACKJACK.md Q12).</summary>
internal static class BlackjackWords
{
    /// <summary>The client's own words for it (AloneBlackjackFullScreenGameView.ts:522).</summary>
    public const string InsufficientFunds = "Không đủ tiền cược,vui lòng nạp thêm để cược!";
    public const string BettingClosed = "Đã hết thời gian đặt cược.";
    public const string OverLimit = "Vượt mức cược tối đa của bàn.";
    public const string NoMainBet = "Cần đặt cược chính trước khi cược đôi.";
    public const string TargetHasNoBet = "Người này chưa đặt cược.";
    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    /// <summary>A table full: the card tables' words.</summary>
    public const string TableFull = "Bàn đã đủ người.";
}

/// <summary>
/// Blackjack on zone "Simms" (docs/HOP-DONG-BLACKJACK.md, docs/HOP-DONG-PHONG-NHA.md): gid 13, its twelve tables house rooms of the lobby's
/// socket, one a stake and none made (Q2). A join seats the player and binds the socket to its table, whose narrator tells it the rounds; a
/// command goes to the store in one transaction and says nothing back but a refusal — what it did is told to the whole table, by the narrator,
/// once it has committed.
/// </summary>
internal sealed class BlackjackGame : IHouseRoomGame
{
    /// <summary>Bets per player: 20 at once, then one more every 100 ms: the client sends a frame for every chip clicked.</summary>
    public static readonly RequestBudget Bets = new("blackjack bets", 20, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Moves per player: 10 at once, then one more every 200 ms: a player clicks a button at a time.</summary>
    public static readonly RequestBudget Moves = new("blackjack moves", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Chat lines per player: 2 at once, then one every 3 s, as the other games'.</summary>
    public static readonly RequestBudget Chat = new("blackjack chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    private readonly BlackjackNarrator _narrator;
    private readonly BlackjackRoundStore _store;
    private readonly DatabaseWork _database;
    private readonly BalanceReader _balances;
    private readonly BlackjackAway _away;
    private readonly ConditionalWeakTable<HouseRoomBinding, object> _left = [];

    public BlackjackGame(BlackjackNarrator narrator, BlackjackRoundStore store, DatabaseWork database, BalanceReader balances, IRandomSource random, TimeProvider time)
    {
        _narrator = narrator;
        _store = store;
        _database = database;
        _balances = balances;
        _away = new BlackjackAway(time);
        Lobby =
        [
            new(TableWire.TableList, new BlackjackTablesCommand(narrator)),
            new(TableWire.QuickPlay, new BlackjackTableCommand(TableWire.QuickPlay, narrator, balances)),
            new(TableWire.CreateTable, new BlackjackTableCommand(TableWire.CreateTable, narrator, balances)),
        ];
        Commands =
        [
            new(BlackjackWire.Bet, QueueClass.Ordered, Bets, new BlackjackBetCommand(narrator, store, database, Pair: false), Stakes: true),
            new(BlackjackWire.BetPair, QueueClass.Ordered, Bets, new BlackjackBetCommand(narrator, store, database, Pair: true), Stakes: true),
            Move(BlackjackWire.TakeEvenMoney, MoveKind.EvenMoney, random),
            Move(BlackjackWire.Insurance, MoveKind.Insurance, random),
            Move(BlackjackWire.Surrender, MoveKind.Surrender, random),
            Move(BlackjackWire.Hit, MoveKind.Hit, random),
            Move(BlackjackWire.Stand, MoveKind.Stand, random),
            Move(BlackjackWire.Split, MoveKind.Split, random),
            Move(BlackjackWire.DoubleDown, MoveKind.DoubleDown, random),
            new(TableWire.Chat, QueueClass.Droppable, Chat, new BlackjackChatCommand(narrator, store, database), Chat: BlackjackFrames.Error),
        ];
    }

    public long GameId => BlackjackWire.GameId;

    public IReadOnlyList<HouseLobbyCommand> Lobby { get; }

    public IReadOnlyList<HouseRoomCommand> Commands { get; }

    /// <summary>
    /// A join of one of the tables: refused while game 13 is closed, for a player whose gold is below the table's least money unless it is back
    /// at the seat it had, or for a table with no seat. Otherwise it sits and its socket watches the table.
    /// </summary>
    public async ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TableOf(request.RoomId) is not { } room)
        {
            return new HouseJoin.Refused(HouseFrames.NoSuchRoom);
        }

        if (!_narrator.IsOpen)
        {
            return new HouseJoin.Refused(TableWords.GameClosed);
        }

        var limits = new TableLimits(TableLimits.Stakes[room]);
        var playerId = request.Session.PlayerId;
        try
        {
            var gold = (await _balances.AskAsync(playerId, cancellationToken)).Gold;
            var back = _away.TakeBack(playerId, room);
            var seatedAt = await _database.BoundedAsync(token => _store.ReadSeatRoomAsync(playerId, token), cancellationToken);
            if (!back && seatedAt != room && gold < limits.MinimumMoney)
            {
                return new HouseJoin.Refused(TableWords.NeedsAtLeast(limits.MinimumMoney, limits.Stake));
            }

            var seat = await _database.BoundedAsync(token => _store.SitAsync(room, playerId, request.Session.DisplayName, gold, token), cancellationToken);
            if (seat is null)
            {
                return new HouseJoin.Refused(seatedAt is { } elsewhere && elsewhere != room ? TableWords.SeatedElsewhere : BlackjackWords.TableFull);
            }
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return new HouseJoin.Refused(TableWords.Busy);
        }

        _narrator.Wake();
        var watcher = _narrator.Join(room, request.Session, request.Socket);
        return new HouseJoin.Joined(new HouseRoomBinding(request.RoomId, playerId, watcher));
    }

    /// <summary>
    /// A leave: refused while the player's money stands in its table's round — the client asks only once its round is over
    /// (AlonePokerSettingPopup.ts:107), so this answers a page that did not wait. A read that fails refuses too: the player stays, and asks again.
    /// </summary>
    public async ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (TableOf(binding.RoomId) is not { } room)
        {
            return Left(binding);
        }

        try
        {
            if (!await _database.BoundedAsync(token => _store.LeaveAsync(room, binding.PlayerId, token), cancellationToken))
            {
                return HouseLeave.RefusedWhilePlaying;
            }
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return HouseLeave.RefusedWhilePlaying;
        }

        _narrator.Wake();
        return Left(binding);
    }

    /// <summary>The watch is disposed already, and its money stays in its round. Unless this game answered its leave, the page lost its socket: its table is kept for its LogIn.</summary>
    public void Detached(HouseRoomBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!_left.Remove(binding) && TableOf(binding.RoomId) is { } room)
        {
            _away.Remember(binding.PlayerId, room);
        }
    }

    /// <summary>The table the player's page lost its socket at, in time, while game 13 plays: cmd 100 sends the page back to it (BMM:66).</summary>
    public long? AwayRoom(long playerId) =>
        _narrator.IsOpen && _away.TableOf(playerId) is { } room ? BlackjackWire.RoomOf(room) : null;

    private HouseLeave Left(HouseRoomBinding binding)
    {
        _left.AddOrUpdate(binding, binding);
        return HouseLeave.Left;
    }

    private HouseRoomCommand Move(long command, MoveKind move, IRandomSource random) =>
        new(command, QueueClass.Ordered, Moves, new BlackjackMoveCommand(_narrator, _store, _database, move, random));

    /// <summary>The table of a rid of gid 13's range, or null for one past the twelve.</summary>
    private static short? TableOf(long roomId) =>
        HouseRoomId.Is(roomId) && HouseRoomId.GameOf(roomId) == BlackjackWire.GameId && HouseRoomId.IndexOf(roomId) is var index && index < TableLimits.Stakes.Count
            ? (short)index
            : null;
}

/// <summary>
/// A player whose socket ended at a table without a leave (a page in a game reconnects and goes to the table list unless cmd 100 names a room):
/// kept for a minute, as the classic Xóc Đĩa's. In memory, on this host; its seat and its money are in the database whatever happens.
/// </summary>
internal sealed class BlackjackAway(TimeProvider time)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(60);
    private const int SweepAbove = 1_024;

    private readonly ConcurrentDictionary<long, Place> _away = new();

    public void Remember(long playerId, short room)
    {
        var now = time.GetUtcNow();
        _away[playerId] = new Place(room, now + Grace);
        if (_away.Count > SweepAbove)
        {
            foreach (var (id, place) in _away)
            {
                if (place.Until <= now)
                {
                    _away.TryRemove(new KeyValuePair<long, Place>(id, place));
                }
            }
        }
    }

    public short? TableOf(long playerId) => Live(playerId) is { } place ? place.Room : null;

    /// <summary>A join of <paramref name="room"/>: true when it is its place, in time. Any join ends the place.</summary>
    public bool TakeBack(long playerId, short room) =>
        Live(playerId) is { } place && _away.TryRemove(new KeyValuePair<long, Place>(playerId, place)) && place.Room == room;

    private Place? Live(long playerId)
    {
        if (!_away.TryGetValue(playerId, out var place))
        {
            return null;
        }

        if (place.Until > time.GetUtcNow())
        {
            return place;
        }

        _away.TryRemove(new KeyValuePair<long, Place>(playerId, place));
        return null;
    }

    private readonly record struct Place(short Room, DateTimeOffset Until);
}

/// <summary>300, the tables (TableListView.ts:302-313): a row each, <c>mM</c> its least money, <c>uC</c> who sits at it, on the asking socket's server. While game 13 is closed, none.</summary>
internal sealed class BlackjackTablesCommand(BlackjackNarrator narrator) : IHouseLobbyHandler
{
    public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Request.Reply(ServerFrames.TableList(!narrator.IsOpen ? [] : TableLimits.Stakes.Select((stake, index) => new TableRow(
            Inc: 0,
            GameId: BlackjackWire.GameId,
            RoomId: BlackjackWire.RoomOf(index),
            Bet: stake,
            ServerId: request.ServerId,
            MaxUsers: BlackjackWire.Seats,
            UserCount: Math.Min(narrator.SeatsTaken((short)index), BlackjackWire.Seats),
            MinMoney: new TableLimits(stake).MinimumMoney,
            MinBuyIn: 0,
            MaxBuyIn: 0,
            HasPassword: false,
            IsBigTable: false,
            ChanModes: null)))));

    /// <summary>Not served: dropped, as the lobby drops a table list; the client asks again.</summary>
    public Closing? Refuse(HouseLobbyRequest request, Unserved why) => null;
}

/// <summary>
/// 307 (quick play: the table of the highest stake whose least money the player's gold covers) and 308 (a new table: the table of the stake
/// asked — none is made, whatever <c>Mu</c> it asks, Q2) — ALWAYS answered, the client's overlay having no deadline.
/// </summary>
internal sealed class BlackjackTableCommand(long command, BlackjackNarrator narrator, BalanceReader balances) : IHouseLobbyHandler
{
    public async Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
        request.Request.Reply(await AnswerAsync(request, cancellationToken));

    public Closing? Refuse(HouseLobbyRequest request, Unserved why) =>
        request.Request.Reply(ServerFrames.NoTable(command, why == Unserved.NotLoggedIn ? IdentityMessages.SessionEnded : TableWords.Busy));

    private async Task<JsonArray> AnswerAsync(HouseLobbyRequest request, CancellationToken cancellationToken)
    {
        if (!narrator.IsOpen)
        {
            return ServerFrames.NoTable(command, TableWords.GameClosed);
        }

        var body = request.Request.Body;
        int? asked = null;
        if (command == TableWire.CreateTable)
        {
            if (!FrameValues.TryInteger(body["b"], out var stake) || IndexOf(stake) is not { } index)
            {
                return ServerFrames.NoTable(command, TableWords.StakeNotOpen);
            }

            if (body["pwd"] is { } password && (!FrameValues.TryText(password, out var text) || text.Length > 0))
            {
                return ServerFrames.NoTable(command, TableTileCommand.PasswordNotServed);
            }

            asked = index;
        }

        long gold;
        try
        {
            gold = (await balances.AskAsync(request.Request.Session!.PlayerId, cancellationToken)).Gold;
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return ServerFrames.NoTable(command, TableWords.Busy);
        }

        var table = asked ?? HighestCovered(gold);
        if (table is { } found && gold >= new TableLimits(TableLimits.Stakes[found]).MinimumMoney)
        {
            return BlackjackFrames.TableFound(command, found, TableLimits.Stakes[found], request.ServerId);
        }

        var refused = new TableLimits(TableLimits.Stakes[table ?? 0]);
        return ServerFrames.NoTable(command, TableWords.NeedsAtLeast(refused.MinimumMoney, refused.Stake));
    }

    private static int? IndexOf(long stake)
    {
        for (var index = 0; index < TableLimits.Stakes.Count; index++)
        {
            if (TableLimits.Stakes[index] == stake)
            {
                return index;
            }
        }

        return null;
    }

    private static int? HighestCovered(long gold)
    {
        for (var table = TableLimits.Stakes.Count - 1; table >= 0; table--)
        {
            if (gold >= new TableLimits(TableLimits.Stakes[table]).MinimumMoney)
            {
                return table;
            }
        }

        return null;
    }
}

/// <summary>
/// 1001 <c>{b}</c>, a chip on the player's bet; 1002 <c>{b, uid}</c>, a chip on a seat's pair (BBT:82-87, BPB:54-60): <c>b</c> the amount ADDED. Told to the
/// table once committed; a refusal is its sender's alone. A result that cannot be known is sent again under the one request id — never as a new
/// bet — and if still unknown the sender is told so, its socket shown the table as it stands (CLAUDE.md rule 10).
/// </summary>
internal sealed class BlackjackBetCommand(BlackjackNarrator narrator, BlackjackRoundStore store, DatabaseWork database, bool Pair)
    : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        var room = (short)HouseRoomId.IndexOf(request.Binding.RoomId);
        if (!FrameValues.TryInteger(request.Body["b"], out var amount))
        {
            return request.Reply(BlackjackFrames.Error(BlackjackWords.BettingClosed));
        }

        long? target = null;
        if (Pair)
        {
            if (!FrameValues.TryText(request.Body["uid"], out var uid) || !long.TryParse(uid, System.Globalization.CultureInfo.InvariantCulture, out var targetId))
            {
                return request.Reply(BlackjackFrames.Error(BlackjackWords.TargetHasNoBet));
            }

            target = targetId;
        }

        try
        {
            if (await database.BoundedAsync(token => store.ReadLiveRoundAsync(room, token), cancellationToken) is not { } round)
            {
                return request.Reply(BlackjackFrames.Error(BlackjackWords.BettingClosed));
            }

            var order = new BlackjackBetOrder(Guid.NewGuid(), round, room, request.Session.PlayerId, amount, target);
            var answer = await BlackjackRetries.OnceMoreIfUnknownAsync(token => store.PlaceBetAsync(order, token), database, cancellationToken);
            narrator.Wake();
            return answer.Refusal is { } refusal ? request.Reply(BlackjackFrames.Error(Words(refusal))) : null;
        }
        catch (Exception ex) when (BlackjackRetries.IsUnknown(ex) && !cancellationToken.IsCancellationRequested)
        {
            (request.Binding.Watch as BlackjackWatcher)?.Stale();
            return request.Reply(BlackjackFrames.Error(TableWords.Busy));
        }
        catch (InsufficientFundsException)
        {
            return request.Reply(BlackjackFrames.Error(BlackjackWords.InsufficientFunds));
        }
    }

    /// <summary>Over the budget: "too fast", never dropped — a chip sent gets its answer.</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(BlackjackFrames.Error(BlackjackWords.TooFast));

    private static string Words(BlackjackRefusal refusal) => refusal switch
    {
        BlackjackRefusal.InsufficientFunds => BlackjackWords.InsufficientFunds,
        BlackjackRefusal.OverLimit => BlackjackWords.OverLimit,
        BlackjackRefusal.NoMainBet => BlackjackWords.NoMainBet,
        BlackjackRefusal.TargetHasNoBet => BlackjackWords.TargetHasNoBet,
        _ => BlackjackWords.BettingClosed,
    };
}

/// <summary>
/// A button of the round (1005–1011, an empty body): what it does is told to the table once committed. A button pressed too late is no error to
/// show — the round has moved on and the frames say so — except money the player does not have. A Hit or a Stand has no key: its result unknown,
/// it is never sent again; the socket is shown the table as it stands.
/// </summary>
internal sealed class BlackjackMoveCommand(BlackjackNarrator narrator, BlackjackRoundStore store, DatabaseWork database, MoveKind move, IRandomSource random)
    : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        var room = (short)HouseRoomId.IndexOf(request.Binding.RoomId);
        var playerId = request.Session.PlayerId;
        try
        {
            if (await database.BoundedAsync(token => store.ReadLiveRoundAsync(room, token), cancellationToken) is not { } round)
            {
                return null;
            }

            BlackjackAnswer answer;
            if (move is MoveKind.Hit or MoveKind.Stand)
            {
                answer = await database.BoundedAsync(token => store.MoveAsync(round, room, playerId, move, random, token), cancellationToken);
            }
            else if (move == MoveKind.DoubleDown)
            {
                // 🔴 The hand is read here, once: sent again it is the same double, whatever the first try did to the turn.
                var hand = await database.BoundedAsync(token => store.ReadTurnHandAsync(round, token), cancellationToken);
                answer = await BlackjackRetries.OnceMoreIfUnknownAsync(token => store.DoubleDownAsync(round, room, playerId, hand, random, token), database, cancellationToken);
            }
            else
            {
                answer = await BlackjackRetries.OnceMoreIfUnknownAsync(token => store.MoveAsync(round, room, playerId, move, random, token), database, cancellationToken);
            }

            narrator.Wake();
            return answer.Refusal == BlackjackRefusal.InsufficientFunds ? request.Reply(BlackjackFrames.Error(BlackjackWords.InsufficientFunds)) : null;
        }
        catch (Exception ex) when (BlackjackRetries.IsUnknown(ex) && !cancellationToken.IsCancellationRequested)
        {
            (request.Binding.Watch as BlackjackWatcher)?.Stale();
            return request.Reply(BlackjackFrames.Error(TableWords.Busy));
        }
    }

    public Closing? Refuse(HouseRoomRequest request) => request.Reply(BlackjackFrames.Error(BlackjackWords.TooFast));
}

/// <summary>102 <c>{mgs}</c>: a line written at the table, told to it in its order. Nothing answers a line written; one that cannot be one line of text goes without a word.</summary>
internal sealed partial class BlackjackChatCommand(BlackjackNarrator narrator, BlackjackRoundStore store, DatabaseWork database) : IHouseRoomCommandHandler
{
    /// <summary>The longest line kept: the client's own box is shorter.</summary>
    private const int LongestLine = 200;

    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryText(request.Body["mgs"], out var written) || TaiXiuChatCommand.Line(written) is not { Length: <= LongestLine } line)
        {
            return null;
        }

        var room = (short)HouseRoomId.IndexOf(request.Binding.RoomId);
        try
        {
            await database.BoundedAsync(
                async token =>
                {
                    await store.PostChatAsync(room, request.Session.PlayerId, line, token);
                    return true;
                },
                cancellationToken);
            narrator.Wake();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A line never costs its socket.
            Log.PostFailed(request.Logger, ex);
        }

        return null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Blackjack chat line could not be written")]
        public static partial void PostFailed(ILogger logger, Exception exception);
    }
}

/// <summary>What a command does when the result of its money cannot be known (CLAUDE.md rule 10): the one key again, and only that.</summary>
internal static class BlackjackRetries
{
    public static bool IsUnknown(Exception exception) =>
        exception is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(exception);

    public static async Task<BlackjackAnswer> OnceMoreIfUnknownAsync(Func<CancellationToken, Task<BlackjackAnswer>> command, DatabaseWork database, CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(command, cancellationToken);
        }
        catch (Exception ex) when (IsUnknown(ex) && !cancellationToken.IsCancellationRequested)
        {
            return await database.BoundedAsync(command, cancellationToken);
        }
    }
}
