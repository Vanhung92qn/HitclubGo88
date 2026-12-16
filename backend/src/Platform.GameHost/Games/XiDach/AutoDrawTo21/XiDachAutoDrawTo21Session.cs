using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Games.XiDach.AutoDrawTo21;

/// <summary>What every AutoDrawTo21 seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record XiDachAutoDrawTo21Services(
    XiDachRoundStore Store, ILedgerAccounts Ledger, DatabaseWork Database, XiDachAutoDrawTo21Narrator Narrator, IRandomSource Random, TimeProvider Time);

/// <summary>Xì Dách AutoDrawTo21 (2422) on the host's cc30 socket (<see cref="ICc30Game"/>, service "7994", the generation-B Ktek bundle).</summary>
internal sealed class XiDachAutoDrawTo21Game(XiDachAutoDrawTo21Services services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<XiDachAutoDrawTo21Session>();

    public string ServiceId => XiDachAutoDrawTo21Wire.ServiceId;

    /// <inheritdoc />
    public short GameId => XiDachVariants.AutoDrawTo21GameId;

    /// <summary>
    /// A seat — by a table's id or a quick join — and a bet of any gate, a cross bet too: refused to a person banned from the game (part B2, Q5).
    /// Every other request goes on — a round's draws and stand, leaving, the lobby.
    /// </summary>
    public static readonly FrozenSet<string> StakeRequests = new[]
    {
        XiDachAutoDrawTo21Wire.JoinTable,
        XiDachAutoDrawTo21Wire.QuickJoin,
        Cc30Wire.Bet,
        XiDachAutoDrawTo21Wire.SideBet,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlySet<string> Stakes => StakeRequests;

    /// <summary>
    /// The ban as the bundle shows one: <c>error-pushed</c> 0100, its "bị khoá" box (KI:277-278), whose OK leaves the game. The bundle has no
    /// box for words: the ban's are not shown.
    /// </summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(XiDachAutoDrawTo21Wire.Error, XiDachAutoDrawTo21Frames.Error(XiDachAutoDrawTo21Wire.Banned, commandId), XiDachAutoDrawTo21Wire.ServiceId);

    /// <summary>
    /// The login ended: <c>error-pushed</c> 0033 — the bundle does not hear <c>ep</c> (GN:375-381, L9), and reads 0033 as it comes (KNS:1036-1047).
    /// </summary>
    public void TellLoginEnded(Cc30Session socket) =>
        socket.SendPrivate(XiDachAutoDrawTo21Wire.Error, XiDachAutoDrawTo21Frames.Error(XiDachAutoDrawTo21Wire.LoginGone, null), XiDachAutoDrawTo21Wire.ServiceId);

    public ICc30Seat Seat(Cc30Session socket) => new XiDachAutoDrawTo21Session(socket, services, _logger);

    public void Offer(PlayerBalances balances) => services.Narrator.Offer(balances);
}

/// <summary>
/// AutoDrawTo21's part of one cc30 socket of a logged-in player (docs/cong/go88/HOP-DONG-XI-DACH.md §1.4–5): the lobby (the join, <c>glt</c>),
/// a table (its join by id or quick join, bets, side and cross bets, draws and stands, the auto-draw setting, chat) and leaving. Every command
/// is one transaction of the store; its answer goes after its COMMIT through the socket's watch — <c>state-update</c> naming the command, the
/// player frame the narrator tells — or as <c>error-pushed</c> naming it (every command is answered, L3).
/// </summary>
internal sealed partial class XiDachAutoDrawTo21Session : ICc30Seat
{
    private readonly Cc30Session _socket;
    private readonly XiDachAutoDrawTo21Services _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private XiDachAutoDrawTo21Watch? _watch;

    public XiDachAutoDrawTo21Session(Cc30Session socket, XiDachAutoDrawTo21Services services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(services);
        _socket = socket;
        _services = services;
        _logger = logger;
    }

    private long PlayerId => _socket.PlayerId;

    /// <summary>At a table.</summary>
    public bool Seated => CurrentWatch() is not null;

    /// <summary>The socket ended: the narrator forgets it. Its seat stays until it is swept, its money in the round played on.</summary>
    public void Released() => Unwatch();

    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        Cc30Wire.JoinGame => JoinGameAsync(commandId, stop),
        Cc30Wire.LatestState => LatestAsync(commandId, stop),
        XiDachAutoDrawTo21Wire.JoinTable => JoinTableAsync(data, commandId, quick: false, stop),
        XiDachAutoDrawTo21Wire.QuickJoin => JoinTableAsync(data, commandId, quick: true, stop),
        Cc30Wire.LeaveTable => LeaveAsync(commandId, stop),
        Cc30Wire.Bet => BetAsync(data, commandId, side: false, stop),
        XiDachAutoDrawTo21Wire.SideBet => BetAsync(data, commandId, side: true, stop),
        XiDachAutoDrawTo21Wire.Draw => DrawAsync(commandId, stop),
        XiDachAutoDrawTo21Wire.Stand => StandAsync(commandId, stop),
        XiDachAutoDrawTo21Wire.SetAutoDraw => SetAutoDrawAsync(data, commandId, stop),
        Cc30Wire.SendChat => ChatAsync(data),
        _ => Ignored(eventName),
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-join-game-result</c> (KNS:1287-1328): the player and the lobby's list; a player seated at a table goes straight back there,
    /// its table frame and player frame beside.
    /// </summary>
    private async Task JoinGameAsync(string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var tables = await ListAsync(stop);
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatTableAsync(PlayerId, token), stop);
        var read = seatedAt is { } table ? await ReadSeatedAsync(table, stop) : null;
        var avatar = Cc30Rest.AvatarOf(PlayerId);
        if (read is null)
        {
            _socket.SendPrivate(
                XiDachAutoDrawTo21Wire.JoinGameResult,
                XiDachAutoDrawTo21Frames.JoinGameResult(tables, _socket.UserId, _socket.DisplayName, avatar, wallet, null, commandId),
                XiDachAutoDrawTo21Wire.ServiceId);
            return;
        }

        var watch = await WatchAtAsync(read, wallet, stop);
        var tableId = XiDachAutoDrawTo21Wire.TableId(read.Table.Id);
        watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), commandId, new XiDachAutoDrawTo21Wrap(
            XiDachAutoDrawTo21Wire.JoinGameResult,
            (player, tableFrame) => XiDachAutoDrawTo21Frames.JoinGameResult(tables, _socket.UserId, _socket.DisplayName, avatar, wallet, (tableId, tableFrame, player), commandId)));
    }

    /// <summary><c>glt</c> ⇒ <c>multi-state-pushed</c> (KNS:529-550, 969-1010): at its table, the player frame and the table frame; otherwise the lobby.</summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatTableAsync(PlayerId, token), stop);
        if (seatedAt is { } table && await ReadSeatedAsync(table, stop) is { } read)
        {
            var watch = await WatchAtAsync(read, await WalletAsync(stop), stop);
            var tableId = XiDachAutoDrawTo21Wire.TableId(read.Table.Id);
            watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), commandId, new XiDachAutoDrawTo21Wrap(
                XiDachAutoDrawTo21Wire.MultiState,
                (player, tableFrame) => XiDachAutoDrawTo21Frames.MultiState(_socket.UserId, [], (tableId, tableFrame, player), commandId)));
            return;
        }

        Unwatch();
        _socket.SendPrivate(
            XiDachAutoDrawTo21Wire.MultiState, XiDachAutoDrawTo21Frames.MultiState(_socket.UserId, await ListAsync(stop), null, commandId), XiDachAutoDrawTo21Wire.ServiceId);
    }

    /// <summary>
    /// A table: by its id (<c>client-join-table-with-id-request</c> {tableId}, KNS:700-731), or the quick join (<c>client-quick-join-table-request</c>,
    /// no stake named, KNS:733-763) — a table whose entry the wallet holds with a seat free, the fullest, the smallest stake among those. Answered
    /// by <c>client-join-table-result</c> naming the command, or <c>error-pushed</c>: 0001 the wallet short of the entry, 0020 full, 0013 no such
    /// table, 0002 money in a round elsewhere, 0099 the game closed.
    /// </summary>
    private async Task JoinTableAsync(JsonObject data, string? commandId, bool quick, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        long table;
        if (quick)
        {
            var tables = await _services.Database.BoundedAsync(token => _services.Store.ReadPublicTablesAsync(token), stop);
            var reachable = tables.Where(listed => listed.Table.Entry <= wallet).ToList();
            if (reachable.Count == 0)
            {
                Refuse(commandId, XiDachAutoDrawTo21Wire.NotEnoughToSit);
                return;
            }

            if (reachable.Where(listed => listed.Seated < listed.Table.Capacity)
                    .OrderByDescending(listed => listed.Seated)
                    .ThenBy(listed => listed.Table.Stake)
                    .ThenBy(listed => listed.Table.Id)
                    .Select(listed => (long?)listed.Table.Id)
                    .FirstOrDefault() is not { } chosen)
            {
                Refuse(commandId, XiDachAutoDrawTo21Wire.TableFull);
                return;
            }

            table = chosen;
        }
        else if (!XiDachAutoDrawTo21Wire.TryParseTableId(Text(data, "tableId"), out table))
        {
            Refuse(commandId, XiDachAutoDrawTo21Wire.TableNotThere);
            return;
        }

        var (answer, _) = await _services.Database.BoundedAsync(token => _services.Store.SitAsync(table, PlayerId, wallet, token), stop);
        if (!answer.IsDone)
        {
            Refuse(commandId, answer.Refusal switch
            {
                XiDachRefusal.NotEnoughMoney => XiDachAutoDrawTo21Wire.NotEnoughToSit,
                XiDachRefusal.Full => XiDachAutoDrawTo21Wire.TableFull,
                XiDachRefusal.SwitchClosed => XiDachAutoDrawTo21Wire.Maintenance,
                XiDachRefusal.Elsewhere => XiDachAutoDrawTo21Wire.AlreadySeated,
                _ => XiDachAutoDrawTo21Wire.TableNotThere,
            });
            return;
        }

        _services.Narrator.Wake();
        var read = await ReadSeatedAsync(table, stop) ?? throw new InvalidOperationException($"Xi Dach: player {PlayerId} is not at table {table} it was just seated at.");
        var watch = await WatchAtAsync(read, wallet, stop);
        var tableId = XiDachAutoDrawTo21Wire.TableId(read.Table.Id);
        watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), commandId, new XiDachAutoDrawTo21Wrap(
            XiDachAutoDrawTo21Wire.JoinTableResult,
            (player, tableFrame) => XiDachAutoDrawTo21Frames.JoinTableResult(_socket.UserId, tableId, tableFrame, player, commandId)));
    }

    /// <summary>
    /// <c>client-leave-table-request</c> ⇒ <c>client-leave-table-result</c> (KNS:835-868): the client goes to its lobby and joins the game again
    /// for the list. Refused while the player's money is in the round: <c>error-pushed</c> 0015 — the client registers the leave, and sends it
    /// again once its actions offer it (DLG:118-130).
    /// </summary>
    private async Task LeaveAsync(string? commandId, CancellationToken stop)
    {
        var watch = CurrentWatch();
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatTableAsync(PlayerId, token), stop);
        if (seatedAt is { } table)
        {
            var left = false;
            if (watch is not null)
            {
                watch.Leaving = true;
            }

            try
            {
                var answer = await _services.Database.BoundedAsync(token => _services.Store.LeaveAsync(table, PlayerId, token), stop);
                if (!answer.IsDone)
                {
                    Refuse(commandId, XiDachAutoDrawTo21Wire.StillPlaying);
                    return;
                }

                left = true;
            }
            finally
            {
                if (!left && watch is not null)
                {
                    watch.Leaving = false;
                }
            }
        }

        Unwatch();
        _services.Narrator.Wake();
        _socket.SendPrivate(XiDachAutoDrawTo21Wire.LeaveTableResult, XiDachAutoDrawTo21Frames.LeaveTable(commandId), XiDachAutoDrawTo21Wire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // A table
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-betting-request</c> {betAmount, the main TOTAL; no gn} or <c>client-sidebetting-request</c> {bettingDetails, gn} (GS:585-651):
    /// taken whole or refused whole, answered after its commit with the state naming the command. A refusal the bundle has words for is
    /// <c>error-pushed</c>: 0026 the wallet short of what a double loss takes (the client's own check says the same, CMD:276-365), 0003 over
    /// a gate's most; any other — the betting over, a side bet of another round — is answered with the state, which shows why.
    /// </summary>
    private async Task BetAsync(JsonObject data, string? commandId, bool side, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, XiDachAutoDrawTo21Wire.TableNotThere);
            return;
        }

        var read = await ReadSeatedAsync(watch.TableId, stop);
        if (TryAsks(data, side, out var asks)
            && read?.Round is { Status: XiDachRoundStatus.Betting } round
            && !(Text(data, "gn") is { } gn && gn != XiDachAutoDrawTo21Frames.GameNumber(round.Gn)))
        {
            var order = new XiDachBetOrder(round.Id, watch.TableId, PlayerId, _socket.LoginId, commandId, asks);
            var answer = await _services.Database.BoundedAsync(token => _services.Store.PlaceBetsAsync(order, token), stop);
            if (!answer.IsDone && RefusalCode(answer) is { } code)
            {
                Refuse(commandId, code);
                return;
            }
        }

        await AnswerAsync(watch, commandId, stop);
    }

    /// <summary>
    /// <c>client-draw-card-request</c> (GS:150-179): a card for the player's hand. "Chống non" drew for it: 0039 (CFG:261-287). Any other refusal —
    /// the draws are over, the hand is done — is answered with the state, which shows why.
    /// </summary>
    private async Task DrawAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, XiDachAutoDrawTo21Wire.TableNotThere);
            return;
        }

        if (await ReadSeatedAsync(watch.TableId, stop) is { Round: { } round })
        {
            var answer = await _services.Database.BoundedAsync(token => _services.Store.DrawAsync(round.Id, PlayerId, 0, commandId, _services.Random, token), stop);
            if (answer.Refusal == XiDachRefusal.AutoDrawn)
            {
                Refuse(commandId, XiDachAutoDrawTo21Wire.AutoDrawn);
                return;
            }
        }

        await AnswerAsync(watch, commandId, stop);
    }

    /// <summary><c>client-stop-draw-card-request</c> — "Dằn", a stand (GS:180-209) — answered with the state naming the command.</summary>
    private async Task StandAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, XiDachAutoDrawTo21Wire.TableNotThere);
            return;
        }

        if (await ReadSeatedAsync(watch.TableId, stop) is { Round: { } round })
        {
            await _services.Database.BoundedAsync(token => _services.Store.StandAsync(round.Id, PlayerId, commandId, token), stop);
        }

        await AnswerAsync(watch, commandId, stop);
    }

    /// <summary>
    /// <c>client-setting-auto-draw-card-request</c> {enable, maxScore; off: no maxScore} (GS:551-583) ⇒ the state naming the command, its
    /// <c>adc</c> the setting as STORED: one the store refused (a score outside 16 to 21) is never told, nor kept in the watch's copy
    /// (CLAUDE.md rule 12) — the player's setting stands as it was (docs/cong/THIET-KE-XI-DACH-DOI-B.md §4, T6). Refused here, nothing
    /// written, the same way: a <c>maxScore</c> that is no whole number an int holds, or none with <c>enable</c> on — only off names none.
    /// </summary>
    private async Task SetAutoDrawAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var asked = data["enable"] is JsonValue on && on.TryGetValue<bool>(out var flag) && flag;
        int? askedScore = (data["maxScore"], Number(data, "maxScore")) switch
        {
            (null, _) when !asked => AutoDraw.LeastTarget,
            (_, { } number and >= int.MinValue and <= int.MaxValue) => (int)number,
            _ => null,
        };
        var written = askedScore is { } toWrite
            ? await _services.Database.BoundedAsync(token => _services.Store.SetAutoDrawAsync(PlayerId, asked, toWrite, token), stop)
            : null;
        var (enabled, score) = written is { IsDone: true }
            ? (asked, askedScore!.Value)
            : await _services.Database.BoundedAsync(token => _services.Store.ReadAutoDrawAsync(PlayerId, token), stop);
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, XiDachAutoDrawTo21Wire.TableNotThere);
            return;
        }

        watch.Viewer = watch.Viewer with { AutoDraw = enabled, AutoDrawScore = score };
        await AnswerAsync(watch, commandId, stop);
    }

    /// <summary>A chat line at most this often per socket (the client lets one through every 2.5 s, CFG:256-260), at most this long.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    public const int ChatMaxLength = 100;

    private long _lastChatAt;

    /// <summary>
    /// <c>chat-message</c> {chatServiceId "7994", groupId, content "&lt;externalId&gt;:::&lt;text&gt;"} (KNS:615-643, KI:580-587) to the table the
    /// socket watches, under the player's own id, at most <see cref="ChatMaxLength"/> characters and one every <see cref="ChatEvery"/>.
    /// </summary>
    private Task ChatAsync(JsonObject data)
    {
        var text = Platform.GameHost.Games.Xeng.XengSession.ChatLine(Text(data, "content"), _socket.UserId);
        var watch = CurrentWatch();
        lock (_lock)
        {
            if (watch is null || text is null || (_lastChatAt != 0 && _services.Time.GetElapsedTime(_lastChatAt) < ChatEvery))
            {
                return Task.CompletedTask;
            }

            _lastChatAt = _services.Time.GetTimestamp();
        }

        _services.Narrator.Chat(watch.TableId, PlayerId, _socket.DisplayName, text.Length > ChatMaxLength ? text[..ChatMaxLength] : text);
        return Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>After a command committed: the table read again, and the socket's state sent as the answer naming the command.</summary>
    private async Task AnswerAsync(XiDachAutoDrawTo21Watch watch, string commandId, CancellationToken stop)
    {
        _services.Narrator.Wake();
        if (await ReadSeatedAsync(watch.TableId, stop) is { } read)
        {
            watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), commandId);
            return;
        }

        // No longer at the table: the client goes to its lobby (DLG:115-117).
        Refuse(commandId, XiDachAutoDrawTo21Wire.TableNotThere);
    }

    /// <summary>The bundle's word for a refused bet, if it has one.</summary>
    private static string? RefusalCode(XiDachAnswer answer) => answer.Rule switch
    {
        BetRefusal.KeepForDoubleLoss or BetRefusal.NotEnoughMoney => XiDachAutoDrawTo21Wire.KeepForDoubleLoss,
        BetRefusal.TooLarge => XiDachAutoDrawTo21Wire.OverLimit,
        _ => null,
    };

    /// <summary><c>error-pushed</c> naming the command: the client reads its last element (KI:264-272), and stops waiting on the command (KNS:402-413).</summary>
    private void Refuse(string? commandId, string code) =>
        _socket.SendPrivate(XiDachAutoDrawTo21Wire.Error, XiDachAutoDrawTo21Frames.Error(code, commandId), XiDachAutoDrawTo21Wire.ServiceId);

    /// <summary>The table read whole, when this player sits there.</summary>
    private async Task<XiDachTableRead?> ReadSeatedAsync(long tableId, CancellationToken stop)
    {
        var read = await _services.Database.BoundedAsync(token => _services.Store.ReadTableAsync(tableId, token), stop);
        return read is not null && read.Seats.Any(seat => seat.PlayerId == PlayerId) ? read : null;
    }

    /// <summary>The socket's watch of the table <paramref name="read"/> shows it seated at, made from that read when it has none there.</summary>
    private async Task<XiDachAutoDrawTo21Watch> WatchAtAsync(XiDachTableRead read, long wallet, CancellationToken stop)
    {
        lock (_lock)
        {
            if (_watch is { Gone: false } kept && kept.TableId == read.Table.Id)
            {
                kept.Wallet = wallet;
                return kept;
            }
        }

        Unwatch();
        var (enabled, score) = await _services.Database.BoundedAsync(token => _services.Store.ReadAutoDrawAsync(PlayerId, token), stop);
        var viewer = new XiDachAutoDrawTo21Viewer(PlayerId, _socket.DisplayName, Cc30Rest.AvatarOf(PlayerId), wallet, enabled, score);
        var watch = new XiDachAutoDrawTo21Watch(_socket, read.Table.Id, viewer, read.Clock);
        lock (_lock)
        {
            _watch = watch;
        }

        _services.Narrator.Watch(watch);
        return watch;
    }

    private void Unwatch()
    {
        XiDachAutoDrawTo21Watch? watch;
        lock (_lock)
        {
            watch = _watch;
            _watch = null;
        }

        if (watch is not null)
        {
            _services.Narrator.Unwatch(watch);
        }
    }

    /// <summary>The socket's watch — none once the table sent the player away.</summary>
    private XiDachAutoDrawTo21Watch? CurrentWatch()
    {
        lock (_lock)
        {
            return _watch is { Gone: false } watch ? watch : null;
        }
    }

    /// <summary>The lobby's list (<c>tl</c>): every table of the version, its seats taken.</summary>
    private async Task<IReadOnlyList<XiDachAutoDrawTo21ListedTable>> ListAsync(CancellationToken stop)
    {
        var tables = await _services.Database.BoundedAsync(token => _services.Store.ReadPublicTablesAsync(token), stop);
        return [.. tables.Select(listed => XiDachAutoDrawTo21View.Listed(listed.Table, listed.Seated))];
    }

    private async Task<long> WalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        return _socket.Own(balances)?.Gold ?? throw new InvalidOperationException($"Player {PlayerId} has no balances.");
    }

    /// <summary>
    /// A bet's asks (GS:585-651, IDX:110-134): the main total, or the side details — type 1 the dealer's pair, type 2 the own pair, type 2 with
    /// an <c>externalId</c> a cross bet on that player. False for a request the client does not send.
    /// </summary>
    private static bool TryAsks(JsonObject data, bool side, out IReadOnlyList<BetAsk> asks)
    {
        asks = [];
        if (!side)
        {
            if (Number(data, "betAmount") is not { } total)
            {
                return false;
            }

            asks = [new BetAsk(BetGate.Main, 0, 0, total)];
            return true;
        }

        if (data["bettingDetails"] is not JsonArray details || details.Count is 0 or > XiDachRoundStore.MostAsks)
        {
            return false;
        }

        var list = new List<BetAsk>();
        foreach (var detail in details)
        {
            if (detail is not JsonObject one || Number(one, "betAmount") is not { } total)
            {
                return false;
            }

            var target = Number(one, "externalId");
            switch (Number(one, "type"))
            {
                case XiDachAutoDrawTo21Wire.DealerPairGate when target is null:
                    list.Add(new BetAsk(BetGate.DealerPair, 0, 0, total));
                    break;
                case XiDachAutoDrawTo21Wire.PlayerPairGate when target is null:
                    list.Add(new BetAsk(BetGate.PlayerPair, 0, 0, total));
                    break;
                case XiDachAutoDrawTo21Wire.PlayerPairGate when target is > 0:
                    list.Add(new BetAsk(BetGate.Cross, 0, target.Value, total));
                    break;
                default:
                    return false;
            }
        }

        asks = list;
        return true;
    }

    /// <summary>A request's whole number — written as a number, or as its digits — or null.</summary>
    private static long? Number(JsonObject data, string key) => data[key] switch
    {
        JsonValue value when value.TryGetValue<long>(out var whole) => whole,
        JsonValue value when value.TryGetValue<double>(out var real) && real == Math.Floor(real) && Math.Abs(real) < 9e15 => (long)real,
        JsonValue value when value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static string? Text(JsonObject data, string key) => Cc30Session.Text(data, key);

    private Task Ignored(string eventName)
    {
        Log.Ignored(_logger, eventName);
        return Task.CompletedTask;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Debug, Message = "Xi Dach AutoDrawTo21 request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
