using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Cc30;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>What every Xì Dách seat of the host shares; what is no game's is the socket's (<see cref="Cc30Services"/>).</summary>
internal sealed record XiDachServices(XiDachRoundStore Store, ILedgerAccounts Ledger, DatabaseWork Database, XiDachNarrator Narrator, IRandomSource Random, TimeProvider Time);

/// <summary>Xì Hoàng Gia on the host's cc30 socket (<see cref="ICc30Game"/>, service "3966").</summary>
internal sealed class XiDachGame(XiDachServices services, ILoggerFactory loggers) : ICc30Game
{
    private readonly ILogger _logger = loggers.CreateLogger<XiDachSession>();

    public string ServiceId => XiDachWire.ServiceId;

    /// <inheritdoc />
    public short GameId => XiDachHosting.GameId;

    /// <summary>
    /// A seat (solo or public), a bet of any gate (a cross bet too), a solo table's next round: refused to a person banned from the game (part B2, Q5).
    /// Every other request goes on — a round's draws and stand, and the confirm of bets already placed.
    /// </summary>
    public static readonly FrozenSet<string> StakeRequests = new[]
    {
        XiDachWire.JoinSolo,
        XiDachWire.JoinTable,
        XiDachWire.QuickPlay,
        XiDachWire.PlayAgain,
        XiDachWire.SoloBet,
        XiDachWire.SoloSideBet,
        Cc30Wire.Bet,
        XiDachWire.SideBet,
        XiDachWire.NextGame,
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public IReadOnlySet<string> Stakes => StakeRequests;

    /// <summary>Xì Dách's error shows its words (2021, metaData.msg): the ban said as it is.</summary>
    public void RefuseBanned(Cc30Session socket, string? commandId, string words) =>
        socket.SendPrivate(XiDachWire.Error, XiDachFrames.Error(XiDachWire.Message, commandId, words), XiDachWire.ServiceId);

    /// <summary>A chat ban said as Xì Dách's error says words (2021): the writer reads it, the table nothing.</summary>
    public void RefuseChat(Cc30Session socket, string? commandId, string words) => RefuseBanned(socket, commandId, words);

    public ICc30Seat Seat(Cc30Session socket) => new XiDachSession(socket, services, _logger);

    public void Offer(PlayerBalances balances) => services.Narrator.Offer(balances);
}

/// <summary>
/// Xì Dách's part of one cc30 socket of a logged-in player (docs/HOP-DONG-XI-HOANG-GIA.md §4–5): the lobby (the join, <c>uwi</c>), a solo
/// table (its join, bets, "Bắt đầu", draws and stands, "Ván mới", the auto-draw setting), <c>glt</c> and leaving. Every command is one
/// transaction of the store, and its answer is sent after its COMMIT through the socket's watch — the same frame the narrator tells,
/// naming the command. The public tables come with step F of the plan.
/// </summary>
internal sealed partial class XiDachSession : ICc30Seat
{
    private readonly Cc30Session _socket;
    private readonly XiDachServices _services;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private XiDachWatch? _watch;

    public XiDachSession(Cc30Session socket, XiDachServices services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(services);
        _socket = socket;
        _services = services;
        _logger = logger;
    }

    private long PlayerId => _socket.PlayerId;

    /// <summary>At a table: its token is renewed while it is.</summary>
    public bool Seated
    {
        get
        {
            lock (_lock)
            {
                return _watch is not null;
            }
        }
    }

    /// <summary>The socket ended: the narrator forgets it. Its seat stays until it is swept, its money in the round played on.</summary>
    public void Released() => Unwatch();

    public Task HandleAsync(string eventName, JsonObject data, string? commandId, CancellationToken stop) => eventName switch
    {
        Cc30Wire.JoinGame => JoinGameAsync(commandId, stop),
        Cc30Wire.LatestState => LatestAsync(commandId, stop),
        XiDachWire.WalletInfo => QuickPlayAsync(commandId, stop),
        XiDachWire.JoinSolo => JoinSoloAsync(commandId, stop),
        Cc30Wire.LeaveTable => LeaveAsync(commandId, stop),
        XiDachWire.SoloBet => SoloBetAsync(data, commandId, XiDachWire.SoloBetResult, stop),
        XiDachWire.SoloSideBet => SoloBetAsync(data, commandId, XiDachWire.SoloSideBetResult, stop),
        XiDachWire.ConfirmBet => ConfirmAsync(commandId, stop),
        XiDachWire.NextGame => NextGameAsync(commandId, stop),
        XiDachWire.SoloDraw => DrawAsync(data, commandId, stop),
        XiDachWire.Stand => StandAsync(commandId, stop),
        XiDachWire.SetAutoDraw => SetAutoDrawAsync(data, commandId, stop),
        Cc30Wire.ReadChat => ReadChatAsync(stop),
        Cc30Wire.SendChat => ChatAsync(data),
        XiDachWire.JoinTable => JoinPublicAsync(data, commandId, byLevel: false, stop),
        XiDachWire.QuickPlay or XiDachWire.PlayAgain => JoinPublicAsync(data, commandId, byLevel: true, stop),
        Cc30Wire.Bet => PublicBetAsync(data, commandId, side: false, stop),
        XiDachWire.SideBet => PublicBetAsync(data, commandId, side: true, stop),
        XiDachWire.Draw => DrawAsync(data, commandId, stop),
        _ => Ignored(eventName),
    };

    // ---------------------------------------------------------------------------------------------------------------------
    // The lobby
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>client-join-game-result</c> (GS:201-226): the lobby, or — the player sits at its solo table — straight to it, its state beside. The
    /// socket's token is renewed (the client may have come with one near its end).
    /// </summary>
    private async Task JoinGameAsync(string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var room = await RoomAsync(wallet, stop);
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatTableAsync(PlayerId, token), stop);
        var read = seatedAt is { } table ? await ReadSeatedAsync(table, stop) : null;
        if (read is null)
        {
            _socket.SendPrivate(
                XiDachWire.JoinGameResult,
                XiDachFrames.JoinGameResult(room, _socket.UserId, _socket.DisplayName, Cc30Rest.AvatarOf(PlayerId), wallet, null, commandId),
                XiDachWire.ServiceId);
            return;
        }

        var watch = await WatchAtAsync(read, wallet, stop);
        watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), XiDachWire.JoinGameResult, commandId, (player, phase) => XiDachFrames.JoinGameResult(
            room,
            _socket.UserId,
            _socket.DisplayName,
            Cc30Rest.AvatarOf(PlayerId),
            wallet,
            (XiDachWire.TableId(read.Table.Id), player, TableFrame(read, phase)),
            commandId));
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary><c>glt</c> ⇒ <c>mst</c> (GS:1139-1198): at its table, the player's state and the table; otherwise the lobby.</summary>
    private async Task LatestAsync(string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var room = await RoomAsync(wallet, stop);
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatTableAsync(PlayerId, token), stop);
        if (seatedAt is { } table && await ReadSeatedAsync(table, stop) is { } read)
        {
            var watch = await WatchAtAsync(read, wallet, stop);
            watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), XiDachWire.MultiState, commandId, (player, phase) =>
                XiDachFrames.MultiState(_socket.UserId, room, (XiDachWire.TableId(read.Table.Id), player, TableFrame(read, phase)), commandId));
            await _socket.RenewTokenAsync(stop);
            return;
        }

        Unwatch();
        _socket.SendPrivate(XiDachWire.MultiState, XiDachFrames.MultiState(_socket.UserId, room, null, commandId), XiDachWire.ServiceId);
    }

    /// <summary><c>uwi</c> ⇒ <c>qpr</c> (GS:1236-1259): the quick play button's level for the wallet now.</summary>
    private async Task QuickPlayAsync(string? commandId, CancellationToken stop)
    {
        var room = await RoomAsync(await WalletAsync(stop), stop);
        _socket.SendPrivate(XiDachWire.QuickPlayResult, XiDachFrames.QuickPlay(room.QuickPlay, commandId), XiDachWire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // A solo table
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>join-private-table</c> (GS:1261-1272, 1302-1332): the player's solo table, made at its first visit, and a seat there — answered by a
    /// private <c>jtr</c> naming the command. The driver opens its round once the seat is there.
    /// </summary>
    private async Task JoinSoloAsync(string? commandId, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        var table = await _services.Database.BoundedAsync(token => _services.Store.EnsureSoloTableAsync(PlayerId, token), stop);
        var (answer, _) = await _services.Database.BoundedAsync(token => _services.Store.SitAsync(table, PlayerId, wallet, token), stop);
        if (!answer.IsDone)
        {
            RefuseSaying(commandId, answer.Refusal switch
            {
                XiDachRefusal.NotEnoughMoney => XiDachWire.NotEnoughToPlay,
                XiDachRefusal.SwitchClosed => Cc30Wire.ServerMaintain,
                _ => XiDachWire.Message,
            }, answer.Refusal == XiDachRefusal.Elsewhere ? ElsewhereWords : null);
            return;
        }

        await SeatedAsync(table, wallet, commandId, stop);
    }

    /// <summary>
    /// A public table: by its id (<c>client-join-table-with-id-request</c> {tableId}, RI:108-120), or by a level (<c>cqpr</c> / <c>pag</c>
    /// {betAmount}, GS:1206-1234) - the table of that stake with the most players and a seat free. Answered by <c>jtr</c> naming the command;
    /// a full table by 2021 and its words (DIR:185-256).
    /// </summary>
    private async Task JoinPublicAsync(JsonObject data, string? commandId, bool byLevel, CancellationToken stop)
    {
        var wallet = await WalletAsync(stop);
        long? table = null;
        if (byLevel)
        {
            var stake = Number(data, "betAmount");
            var tables = await _services.Database.BoundedAsync(token => _services.Store.ReadPublicTablesAsync(token), stop);
            table = tables
                .Where(listed => listed.Table.Stake == stake && listed.Seated < listed.Table.Capacity)
                .OrderByDescending(listed => listed.Seated)
                .ThenBy(listed => listed.Table.Id)
                .Select(listed => (long?)listed.Table.Id)
                .FirstOrDefault();
        }
        else if (XiDachWire.TryParseTableId(Text(data, "tableId"), out var named))
        {
            table = named;
        }

        if (table is not { } chosen)
        {
            RefuseSaying(commandId, XiDachWire.Message, FullWords);
            return;
        }

        var (answer, _) = await _services.Database.BoundedAsync(token => _services.Store.SitAsync(chosen, PlayerId, wallet, token), stop);
        if (!answer.IsDone)
        {
            RefuseSaying(commandId, answer.Refusal switch
            {
                XiDachRefusal.NotEnoughMoney => XiDachWire.NotEnoughToPlay,
                XiDachRefusal.SwitchClosed => Cc30Wire.ServerMaintain,
                _ => XiDachWire.Message,
            }, answer.Refusal switch
            {
                XiDachRefusal.Elsewhere => ElsewhereWords,
                XiDachRefusal.Full or XiDachRefusal.BadRequest => FullWords,
                _ => null,
            });
            return;
        }

        await SeatedAsync(chosen, wallet, commandId, stop);
    }

    /// <summary>Just seated at <paramref name="table"/>: the socket watches it, and is told it as <c>jtr</c> naming the command (GS:625-647).</summary>
    private async Task SeatedAsync(long table, long wallet, string? commandId, CancellationToken stop)
    {
        _services.Narrator.Wake();
        var read = await ReadSeatedAsync(table, stop) ?? throw new InvalidOperationException($"Xi Dach: player {PlayerId} is not at table {table} it was just seated at.");
        var watch = await WatchAtAsync(read, wallet, stop);
        watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), XiDachWire.JoinTableResult, commandId, (player, phase) =>
            XiDachFrames.JoinTableResult(_socket.UserId, XiDachWire.TableId(read.Table.Id), player, TableFrame(read, phase), commandId));
        await _socket.RenewTokenAsync(stop);
    }

    /// <summary>
    /// A public table's bets (GS:442-538): <c>client-betting-request</c> {betAmount} the main TOTAL; <c>client-sidebetting-request</c>
    /// {bettingDetails: [{type 1 the dealer's pair | 2 the own pair, betAmount}]}, a cross bet the type 2 detail naming its target's
    /// <c>externalId</c>. Answered as a solo bet is, by <c>state-updated</c> naming the command.
    /// </summary>
    private async Task PublicBetAsync(JsonObject data, string? commandId, bool side, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null || !TryPublicAsks(data, side, out var asks))
        {
            Refuse(commandId, XiDachWire.BetFailed);
            return;
        }

        await BetAsync(watch, data, commandId, asks, XiDachWire.StateUpdated, stop);
    }

    /// <summary><c>client-leave-table-request</c> ⇒ <c>ltb</c> with the lobby (BBS:184-195) — refused while the player's money is in the round.</summary>
    private async Task LeaveAsync(string? commandId, CancellationToken stop)
    {
        var seatedAt = await _services.Database.BoundedAsync(token => _services.Store.ReadSeatTableAsync(PlayerId, token), stop);
        if (seatedAt is { } table)
        {
            var answer = await _services.Database.BoundedAsync(token => _services.Store.LeaveAsync(table, PlayerId, token), stop);
            if (!answer.IsDone)
            {
                // Its money is in the round: the client panics on it and asks again (BBS:144-195), finding itself at the table.
                Refuse(commandId, StillPlaying);
                return;
            }
        }

        Unwatch();
        _services.Narrator.Wake();
        var room = await RoomAsync(await WalletAsync(stop), stop);
        _socket.SendPrivate(XiDachWire.LeaveTableResult, XiDachFrames.LeaveTable(room, commandId), XiDachWire.ServiceId);
    }

    /// <summary>
    /// <c>private-betting</c> / <c>private-sidebetting</c> (GS:335-415): totals per hand (and gate) — taken whole or refused whole. Taken, or
    /// nothing new: the state as <c>pbt</c> / <c>psb</c> naming the command. Refused: the reason's words when the client has some, then
    /// <c>0031</c>, which makes it take back the command's chips (DIR:185-256).
    /// </summary>
    private async Task SoloBetAsync(JsonObject data, string? commandId, string answerName, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null || !TryAsks(data, answerName == XiDachWire.SoloBetResult, out var asks))
        {
            Refuse(commandId, XiDachWire.BetFailed);
            return;
        }

        await BetAsync(watch, data, commandId, asks, answerName, stop);
    }

    /// <summary>A bet request at the watched table's betting round: taken whole or refused whole, answered after its commit.</summary>
    private async Task BetAsync(XiDachWatch watch, JsonObject data, string commandId, IReadOnlyList<BetAsk> asks, string answerName, CancellationToken stop)
    {
        var read = await ReadSeatedAsync(watch.TableId, stop);
        if (read?.Round is not { Status: XiDachRoundStatus.Betting } round || Text(data, "gn") is { } gn && gn != XiDachFrames.GameNumber(round.Gn))
        {
            Refuse(commandId, XiDachWire.BettingOver, XiDachWire.BetFailed);
            return;
        }

        var order = new XiDachBetOrder(round.Id, watch.TableId, PlayerId, _socket.LoginId, commandId, asks);
        var answer = await _services.Database.BoundedAsync(token => _services.Store.PlaceBetsAsync(order, token), stop);
        if (!answer.IsDone)
        {
            RefuseBet(commandId, answer);
            return;
        }

        await AnswerAsync(watch, answerName, commandId, stop);
    }

    /// <summary><c>confirm-bet</c> ("Bắt đầu") ⇒ <c>cb</c>: betting ends now; the driver deals at its next tick.</summary>
    private async Task ConfirmAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch)
        {
            Refuse(commandId, XiDachWire.TableNotThere);
            return;
        }

        if (await ReadSeatedAsync(watch.TableId, stop) is { Round: { } round })
        {
            await _services.Database.BoundedAsync(token => _services.Store.ConfirmBetsAsync(round.Id, PlayerId, token), stop);
        }

        await AnswerAsync(watch, XiDachWire.ConfirmBetResult, commandId, stop);
    }

    /// <summary><c>private-next-game</c> ("Ván mới") ⇒ <c>png</c>: the next round opens now, past what is left of the last one's end.</summary>
    private async Task NextGameAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch)
        {
            Refuse(commandId, XiDachWire.TableNotThere);
            return;
        }

        await _services.Database.BoundedAsync(token => _services.Store.OpenNextSoloAsync(watch.TableId, PlayerId, token), stop);
        await AnswerAsync(watch, XiDachWire.NextGameResult, commandId, stop);
    }

    /// <summary>
    /// A draw: <c>private-draw-card</c> {gn, handId} gives <c>pdc</c> at a solo table; <c>client-draw-card-request</c> {gn, handId: null} gives
    /// <c>state-updated</c> at a public one (hand 0). "Chong non" drew for the hand: <c>0039</c> (CFG:57). Any other refusal - the turn moved on,
    /// the hand is done - is answered with the state, which shows why.
    /// </summary>
    private async Task DrawAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, XiDachWire.TableNotThere);
            return;
        }

        var read = await ReadSeatedAsync(watch.TableId, stop);
        var solo = read?.Table.Solo ?? false;
        var hand = solo ? Number(data, "handId") ?? -1 : 0;
        // The round the draw was sent for (GS:689-699 sends its gn): one sent again into the next round draws nothing there (review 2026-11-06, L2).
        if (read is { Round: { } round } && !(Text(data, "gn") is { } gn && gn != XiDachFrames.GameNumber(round.Gn)))
        {
            var answer = await _services.Database.BoundedAsync(token => _services.Store.DrawAsync(round.Id, PlayerId, (int)hand, commandId, _services.Random, token), stop);
            if (answer.Refusal == XiDachRefusal.AutoDrawn)
            {
                Refuse(commandId, XiDachWire.AutoDrawn);
                return;
            }
        }

        await AnswerAsync(watch, solo ? XiDachWire.SoloDrawResult : XiDachWire.StateUpdated, commandId, stop);
    }

    /// <summary><c>client-stop-draw-card-request</c> — a stand, at a solo table too — ⇒ <c>state-updated</c> naming the command (GS:702-708).</summary>
    private async Task StandAsync(string? commandId, CancellationToken stop)
    {
        if (CurrentWatch() is not { } watch || commandId is null)
        {
            Refuse(commandId, XiDachWire.TableNotThere);
            return;
        }

        if (await ReadSeatedAsync(watch.TableId, stop) is { Round: { } round })
        {
            await _services.Database.BoundedAsync(token => _services.Store.StandAsync(round.Id, PlayerId, commandId, token), stop);
        }

        await AnswerAsync(watch, XiDachWire.StateUpdated, commandId, stop);
    }

    /// <summary>
    /// <c>client-setting-auto-draw-card-request</c> {enable, maxScore} ⇒ <c>ust</c>, which the client only matches by its id. It tells the
    /// setting as STORED: one the store refused (a score outside 16 to the version's highest) is never told, nor kept in the watch's copy
    /// (CLAUDE.md rule 12) — the player's setting stands as it was (docs/cong/THIET-KE-XI-DACH-DOI-B.md §4, T6).
    /// </summary>
    private async Task SetAutoDrawAsync(JsonObject data, string? commandId, CancellationToken stop)
    {
        var asked = data["enable"] is JsonValue on && on.TryGetValue<bool>(out var flag) && flag;
        var askedScore = Number(data, "maxScore") is { } number ? (int)number : AutoDraw.LeastTarget;
        var written = await _services.Database.BoundedAsync(token => _services.Store.SetAutoDrawAsync(PlayerId, asked, askedScore, token), stop);
        var (enabled, score) = written.IsDone
            ? (asked, askedScore)
            : await _services.Database.BoundedAsync(token => _services.Store.ReadAutoDrawAsync(PlayerId, token), stop);
        if (CurrentWatch() is { } watch)
        {
            watch.Viewer = watch.Viewer with { AutoDraw = enabled, AutoDrawScore = score };
        }

        var answer = new JsonObject { ["adc"] = XiDachFrames.AutoDraw(enabled, score) };
        if (commandId is not null)
        {
            answer["cId"] = commandId;
            answer["commandId"] = commandId;
        }

        _socket.SendPrivate(XiDachWire.SettingResult, answer, XiDachWire.ServiceId);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Shared
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A chat line at most this often per socket (the client lets one through every 5 s, CFG:390), at most this long.</summary>
    public static readonly TimeSpan ChatEvery = TimeSpan.FromSeconds(2);

    public const int ChatMaxLength = 100;

    private long _lastChatAt;

    /// <summary>
    /// <c>chat-history</c> ({groupId, listMessageChat, serviceId}, as the other cc30 games') of the public table the socket watches — with its
    /// lines from before this host started, once they are back (<see cref="XiDachNarrator.ChatHistoryAsync"/>).
    /// </summary>
    private async Task ReadChatAsync(CancellationToken stop)
    {
        if (CurrentWatch() is { } watch)
        {
            var lines = await _services.Narrator.ChatHistoryAsync(watch.TableId, stop);
            _socket.SendPrivate(Cc30Wire.ChatHistory, new JsonObject
            {
                ["groupId"] = XiDachWire.TableId(watch.TableId),
                ["listMessageChat"] = lines,
                ["serviceId"] = XiDachWire.ServiceId,
            }, XiDachWire.ServiceId);
        }
    }

    /// <summary>
    /// <c>chat-message</c> to the table: a seated player's line, under its own id, at a public table only (the client has no chat at a solo one,
    /// GD:957-960), at most <see cref="ChatMaxLength"/> characters and one every <see cref="ChatEvery"/>.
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

    private const string ElsewhereWords = "Bạn đang có cược ở bàn khác, xin chờ ván đó kết thúc.";

    /// <summary>The table is full, or gone: the client shows 2021's words as they are.</summary>
    private const string FullWords = "Bàn đã đủ người";

    /// <summary>What the client panics on when it asked to leave and may not (BBS:144-195): it asks again, and is at its table.</summary>
    private const string StillPlaying = "0016";

    /// <summary>After a command committed: the table read again, and the socket's state sent as the answer naming the command.</summary>
    private async Task AnswerAsync(XiDachWatch watch, string answerName, string? commandId, CancellationToken stop)
    {
        _services.Narrator.Wake();
        if (await ReadSeatedAsync(watch.TableId, stop) is { } read)
        {
            watch.Tell(read, read.Clock, await _services.Narrator.WalletsAsync(read, stop), answerName, commandId);
        }
    }

    private void RefuseBet(string commandId, XiDachAnswer answer)
    {
        var reason = answer switch
        {
            { Refusal: XiDachRefusal.WrongPhase } => XiDachWire.BettingOver,
            { Rule: BetRefusal.KeepForDoubleLoss } => XiDachWire.KeepForDoubleLoss,
            { Rule: BetRefusal.NotEnoughMoney } => XiDachWire.WalletTooLow,
            { Rule: BetRefusal.TargetHasNoMainBet } => XiDachWire.CrossNeedsMain,
            _ => null,
        };
        if (reason is null)
        {
            Refuse(commandId, XiDachWire.BetFailed);
        }
        else
        {
            Refuse(commandId, reason, XiDachWire.BetFailed);
        }
    }

    /// <summary>
    /// <c>ep</c>, one per code: the client reads the LAST element of each (DIR:185-256), so words go first and the code that takes the chips
    /// back last.
    /// </summary>
    private void Refuse(string? commandId, params string[] codes)
    {
        foreach (var code in codes)
        {
            _socket.SendPrivate(XiDachWire.Error, XiDachFrames.Error(code, commandId), XiDachWire.ServiceId);
        }
    }

    private void RefuseSaying(string? commandId, string code, string? words) =>
        _socket.SendPrivate(XiDachWire.Error, XiDachFrames.Error(code, commandId, words), XiDachWire.ServiceId);

    /// <summary>The table read whole, when this player sits there.</summary>
    private async Task<XiDachTableRead?> ReadSeatedAsync(long tableId, CancellationToken stop)
    {
        var read = await _services.Database.BoundedAsync(token => _services.Store.ReadTableAsync(tableId, token), stop);
        return read is not null && read.Seats.Any(seat => seat.PlayerId == PlayerId) ? read : null;
    }

    private async Task<XiDachWatch> WatchAtAsync(XiDachTableRead read, long wallet, CancellationToken stop)
    {
        lock (_lock)
        {
            if (_watch is { } kept && kept.TableId == read.Table.Id)
            {
                kept.Wallet = wallet;
                return kept;
            }
        }

        Unwatch();

        // A solo table always draws for its player at 16 (the rules image); a public one by the player's own setting.
        var (enabled, score) = read.Table.Solo
            ? (true, AutoDraw.LeastTarget)
            : await _services.Database.BoundedAsync(token => _services.Store.ReadAutoDrawAsync(PlayerId, token), stop);
        var viewer = new XiDachViewer(PlayerId, _socket.DisplayName, Cc30Rest.AvatarOf(PlayerId), wallet, enabled, score);
        var watch = new XiDachWatch(_socket, read.Table.Id, viewer);
        lock (_lock)
        {
            _watch = watch;
        }

        _services.Narrator.Watch(watch);
        return watch;
    }

    private void Unwatch()
    {
        XiDachWatch? watch;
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

    private XiDachWatch? CurrentWatch()
    {
        lock (_lock)
        {
            return _watch;
        }
    }

    private static JsonObject TableFrame(XiDachTableRead read, XiDachPhase phase)
    {
        var table = read.Table;
        return XiDachFrames.Table(
            new XiDachTableInfo(XiDachWire.TableId(table.Id), table.Id, table.Solo, table.Capacity, table.Stake, table.MainMost, table.SideMost, read.Seats.Count),
            phase.Number,
            phase.Starts.ToUnixTimeMilliseconds(),
            phase.Ends.ToUnixTimeMilliseconds());
    }

    /// <summary>The lobby's room for this player (DIR:114-135, 435-489): the public tables, the quick play level its wallet reaches, the solo frame.</summary>
    private async Task<XiDachRoom> RoomAsync(long wallet, CancellationToken stop)
    {
        var tables = await _services.Database.BoundedAsync(token => _services.Store.ReadPublicTablesAsync(token), stop);
        var (enabled, score) = await _services.Database.BoundedAsync(token => _services.Store.ReadAutoDrawAsync(PlayerId, token), stop);
        var reachable = tables.Where(t => t.Table.Entry <= wallet).OrderByDescending(t => t.Table.Stake).Select(t => t.Table).FirstOrDefault();
        return new XiDachRoom(
            [.. tables.Select(t => new XiDachListedTable(XiDachWire.TableId(t.Table.Id), t.Table.Stake, t.Table.Entry, t.Seated, t.Table.Capacity))],
            Replay: null,
            QuickPlay: reachable is null ? null : new XiDachLevel(reachable.Stake, reachable.Entry),
            Solo: new XiDachLevel(XiDachRoundStore.SoloLimits.Stake, XiDachRoundStore.SoloLimits.MainMost),
            AutoDraw: XiDachFrames.AutoDraw(enabled, score));
    }

    private async Task<long> WalletAsync(CancellationToken stop)
    {
        var balances = await _services.Database.BoundedAsync(token => _services.Ledger.ReadPlayerBalancesAsync([PlayerId], token), stop);
        return _socket.Own(balances)?.Gold ?? throw new InvalidOperationException($"Player {PlayerId} has no balances.");
    }

    /// <summary>
    /// A solo bet's asks: <c>bettingDetails</c> [{betAmount, handId}] for the main stakes, [{betAmount, handId, gateId 1 | 2}] for the
    /// dealer's pair (middle hand) and a hand's own pair (GS:335-415).
    /// </summary>
    private static bool TryAsks(JsonObject data, bool main, out IReadOnlyList<BetAsk> asks)
    {
        asks = [];
        if (data["bettingDetails"] is not JsonArray details || details.Count is 0 or > XiDachRoundStore.MostAsks)
        {
            return false;
        }

        var list = new List<BetAsk>();
        foreach (var detail in details)
        {
            if (detail is not JsonObject one || Number(one, "betAmount") is not { } total || Number(one, "handId") is not { } hand || hand is < 0 or > 2)
            {
                return false;
            }

            if (main)
            {
                list.Add(new BetAsk(BetGate.Main, (int)hand, 0, total));
            }
            else
            {
                var gate = Number(one, "gateId") switch
                {
                    XiDachSoloView.DealerPairGate => BetGate.DealerPair,
                    XiDachSoloView.PlayerPairGate => BetGate.PlayerPair,
                    _ => (BetGate?)null,
                };
                if (gate is not { } side)
                {
                    return false;
                }

                list.Add(new BetAsk(side, (int)hand, 0, total));
            }
        }

        asks = list;
        return true;
    }

    /// <summary>
    /// A public bet's asks (GS:442-538): the main total, or the side details - type 1 the dealer's pair, type 2 the own pair, type 2 with an
    /// <c>externalId</c> a cross bet on that player.
    /// </summary>
    private static bool TryPublicAsks(JsonObject data, bool side, out IReadOnlyList<BetAsk> asks)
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
                case XiDachPublicView.DealerPairGate when target is null:
                    list.Add(new BetAsk(BetGate.DealerPair, 0, 0, total));
                    break;
                case XiDachPublicView.PlayerPairGate when target is null:
                    list.Add(new BetAsk(BetGate.PlayerPair, 0, 0, total));
                    break;
                case XiDachPublicView.PlayerPairGate when target is > 0:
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
        [LoggerMessage(Level = LogLevel.Debug, Message = "Xi Dach request {Event} ignored")]
        public static partial void Ignored(ILogger logger, string @event);
    }
}
