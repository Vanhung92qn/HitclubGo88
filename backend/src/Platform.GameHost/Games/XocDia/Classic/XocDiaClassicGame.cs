using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Games.XocDia;
using Platform.Core.Identity;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.House;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Games.XocDia.Classic;

/// <summary>
/// A version of the classic Xóc Đĩa on zone "Simms" (docs/HOP-DONG-XOC-DIA.md §11; docs/HOP-DONG-PHONG-NHA.md): its six tables house
/// rooms of the lobby's socket, of the version's gid's range (gid 9's for Sunwin's). The lobby's 300 lists the tables, 307 and 308
/// answer one of them (owner, 2026-10-16: fixed tables, none made); a join binds the socket to a table, whose narrator tells it the
/// rounds (<see cref="XocDiaClassicNarrator"/>); a bet (900) on one of the version's gates goes through the family's bet writer, a
/// chat line (102) to the table's chat. The words a player reads are the card tables' where the thing said is the same
/// (<see cref="TableWords"/>), the family's for a bet (<see cref="XocDiaMessages"/>).
/// </summary>
internal sealed class XocDiaClassicGame : IHouseRoomGame
{
    /// <summary>
    /// Bets per player: 20 at once, then one more every 100 ms, as Tứ Linh's. The client sends a 900 for every chip clicked, and
    /// "đặt lại" / "x2" one for every gate of the last round at once (XocDiaFullScreenGameView.ts:417-447). Over it, "too fast".
    /// </summary>
    public static readonly RequestBudget Bets = new("xocdia classic bets", 20, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Chat lines per player: 2 at once, then one every 3 s, as Tứ Linh's and Tài Xỉu's. Over it, "too fast".</summary>
    public static readonly RequestBudget Chat = new("xocdia classic chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    private readonly XocDiaClassicNarrator _narrator;
    private readonly IXocDiaRoundStore _store;
    private readonly DatabaseWork _database;
    private readonly BalanceReader _balances;
    private readonly XocDiaSevenGatesOptions _options;
    private readonly XocDiaSevenGatesAway _away;

    // The bindings this game answered "left" for: their socket's end that follows is a leave, never a place to keep.
    private readonly ConditionalWeakTable<HouseRoomBinding, object> _left = [];

    public XocDiaClassicGame(
        XocDiaClassicNarrator narrator,
        XocDiaBetWriter writer,
        IXocDiaRoundStore store,
        IXocDiaChat chat,
        DatabaseWork database,
        BalanceReader balances,
        XocDiaSevenGatesOptions options,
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
            new(TableWire.TableList, new XocDiaClassicTablesCommand(narrator, options)),
            new(TableWire.QuickPlay, new XocDiaClassicTableCommand(TableWire.QuickPlay, narrator, balances, options)),
            new(TableWire.CreateTable, new XocDiaClassicTableCommand(TableWire.CreateTable, narrator, balances, options)),
        ];
        Commands =
        [
            new(XocDiaClassicWire.SelfBet, QueueClass.Ordered, Bets, new XocDiaClassicBetCommand(narrator, writer, database, options), Stakes: true),
            new(TableWire.Chat, QueueClass.Droppable, Chat, new XocDiaClassicChatCommand(chat, database), Chat: XocDiaClassicFrames.Error),
        ];
    }

    /// <summary>The version's canonical gid: its rooms are of its range (docs/HOP-DONG-PHONG-NHA.md §2).</summary>
    public long GameId => _options.GameId;

    public IReadOnlyList<HouseLobbyCommand> Lobby { get; }

    public IReadOnlyList<HouseRoomCommand> Commands { get; }

    /// <summary>
    /// A join of one of the six tables: refused while the version is closed, or for a player whose gold is below the table's least
    /// money (<c>mM</c> of its row) — the card tables' words — unless it joins back the table its page lost the socket at
    /// (<see cref="XocDiaSevenGatesAway"/>); otherwise the socket watches the table, its first turn the snapshot.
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

        if (!_away.TakeBack(request.Session.PlayerId, table))
        {
            var options = _options.Of(table);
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
    /// A leave: refused while the player has a bet in its table's round whose money is not done — the client only asks once the
    /// round is over (XocDiaFullScreenGameView.ts:557-559), so this answers a page that did not wait. A read that fails refuses
    /// too: the player stays, and asks again.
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

    /// <summary>The table the player's page lost its socket at, in time — while the version plays: cmd 100 sends the page back to it.</summary>
    public long? AwayRoom(long playerId) =>
        _narrator.IsOpen && _away.TableOf(playerId) is { } table ? HouseRoomId.Of(_options.GameId, table) : null;

    private HouseLeave Left(HouseRoomBinding binding)
    {
        _left.AddOrUpdate(binding, binding);
        return HouseLeave.Left;
    }

    /// <summary>The table of a rid of the version's range, or null for one past the six.</summary>
    internal int? TableOf(long roomId) =>
        HouseRoomId.Is(roomId) && HouseRoomId.GameOf(roomId) == _options.GameId && HouseRoomId.IndexOf(roomId) is var index && index < _options.Tables.Count
            ? index
            : null;
}

/// <summary>
/// 300, the tables (TableListView.ts:298-313): a row each, as the card tables' rows are spelled (<see cref="ServerFrames.TableList"/>)
/// — <c>b</c> its stake, <c>mM</c> its least money, <c>Mu</c> 50, <c>uC</c> who is at it — the players on this host and the virtual
/// table's guests, 50 at the most: the client shows it as "uC/Mu" and a bar (TableItemView.ts:120-127) — <c>sid</c> the asking
/// socket's server, no password. The client adds a "create" row for each stake itself (TableListView.ts:353-387). While the version
/// is closed, none: as the lobby answers a game without tables — the game's icon is in the client's list already, and a closed game
/// shows no table.
/// </summary>
internal sealed class XocDiaClassicTablesCommand(XocDiaClassicNarrator narrator, XocDiaSevenGatesOptions options) : IHouseLobbyHandler
{
    public Task<Closing?> HandleAsync(HouseLobbyRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Request.Reply(ServerFrames.TableList(!narrator.IsOpen ? [] : options.Tables.Select((table, index) => new TableRow(
            Inc: 0,
            // The client's gid on Sunwin's wire, the room of the version's range.
            GameId: XocDiaClassicWire.GameId,
            RoomId: HouseRoomId.Of(options.GameId, index),
            Bet: table.Stake,
            ServerId: request.ServerId,
            MaxUsers: XocDiaClassicWire.Seats,
            UserCount: Math.Min(narrator.PeopleAt(index), XocDiaClassicWire.Seats),
            MinMoney: table.MinimumMoney,
            MinBuyIn: 0,
            MaxBuyIn: 0,
            HasPassword: false,
            IsBigTable: false,
            ChanModes: null)))));

    /// <summary>Not served — not logged in, or over the lobby's budget: dropped, as the lobby drops a table list; the client asks again in 5 s.</summary>
    public Closing? Refuse(HouseLobbyRequest request, Unserved why) => null;
}

/// <summary>
/// 307 (quick play: the table of the highest stake whose least money the player's gold covers) and 308 (a new table: the table of
/// the stake asked — none is made, owner 2026-10-16) — ALWAYS answered, the client's overlay having no deadline: with the table
/// (<c>ri</c>) on the asking socket's server, or with the card tables' words — the game closed (b), a stake not served (c), a
/// password (f), a gold below the table's least (a).
/// </summary>
internal sealed class XocDiaClassicTableCommand(long command, XocDiaClassicNarrator narrator, BalanceReader balances, XocDiaSevenGatesOptions options) : IHouseLobbyHandler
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
            if (!FrameValues.TryInteger(body["b"], out var stake) || XocDiaClassicWire.Stakes.IndexOf(stake) is var index && index < 0)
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
            return XocDiaClassicFrames.TableFound(command, found, request.ServerId);
        }

        // The table asked for, or — a quick play no table's least money is covered for — the least of them.
        var refused = options.Of(table ?? 0);
        return ServerFrames.NoTable(command, TableWords.NeedsAtLeast(refused.MinimumMoney, refused.Stake));
    }

    /// <summary>The table of the highest stake whose least money <paramref name="gold"/> covers, or null for none.</summary>
    private int? HighestCovered(long gold)
    {
        for (var table = options.Tables.Count - 1; table >= 0; table--)
        {
            if (gold >= options.Of(table).MinimumMoney)
            {
                return table;
            }
        }

        return null;
    }
}

/// <summary>
/// 900, <c>{eid, v}</c> — one chip, <c>v</c> the amount ADDED (as Tứ Linh's) — on the round its table takes bets in, through the
/// family's bet writer. Answered with the bettor's own 900, or the family's words (cmd 1). A <c>v</c> of 0 — "đặt lại" and "x2"
/// send one for every gate of the last round, 0 included —, a gate the version's tables do not take (<see cref="XocDiaVariant.Takes"/>:
/// Sấp Đôi, eid 6, at Sunwin's six-gate tables) and anything the client never sends are answered "Cược không hợp lệ", the one
/// error the client does not toast.
/// </summary>
internal sealed class XocDiaClassicBetCommand(XocDiaClassicNarrator narrator, XocDiaBetWriter writer, DatabaseWork database, XocDiaSevenGatesOptions options)
    : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        var table = HouseRoomId.IndexOf(request.Binding.RoomId);
        if (!FrameValues.TryInteger(request.Body["eid"], out var gate) || !options.Takes(gate)
            || !FrameValues.TryInteger(request.Body["v"], out var amount) || amount <= 0)
        {
            return request.Reply(XocDiaClassicFrames.InvalidBet());
        }

        if (narrator.OpenRound(table) is not { } round)
        {
            return request.Reply(XocDiaClassicFrames.Error(XocDiaMessages.BettingClosed));
        }

        var session = request.Session;
        var placement = await writer.PlaceAsync(round.Id, new BetRequest(Guid.NewGuid(), session.LoginId, session.PlayerId, [new BetIncrement((int)gate, amount)]));
        switch (placement.Answer)
        {
            case { Fate: XocDiaBetFate.Taken } taken:
                // Its gold after the batch, as the batch read it under lock; read now when the answer was its fate, read later.
                var gold = taken.Balance ?? (await database.BackgroundBalancesAsync([session.PlayerId], cancellationToken)).Single().Gold;
                return request.Reply(XocDiaClassicFrames.SelfBet((int)gate, amount, gold));

            case { Fate: XocDiaBetFate.Refused } refused:
                return request.Reply(XocDiaClassicFrames.Error(Words(refused.Refusal, options.Of(table).MinimumStake)));

            default:
                if (placement.MayBeTaken && request.Binding.Watch is XocDiaClassicWatcher watcher)
                {
                    // Taken or not, the table's snapshot says which: the socket is shown it as its next turn.
                    watcher.Stale();
                }

                return request.Reply(XocDiaClassicFrames.Error(placement.MayBeTaken ? XocDiaMessages.Unknown : XocDiaMessages.Busy));
        }
    }

    /// <summary>Over the budget: "too fast", never dropped — the client keeps its chip on the gate until it is told.</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(XocDiaClassicFrames.Error(XocDiaMessages.TooFast));

    private static string Words(BetRefusal? refusal, long minimum) => refusal switch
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
/// 102, <c>{mgs}</c>: a line written at the table the socket is bound to. The narrator tells it to the table — a bubble over its
/// writer — as <see cref="XocDiaLiveChat"/> lets it, and to its writer's own sockets in every case. Nothing answers a line
/// written. A line the client could not show as one line of text is dropped without a word, as Tài Xỉu's
/// (<see cref="TaiXiu.TaiXiuChatCommand.Line"/>); one longer than the client's box is told back to its writer alone, in the
/// client's own words (<see cref="XocDiaClassicWire.ChatTooLong"/>). The balance of 20,000 the client asks before it sends
/// (XocDiaFullScreenGameView.ts:695-697) it checks itself, as every game's client does.
/// </summary>
internal sealed partial class XocDiaClassicChatCommand(IXocDiaChat chat, DatabaseWork database) : IHouseRoomCommandHandler, IHouseRoomCommandRefusal
{
    public async Task<Closing?> HandleAsync(HouseRoomRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryText(request.Body["mgs"], out var written) || TaiXiu.TaiXiuChatCommand.Line(written) is not { } line)
        {
            return null;
        }

        var playerId = request.Session.PlayerId;
        if (line.Length > XocDiaClassicWire.ChatLength)
        {
            return request.Reply(XocDiaClassicFrames.Chat(playerId, XocDiaClassicWire.ChatTooLong));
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
            return request.Reply(XocDiaClassicFrames.Error(XocDiaMessages.Busy));
        }

        return null;
    }

    /// <summary>Over the budget: "too fast".</summary>
    public Closing? Refuse(HouseRoomRequest request) => request.Reply(XocDiaClassicFrames.Error(XocDiaMessages.ChatTooFast));

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "A Xóc Đĩa (classic) chat line could not be written; its writer was told the system is busy")]
        public static partial void PostFailed(ILogger logger, Exception exception);
    }
}
