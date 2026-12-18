using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Games.XocDia;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Games.House;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.House;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Games.XocDia.SevenGates;

/// <summary>
/// The generation-B Xóc Đĩa (2009, SevenGates; docs/cong/go88/HOP-DONG-XOC-DIA.md) on zone "Simms" of the Hitclub and Go88 clients'
/// card socket: ten rooms with all seven gates — six players' tables of nine seats and the four house rooms Long, Hổ, Sư, Phụng —,
/// house rooms of 2009's range, named 9 by the client. The lobby's 300 lists the rooms, 307 and 308 answer one of the six tables; a join binds the socket to a table, whose narrator tells it the rounds
/// on that client's wire (<see cref="XocDiaSevenGatesNarrator"/>); a bet on one gate (900) or several at once (909, "đặt lại" and "đặt
/// x2") goes through the family's bet writer, taken or refused whole; the players' list (915) is read from the table's lists; a chat
/// line (102) goes to the table's chat; the jackpot's history (916) is "Hũ Phụng"'s pops. Its schedule, stakes, round driver and the places kept for a page that lost its socket are
/// its own (<see cref="XocDiaSevenGatesOptions"/>, <see cref="XocDiaSevenGatesDriver"/>, <see cref="XocDiaSevenGatesAway"/>), its
/// stores and bet writer the family's (<see cref="XocDiaSevenGatesHosting"/>).
/// </summary>
internal sealed class XocDiaSevenGatesGame : IHouseRoomGame
{
    /// <summary>
    /// Bets per player, a 900 or a 909 alike: 20 at once, then one more every 100 ms. The client sends a 900
    /// for every chip clicked and one 909 for "đặt lại" or "đặt x2" (XocDiaController.ts:1236-1306). Over it, "too fast".
    /// </summary>
    public static readonly RequestBudget Bets = new("xocdia seven-gates bets", 20, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Chat lines per player: 2 at once, then one every 3 s. Over it, "too fast".</summary>
    public static readonly RequestBudget Chat = new("xocdia seven-gates chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    /// <summary>The players' list per player: 5 at once, then one every 200 ms — a click or a page each. Over it, dropped: the client's spinner ends on its own.</summary>
    public static readonly RequestBudget Lists = new("xocdia seven-gates lists", 5, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>The jackpot's history per player: 5 at once, then one every 250 ms — a click each (as Bầu Cua 2012's 1415). Over it, dropped.</summary>
    public static readonly RequestBudget JackpotHistory = new("xocdia seven-gates jackpot history", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    private readonly XocDiaSevenGatesNarrator _narrator;
    private readonly IXocDiaRoundStore _store;
    private readonly DatabaseWork _database;
    private readonly BalanceReader _balances;
    private readonly XocDiaSevenGatesOptions _options;
    private readonly XocDiaSevenGatesAway _away;

    // The bindings this game answered "left" for: their socket's end that follows is a leave, never a place to keep.
    private readonly ConditionalWeakTable<HouseRoomBinding, object> _left = [];

    public XocDiaSevenGatesGame(
        XocDiaSevenGatesNarrator narrator,
        XocDiaBetWriter writer,
        IXocDiaRoundStore store,
        IXocDiaChat chat,
        DatabaseWork database,
        BalanceReader balances,
        XocDiaSevenGatesOptions options,
        XocDiaSevenGatesJackpot jackpot,
        BusinessCalendar calendar,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Owns(writer.GameId, "bet writer");
        options.Owns(store.GameId, "round store");
        options.Owns(chat.GameId, "chat");
        _narrator = narrator;
        _store = store;
        _database = database;
        _balances = balances;
        _options = options;
        _away = new XocDiaSevenGatesAway(time);
        Lobby =
        [
            new(TableWire.TableList, new XocDiaSevenGatesTablesCommand(narrator, options)),
            new(TableWire.QuickPlay, new XocDiaSevenGatesTableCommand(TableWire.QuickPlay, narrator, balances, options)),
            new(TableWire.CreateTable, new XocDiaSevenGatesTableCommand(TableWire.CreateTable, narrator, balances, options)),
        ];
        Commands =
        [
            new(XocDiaSevenGatesWire.SelfBet, QueueClass.Ordered, Bets, new XocDiaSevenGatesBetCommand(narrator, writer, database, options, rebet: false), Stakes: true),
            new(XocDiaSevenGatesWire.Rebet, QueueClass.Ordered, Bets, new XocDiaSevenGatesBetCommand(narrator, writer, database, options, rebet: true), Stakes: true),
            new(XocDiaSevenGatesWire.PlayerList, QueueClass.Droppable, Lists, new XocDiaSevenGatesListCommand(narrator)),
            new(XocDiaSevenGatesWire.JackpotHistory, QueueClass.Droppable, JackpotHistory, new XocDiaSevenGatesJackpotHistoryCommand(jackpot, database, calendar)),
            new(TableWire.Chat, QueueClass.Droppable, Chat, new XocDiaSevenGatesChatCommand(chat, database), Chat: XocDiaSevenGatesFrames.Error),
        ];
    }

    /// <summary>The canonical gid, 2009: its rooms are of its range (docs/HOP-DONG-PHONG-NHA.md §2); the client names it 9.</summary>
    public long GameId => _options.GameId;

    public IReadOnlyList<HouseLobbyCommand> Lobby { get; }

    public IReadOnlyList<HouseRoomCommand> Commands { get; }

    /// <summary>
    /// A join of one of the ten rooms: refused while the version is closed, at a room whose places are taken — a table's nine, a
    /// house room's fifty (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1) —, or for a player whose gold is below the room's least money (<c>mM</c> of its row)
    /// — the card tables' words — unless it joins back the table its page lost the socket at (<see cref="XocDiaSevenGatesAway"/>; the
    /// client sends its join again itself, XocDiaSevenGatesAway's 60 s apply); otherwise the socket watches the table, its first turn the
    /// snapshot.
    /// </summary>
    public async ValueTask<HouseJoin> JoinAsync(HouseJoinRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TableOf(request.RoomId) is not { } table)
        {
            return new HouseJoin.Refused(HouseFrames.NoSuchRoom);
        }

        if (!_narrator.IsOpen)
        {
            return new HouseJoin.Refused(TableWords.GameClosed);
        }

        var options = _options.Of(table);
        if (_narrator.PlayersAt(table, except: request.Session.PlayerId) >= options.PlayersAtMost)
        {
            return new HouseJoin.Refused(TableWords.TableFull);
        }

        if (!_away.TakeBack(request.Session.PlayerId, table))
        {
            long gold;
            try
            {
                gold = (await _balances.AskAsync(request.Session.PlayerId, cancellationToken)).Gold;
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                return new HouseJoin.Refused(TableWords.Busy);
            }

            if (gold < options.MinimumMoney)
            {
                return new HouseJoin.Refused(TableWords.NeedsAtLeast(options.MinimumMoney, options.Stake));
            }
        }

        var watcher = _narrator.Join(table, request.Session, request.Socket);
        return new HouseJoin.Joined(new HouseRoomBinding(request.RoomId, request.Session.PlayerId, watcher));
    }

    /// <summary>
    /// A leave: refused while the player has a bet in its table's round whose money is not done — the client asks only once the
    /// round is over (XocDiaController.ts:1466-1482), so this answers a page that did not wait. A read that fails refuses too: the
    /// player stays, and asks again.
    /// </summary>
    public async ValueTask<HouseLeave> LeaveAsync(HouseRoomBinding binding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (TableOf(binding.RoomId) is not { } table || _narrator.LiveRound(table) is not { } round)
        {
            return Left(binding);
        }

        try
        {
            var stakes = await _database.BoundedAsync(token => _store.ReadPlayerStakesAsync(round.Id, [binding.PlayerId], token), cancellationToken);
            return stakes.TryGetValue(binding.PlayerId, out var gates) && gates.Values.Any(amount => amount > 0)
                ? HouseLeave.RefusedWhilePlaying
                : Left(binding);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return HouseLeave.RefusedWhilePlaying;
        }
    }

    /// <summary>
    /// The binding's watch is disposed already, and the narrator forgot it then; bets stay in their round. Unless this game
    /// answered its leave, the page lost its socket at the table: its place is kept (<see cref="XocDiaSevenGatesAway"/>).
    /// </summary>
    public void Detached(HouseRoomBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (!_left.Remove(binding) && TableOf(binding.RoomId) is { } table)
        {
            _away.Remember(binding.PlayerId, table);
        }
    }

    /// <summary>
    /// The table the player's page lost its socket at, in time — while the version plays. The generation-B wire's cmd 100 names no
    /// house room (its card socket is a slot's, SocketSession): the client joins the room it watched again itself.
    /// </summary>
    public long? AwayRoom(long playerId) =>
        _narrator.IsOpen && _away.TableOf(playerId) is { } table ? HouseRoomId.Of(_options.GameId, table) : null;

    private HouseLeave Left(HouseRoomBinding binding)
    {
        _left.AddOrUpdate(binding, binding);
        return HouseLeave.Left;
    }

    /// <summary>The room of a rid of the version's range, or null for one past the ten.</summary>
    internal int? TableOf(long roomId) =>
        HouseRoomId.Is(roomId) && HouseRoomId.GameOf(roomId) == _options.GameId && HouseRoomId.IndexOf(roomId) is var index && index < _options.Tables.Count
            ? index
            : null;

    /// <summary>The words of a bet refused, the family's (<see cref="XocDiaMessages"/>).</summary>
    internal static string Words(BetRefusal? refusal, long minimum) => refusal switch
    {
        BetRefusal.InsufficientFunds => XocDiaMessages.InsufficientFunds,
        BetRefusal.SessionEnded => XocDiaMessages.SessionEnded,
        BetRefusal.BelowMinimum => XocDiaMessages.BelowMinimum(minimum),
        BetRefusal.OverLimit => XocDiaMessages.OverLimit,
        BetRefusal.Malformed => XocDiaMessages.InvalidBet,
        _ => XocDiaMessages.BettingClosed,
    };
}

/// <summary>
/// 300, the rooms (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.1): a row each, as the card tables' rows are spelled
/// (<see cref="ServerFrames.TableList"/>) — <c>gid</c> the client's 9, <c>rid</c> of 2009's range, <c>b</c> its stake, <c>Mu</c> its seats
/// (9 a players' table; 1001 to 1004 a house room, the client's "bàn chung", in its paint order), <c>uC</c> who is at it — the players
/// on this host and the virtual table's guests —, <c>mM</c> its least money, <c>sid</c> the asking socket's server, no password, and
/// <c>jpa</c> on Phụng's row alone, while "Hũ Phụng" runs: the meter as last told there (TCX:45-55). While the version is closed, none.
/// </summary>
internal sealed class XocDiaSevenGatesTablesCommand(XocDiaSevenGatesNarrator narrator, XocDiaSevenGatesOptions options) : IHouseLobbyHandler
{
    public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Request.Reply(ServerFrames.TableList(!narrator.IsOpen ? [] : options.Tables.Select((table, index) => new TableRow(
            Inc: 0,
            GameId: XocDiaSevenGatesWire.GameId,
            RoomId: HouseRoomId.Of(options.GameId, index),
            Bet: table.Stake,
            ServerId: request.ServerId,
            MaxUsers: table.Seats,
            UserCount: narrator.PeopleAt(index),
            MinMoney: table.MinimumMoney,
            MinBuyIn: 0,
            MaxBuyIn: 0,
            HasPassword: false,
            IsBigTable: false,
            ChanModes: null,
            Jackpot: narrator.JackpotShown(index))))));

    /// <summary>Not served — not logged in, or over the lobby's budget: dropped, as the lobby drops a table list; the client asks again.</summary>
    public Closing? Refuse(HouseLobbyRequest request, Unserved why) => null;
}

/// <summary>
/// 307 (quick play: the players' table of the highest stake whose least money the player's gold covers) and 308 (the players' table
/// of the stake asked — none is made; the client asks it for a row of a stake whose tables are full, TableListRoomChongQuayNew.ts:299-341)
/// — ALWAYS answered, the client's overlay having no deadline: with the table (<c>ri</c>, the client's gid 9) on the asking socket's
/// server, or with the card tables' words — the game closed, a stake not served, a password, a gold below the table's least
/// (docs/cong/go88/HOP-DONG-XOC-DIA.md §2.2). A house room is never their answer: its row is joined by its rid.
/// </summary>
internal sealed class XocDiaSevenGatesTableCommand(long command, XocDiaSevenGatesNarrator narrator, BalanceReader balances, XocDiaSevenGatesOptions options) : IHouseLobbyHandler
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
        if (table is { } found && gold >= options.Of(found).MinimumMoney)
        {
            return XocDiaSevenGatesFrames.TableFound(command, HouseRoomId.Of(options.GameId, found), options.Of(found).Stake, options.Of(found).Seats, request.ServerId);
        }

        // The table asked for, or — a quick play no table's least money is covered for — the least of them.
        var refused = options.Of(table ?? 0);
        return ServerFrames.NoTable(command, TableWords.NeedsAtLeast(refused.MinimumMoney, refused.Stake));
    }

    /// <summary>The players' table of <paramref name="stake"/>, or null for a stake no players' table has.</summary>
    private int? IndexOf(long stake)
    {
        foreach (var table in options.PlayersTables)
        {
            if (options.Of(table).Stake == stake)
            {
                return table;
            }
        }

        return null;
    }

    /// <summary>The players' table of the highest stake whose least money <paramref name="gold"/> covers, or null for none.</summary>
    private int? HighestCovered(long gold)
    {
        int? highest = null;
        foreach (var table in options.PlayersTables)
        {
            if (gold >= options.Of(table).MinimumMoney && (highest is not { } found || options.Of(table).Stake > options.Of(found).Stake))
            {
                highest = table;
            }
        }

        return highest;
    }
}

/// <summary>
/// A bet on the round its table takes bets in, through the family's bet writer — ONE request, taken whole or refused whole:
/// <list type="bullet">
/// <item>900, <c>{eid, v}</c> — one chip, <c>v</c> the amount ADDED (XocDiaController.ts:1310-1326) —, answered with the bettor's own
///   900 (docs/cong/go88/HOP-DONG-XOC-DIA.md §6.1);</item>
/// <item>909, <c>{b:[{eid, v}]}</c> — "đặt lại" or "đặt x2", each gate once with what to ADD there (XocDiaController.ts:1236-1306) —, one
///   request of as many increments, answered with one 909 (§6.2): never a part of it taken.</item>
/// </list>
/// A gate the version does not take, an amount not above 0, a gate twice, an empty list — what the client never sends — is "Cược
/// không hợp lệ". A refusal is one error (cmd 1) in the family's words.
/// </summary>
internal sealed class XocDiaSevenGatesBetCommand(
    XocDiaSevenGatesNarrator narrator, XocDiaBetWriter writer, DatabaseWork database, XocDiaSevenGatesOptions options, bool rebet)
    : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        var table = HouseRoomId.IndexOf(request.Binding.RoomId);
        if (Read(request.Body) is not { } increments)
        {
            return request.Reply(XocDiaSevenGatesFrames.Error(XocDiaMessages.InvalidBet));
        }

        if (narrator.OpenRound(table) is not { } round)
        {
            return request.Reply(XocDiaSevenGatesFrames.Error(XocDiaMessages.BettingClosed));
        }

        var session = request.Session;
        var placement = await writer.PlaceAsync(round.Id, new BetRequest(Guid.NewGuid(), session.LoginId, session.PlayerId, increments));
        switch (placement.Answer)
        {
            case { Fate: XocDiaBetFate.Taken } taken:
                // Its gold after the batch, as the batch read it under lock; read now when the answer was its fate, read later.
                var gold = taken.Balance ?? (await database.BackgroundBalancesAsync([session.PlayerId], cancellationToken)).Single().Gold;
                return request.Reply(rebet
                    ? XocDiaSevenGatesFrames.Rebet(gold, [.. increments.Select(increment => new XocDiaSevenGatesStake(increment.GateId, increment.Amount))])
                    : XocDiaSevenGatesFrames.SelfBet(increments[0].GateId, increments[0].Amount, gold));

            case { Fate: XocDiaBetFate.Refused } refused:
                return request.Reply(XocDiaSevenGatesFrames.Error(XocDiaSevenGatesGame.Words(refused.Refusal, options.Of(table).MinimumStake)));

            default:
                if (placement.MayBeTaken && request.Binding.Watch is XocDiaSevenGatesWatcher watcher)
                {
                    // Taken or not, the table's snapshot says which: the socket is shown it as its next turn.
                    watcher.Stale();
                }

                return request.Reply(XocDiaSevenGatesFrames.Error(placement.MayBeTaken ? XocDiaMessages.Unknown : XocDiaMessages.Busy));
        }
    }

    /// <summary>Over the budget: "too fast", never dropped — the client keeps its chips on the gates until it is told.</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(XocDiaSevenGatesFrames.Error(XocDiaMessages.TooFast));

    /// <summary>The request's increments, by the order the client listed them — or null for anything the client never sends.</summary>
    private BetIncrement[]? Read(JsonObject body)
    {
        if (!rebet)
        {
            return TryIncrement(body, out var one) ? [one] : null;
        }

        if (body["b"] is not JsonArray bets || bets.Count == 0 || bets.Count > options.GateCount)
        {
            return null;
        }

        var increments = new List<BetIncrement>(bets.Count);
        foreach (var bet in bets)
        {
            if (bet is not JsonObject one || !TryIncrement(one, out var increment) || increments.Any(other => other.GateId == increment.GateId))
            {
                return null;
            }

            increments.Add(increment);
        }

        return [.. increments];
    }

    private bool TryIncrement(JsonObject body, out BetIncrement increment)
    {
        increment = default;
        if (!FrameValues.TryInteger(body["eid"], out var gate) || !options.Takes(gate)
            || !FrameValues.TryInteger(body["v"], out var amount) || amount <= 0)
        {
            return false;
        }

        increment = new BetIncrement((int)gate, amount);
        return true;
    }
}

/// <summary>
/// 915, <c>{pS, pI}</c> (XocDiaRequestHandler.ts:31-41): page <c>pI</c> of <c>pS</c> of the room's people, its asker first, then the
/// richest, and how many there are (docs/cong/go88/HOP-DONG-XOC-DIA.md §9). A page past the end — or a size or index the client never
/// sends — is empty; a body without them (the client's old form) is the first page of 50. Memory only.
/// </summary>
internal sealed class XocDiaSevenGatesListCommand(XocDiaSevenGatesNarrator narrator) : IHouseRoomCommandHandler
{
    public Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        var body = request.Body;
        long size = XocDiaSevenGatesWire.PageSize;
        long index = 0;
        var served = (body["pS"] is null || FrameValues.TryInteger(body["pS"], out size))
            && (body["pI"] is null || FrameValues.TryInteger(body["pI"], out index))
            && size is >= 1 and <= XocDiaSevenGatesWire.PageSize
            && index is >= 0 and <= int.MaxValue;
        var (page, total) = narrator.PeopleListed(
            HouseRoomId.IndexOf(request.Binding.RoomId), request.Session.PlayerId, (int)(served ? size : 1), (int)(served ? index : int.MaxValue));
        return Task.FromResult(request.Reply(XocDiaSevenGatesFrames.Players(page, total)));
    }
}

/// <summary>
/// 102, <c>{mgs}</c>: a line written at the table the socket is bound to. The narrator tells it to the table as <see cref="XocDiaLiveChat"/> lets it, and to its writer's own sockets in
/// every case. Nothing answers a line written. A line the client could not show as one line of text is dropped without a word; one
/// longer than the box is told back to its writer alone.
/// </summary>
internal sealed partial class XocDiaSevenGatesChatCommand(IXocDiaChat chat, DatabaseWork database) : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    /// <summary>The words a line too long is told back with.</summary>
    public const string ChatTooLong = "Không được chat quá dài!";

    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryText(request.Body["mgs"], out var written) || TaiXiu.TaiXiuChatCommand.Line(written) is not { } line)
        {
            return null;
        }

        var playerId = request.Session.PlayerId;
        if (line.Length > XocDiaSevenGatesWire.ChatLength)
        {
            return request.Reply(XocDiaSevenGatesFrames.Chat(playerId, ChatTooLong, request.Session.DisplayName));
        }

        var table = (short)HouseRoomId.IndexOf(request.Binding.RoomId);
        try
        {
            await database.BoundedAsync(
                async token =>
                {
                    await chat.PostAsync(table, playerId, line, token);
                    return true;
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // A line never costs its socket: whatever kept it from the database, its writer is told "busy".
            Log.PostFailed(request.Logger, ex);
            return request.Reply(XocDiaSevenGatesFrames.Error(XocDiaMessages.Busy));
        }

        return null;
    }

    /// <summary>Over the budget: "too fast".</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(XocDiaSevenGatesFrames.Error(XocDiaMessages.ChatTooFast));

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Xóc Đĩa (seven gates) chat line could not be written; its writer was told the system is busy")]
        public static partial void PostFailed(ILogger logger, Exception exception);
    }
}

/// <summary>
/// 916, <c>{}</c> — "Hũ Phụng"'s history (XocDiaRequestHandler.ts:22-27; docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"): at the Phoenix room while
/// the jackpot runs, its last <see cref="XocDiaSevenGatesWire.PopsShown"/> pops, newest first, each with its round, its gate, its amount, its
/// time in Asia/Ho_Chi_Minh and its largest shares; none anywhere else, nor when they cannot be read — ALWAYS answered: the client showed its
/// loading and hides it on the answer (XDC:232-233). Reads only.
/// </summary>
internal sealed class XocDiaSevenGatesJackpotHistoryCommand(XocDiaSevenGatesJackpot jackpot, DatabaseWork database, BusinessCalendar calendar) : IHouseRoomCommandHandler
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        IReadOnlyList<XocDiaSevenGatesPop> pops = [];
        if (jackpot.ShownAt(HouseRoomId.IndexOf(request.Binding.RoomId)))
        {
            try
            {
                pops =
                [
                    .. (await database.BoundedAsync(token => jackpot.PopsAsync(XocDiaSevenGatesWire.PopsShown, token), cancellationToken)).Select(item => new XocDiaSevenGatesPop(
                        item.Pop.Gn,
                        item.Pop.Gate,
                        item.Pop.Amount ?? 0,
                        calendar.LocalTimeOf(item.Pop.DecidedAt ?? item.Pop.AskedAt).DateTime,
                        [.. item.Winners.Select(winner => new XocDiaSevenGatesShare(winner.DisplayName, winner.Won))])),
                ];
            }
            catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
            {
                pops = [];
            }
        }

        return request.Reply(XocDiaSevenGatesFrames.JackpotHistory(pops));
    }
}
