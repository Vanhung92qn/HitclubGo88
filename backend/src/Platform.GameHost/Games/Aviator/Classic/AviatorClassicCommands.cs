using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.Aviator;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.Aviator.Classic;

namespace Platform.GameHost.Games.Aviator.Classic;

/// <summary>The words of Classic's error frame (docs/cong/go88/HOP-DONG-AVIATOR.md §5.7; the lead approved them 14/12, question 6).</summary>
internal static class AviatorClassicMessages
{
    /// <summary>A bet out of the betting phase, or for a round that is not the one taking bets (BB:359).</summary>
    public const string BettingClosed = "Tạm dừng đặt cược";

    /// <summary>The client's own words for a balance short of the stake (BB:186, 300, 363, 374).</summary>
    public const string NoFunds = "Bạn không đủ tiền đặt cược, xin vui lòng nạp thêm";

    /// <summary>Below the least stake, above the most, or a panel that holds a bet already (BB:376).</summary>
    public const string BadStake = "Số tiền cược không hợp lệ";

    /// <summary>A panel or a rate no client sends.</summary>
    public const string BadData = "Dữ liệu không hợp lệ";

    /// <summary>A cash-out before the take-off.</summary>
    public const string NotFlying = "Máy bay chưa cất cánh";

    /// <summary>A cash-out after the crash, or of a round that is gone.</summary>
    public const string Crashed = "Máy bay đã nổ";

    public const string TooFast = "Thao tác quá nhanh, vui lòng thử lại.";

    /// <summary>To each bettor of a round refunded (§3).</summary>
    public const string Voided = "Phiên bị huỷ, đã hoàn cược";

    /// <summary>The game's switch closed, or not readable (a brake that fails stays shut): Trên Dưới's words on the same socket.</summary>
    public const string Maintenance = "Game đang bảo trì.";
}

/// <summary>
/// Aviator Classic's requests on the minigame socket — <c>["6","MiniGame","aviatorPlugin",{cmd,…}]</c> (ARH:17-75; §4) — as the gen-B
/// zone table declares them (<see cref="ZoneCommands.ForGenerationB"/>). 100004, 100011, 100012 and 100013 are in the client's enum only:
/// nothing sends them, none is served (§2).
/// </summary>
internal sealed class AviatorClassicCommands(
    AviatorClassicSubscribeCommand subscribe,
    AviatorClassicUnsubscribeCommand unsubscribe,
    AviatorClassicBetCommand bet,
    AviatorClassicCashOutCommand cashOut,
    AviatorClassicChatCommand chat,
    AviatorClassicJackpotHistoryCommand jackpotHistory)
{
    /// <summary>Bets per PLAYER: the client sends at most one a panel a round; this only stops a flood.</summary>
    public static readonly RequestBudget Bets = new("aviator classic bets", 10, TimeSpan.FromMilliseconds(200), PerPlayer: true);

    /// <summary>Cash-outs per PLAYER: generous, a player's money waits on them; over it the words say so, never silence.</summary>
    public static readonly RequestBudget CashOuts = new("aviator classic cash-outs", 20, TimeSpan.FromMilliseconds(100), PerPlayer: true);

    /// <summary>Subscriptions (100000) per socket: 3 at once, then one every 2 s — the scene sends one on entering, on coming back to its tab, on a new socket (§4).</summary>
    public static readonly RequestBudget Subscriptions = new("aviator classic subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Stops watching (100001): as the subscriptions. Over it the zone stops watching all the same: leaving costs nothing.</summary>
    public static readonly RequestBudget Unsubscriptions = new("aviator classic unsubscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>The jackpot's history per PLAYER: 5 at once, then one every 250 ms.</summary>
    public static readonly RequestBudget Queries = new("aviator classic queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Chat lines per PLAYER as Tài Xỉu's on the same socket (§5.5): 2 at once, then one every 3 s.</summary>
    public static readonly RequestBudget Chats = new("aviator classic chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    public IReadOnlyList<ZoneCommand> Declared =>
    [
        new(AviatorClassicWire.Zone, AviatorClassicWire.Plugin, AviatorClassicWire.Subscribe, QueueClass.Foldable, Subscriptions, RequiresLogin: true, subscribe),
        new(AviatorClassicWire.Zone, AviatorClassicWire.Plugin, AviatorClassicWire.Unsubscribe, QueueClass.Ordered, Unsubscriptions, RequiresLogin: true, unsubscribe),
        new(AviatorClassicWire.Zone, AviatorClassicWire.Plugin, AviatorClassicWire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
            new ZoneStake(_ => AviatorVersions.ClassicGameId, (_, words) => AviatorClassicFrames.Error(words))),
        new(AviatorClassicWire.Zone, AviatorClassicWire.Plugin, AviatorClassicWire.CashOut, QueueClass.Ordered, CashOuts, RequiresLogin: true, cashOut),
        // Droppable: nothing waits for a chat line, and one lost under load leaves nothing hanging.
        new(AviatorClassicWire.Zone, AviatorClassicWire.Plugin, AviatorClassicWire.Chat, QueueClass.Droppable, Chats, RequiresLogin: true, chat,
            Chat: new ZoneChat(_ => AviatorVersions.ClassicGameId, (_, words) => AviatorClassicFrames.Error(words))),
        new(AviatorClassicWire.Zone, AviatorClassicWire.Plugin, AviatorClassicWire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
    ];
}

/// <summary>
/// 100000: the zone watches from now on, and its answer is the snapshot (§5.1). The game's switch is read here: closed, or not readable (a
/// brake that fails stays shut, rule 16), the zone watches nothing and is told so in words.
/// </summary>
internal sealed class AviatorClassicSubscribeCommand(AviatorClassicNarrator narrator, IGameSwitches switches, DatabaseWork database) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!await IsOpenAsync(cancellationToken))
        {
            request.Watches!.Unwatch(AviatorClassicWire.Plugin);
            return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.Maintenance));
        }

        var session = request.Session!;
        var watcher = narrator.Watch(session.PlayerId, session.DisplayName, request.Watches!);
        var snapshot = await watcher.AnswerAsync(request.Codec, cancellationToken);
        return snapshot.Length == 0 ? null : request.Connection.Enqueue(snapshot);
    }

    /// <summary>Over its budget: a zone that does not watch yet watches from now, its snapshot its first turn, after a pause.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget && !request.Watches!.IsWatching(AviatorClassicWire.Plugin))
        {
            narrator.RetrySnapshot(narrator.Watch(request.Session!.PlayerId, request.Session.DisplayName, request.Watches));
        }

        return null;
    }

    private async Task<bool> IsOpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await database.BoundedAsync(token => switches.ReadAsync(AviatorVersions.ClassicGameId, token), cancellationToken) is { Open: true };
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}

/// <summary>100001, the scene left (AC:506): the zone stops watching; nothing answers. Its open bets stay: an automatic rate is still paid.</summary>
internal sealed class AviatorClassicUnsubscribeCommand : IZoneCommandHandler, IZoneCommandRefusal
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        request.Watches!.Unwatch(AviatorClassicWire.Plugin);
        return Task.FromResult<Closing?>(null);
    }

    public Closing? Refuse(ZoneRequest request, Unserved why)
    {
        if (why == Unserved.OverBudget)
        {
            request.Watches!.Unwatch(AviatorClassicWire.Plugin);
        }

        return null;
    }
}

/// <summary>
/// 100002, <c>{b, sid, eid, odd?, aid}</c> (ARH:17-41): answered <c>{eid, b}</c> only after the COMMIT (rule 19), or in words (§5.7). The
/// round is the one <c>sid</c> names, while it takes bets; the client's own key is none: the store keys the bet by round, player and panel.
/// </summary>
internal sealed class AviatorClassicBetCommand(
    [FromKeyedServices(AviatorVersions.ClassicGameId)] IAviatorRoundStore store,
    AviatorClassicNarrator narrator,
    DatabaseWork database,
    [FromKeyedServices(AviatorVersions.ClassicGameId)] AviatorMetrics metrics) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["eid"], out var panel)
            || !FrameValues.TryInteger(request.Body["b"], out var stake)
            || !FrameValues.TryInteger(request.Body["sid"], out var sid)
            || !AviatorClassicRate.TryRead(request.Body["odd"], out var auto))
        {
            return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.BadData));
        }

        switch (BetAdmission.Check(panel, stake, auto))
        {
            case BetVerdict.BadPanel or BetVerdict.BadRate:
                return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.BadData));
            case BetVerdict.BadStake:
                return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.BadStake));
        }

        // The round is read once: every attempt names it, so a retry finds what an attempt did whatever the round has become since.
        AviatorRoundView? round;
        try
        {
            round = await database.BoundedAsync(store.ReadLatestViewAsync, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.Busy));
        }

        if (round is not { Status: AviatorRoundStatus.Open } || round.Gn != sid)
        {
            metrics.Bet(nameof(AviatorBetRefusal.Closed));
            return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.BettingClosed));
        }

        var session = request.Session!;
        var roundId = round.Id;
        var placed = await AviatorRetry.AskAsync(
            token => store.PlaceBetAsync(new AviatorBetRequest(session.PlayerId, session.LoginId, (int)panel, stake, auto), roundId, token), database, cancellationToken);
        if (placed is null)
        {
            // Nobody knows if it went in: the snapshot, read again, shows the zone what stands (CLAUDE.md rule 10).
            metrics.Bet("unknown");
            narrator.Refresh(request.Watches);
            return request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.Busy));
        }

        if (placed.Refusal is { } refusal)
        {
            metrics.Bet(refusal.ToString());
            return request.Reply(AviatorClassicFrames.Error(refusal switch
            {
                AviatorBetRefusal.NoFunds => AviatorClassicMessages.NoFunds,
                AviatorBetRefusal.PanelTaken => AviatorClassicMessages.BadStake,
                AviatorBetRefusal.LoginEnded => TaiXiuMessages.SessionEnded,
                _ => AviatorClassicMessages.BettingClosed,
            }));
        }

        metrics.Bet(placed.AlreadyTaken ? "again" : "taken");
        return request.Reply(AviatorClassicFrames.BetTaken((int)panel, placed.Stake));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(AviatorClassicFrames.Error(why == Unserved.OverBudget ? AviatorClassicMessages.TooFast : TaiXiuMessages.SessionEnded));
}

/// <summary>Reads Classic's automatic rate from the wire.</summary>
internal static class AviatorClassicRate
{
    /// <summary>Absent or 0 is none; a number of two decimals is that rate in whole hundredths, within the client's wheels (101..9999).</summary>
    public static bool TryRead(JsonNode? node, out int? rate)
    {
        rate = null;
        if (node is null)
        {
            return true;
        }

        return node is JsonValue value
            && value.GetValueKind() == JsonValueKind.Number
            && value.TryGetValue<double>(out var wire)
            && BetAdmission.TryReadAutoRate(wire, AviatorVersions.Of(AviatorVersions.ClassicGameId).Curve.Cap, out rate);
    }
}

/// <summary>
/// 100003, <c>{sid, eid, aid}</c> (ARH:42-50): the hand's cash-out, refereed at the rate of the moment the store holds the round's row
/// (docs/THIET-KE-AVIATOR.md §7), answered <c>{eid, uid, dn, b, odd, wm}</c> after the COMMIT (§5.3) or in words. Every request is answered:
/// one that finds its bet paid already — a double click, an automatic rate reached first — is told the payment again, which the client
/// shows as it did.
/// </summary>
internal sealed class AviatorClassicCashOutCommand(
    [FromKeyedServices(AviatorVersions.ClassicGameId)] IAviatorRoundStore store,
    AviatorClassicNarrator narrator,
    DatabaseWork database,
    TimeProvider time,
    [FromKeyedServices(AviatorVersions.ClassicGameId)] AviatorMetrics metrics) : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryInteger(request.Body["eid"], out var panel) || !BetAdmission.IsPanel(panel)
            || !FrameValues.TryInteger(request.Body["sid"], out var sid))
        {
            return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.BadData));
        }

        AviatorRoundView? round;
        try
        {
            round = await database.BoundedAsync(store.ReadLatestViewAsync, cancellationToken);
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.Busy));
        }

        if (round is null || round.Gn != sid)
        {
            // A round that is gone: its bird died with it.
            metrics.CashOut(nameof(AviatorCashOutFate.TooLate));
            return request.Reply(AviatorClassicFrames.Error(AviatorClassicMessages.Crashed));
        }

        var session = request.Session!;
        var outcome = await AviatorRetry.AskAsync(token => store.CashOutAsync(session.PlayerId, (int)panel, token), database, cancellationToken);
        if (outcome is null)
        {
            // Nobody knows if it went in: the snapshot, read again, shows the zone what stands (CLAUDE.md rule 10).
            metrics.CashOut("unknown");
            narrator.Refresh(request.Watches);
            return request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.Busy));
        }

        metrics.CashOut(outcome.Fate.ToString());
        if (outcome.Fate is AviatorCashOutFate.CashedOut or AviatorCashOutFate.AlreadyCashedOut)
        {
            if (request.ReadAt != 0)
            {
                metrics.CashOutLatency(time.GetElapsedTime(request.ReadAt));
            }

            return request.Reply(AviatorClassicFrames.CashedOut(new AviatorClassicCashLine(
                AviatorClassicFrames.Uid(session.PlayerId), (int)panel, session.DisplayName, outcome.Stake!.Value, outcome.Rate!.Value, outcome.Won!.Value)));
        }

        return request.Reply(AviatorClassicFrames.Error(outcome.Fate switch
        {
            AviatorCashOutFate.TooLate => AviatorClassicMessages.Crashed,
            AviatorCashOutFate.TooEarly => AviatorClassicMessages.NotFlying,
            _ => AviatorClassicMessages.BadData,
        }));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        request.Reply(AviatorClassicFrames.Error(why == Unserved.OverBudget ? AviatorClassicMessages.TooFast : TaiXiuMessages.SessionEnded));
}

/// <summary>
/// 100010, <c>{mgs}</c> (ARH:63-69): stored in the game's chat as Tài Xỉu's lines are (§5.5), at most
/// <see cref="TaiXiuChatCommand.MaxLength"/> characters, one showable line; the narrator tells it, its writer's zones too. A blank line is
/// dropped without a word, a long one refused in words.
/// </summary>
internal sealed class AviatorClassicChatCommand([FromKeyedServices(AviatorVersions.ClassicGameId)] ITaiXiuChat chat, DatabaseWork database)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!FrameValues.TryText(request.Body["mgs"], out var written) || TaiXiuChatCommand.Line(written) is not { } line)
        {
            return null;
        }

        if (line.Length > TaiXiuChatCommand.MaxLength)
        {
            return request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.ChatTooLong));
        }

        try
        {
            await database.BoundedAsync(
                async token =>
                {
                    await chat.PostAsync(request.Session!.PlayerId, line, token);
                    return true;
                },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.Busy));
        }

        return null;
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) =>
        why == Unserved.OverBudget ? request.Reply(AviatorClassicFrames.Error(TaiXiuMessages.ChatTooFast)) : null;
}

/// <summary>
/// 100014 (ARH:70-75; §5.6): the last <see cref="MostPops"/> pops of rounds that ended, newest first, each with its shares; 🔴 <c>jpl</c> is
/// always an array — empty while the jackpot is off or the database fails: the popup reads it unguarded (AC:323). <c>tfeg</c> is the
/// business time, printed as it is.
/// </summary>
internal sealed class AviatorClassicJackpotHistoryCommand(AviatorClassicJackpot jackpot, BusinessCalendar calendar) : IZoneCommandHandler, IZoneCommandRefusal
{
    /// <summary>The pops told: the client pages them one at a time (PopupLSHAviator.prefab <c>numItemPerPage: 1</c>).</summary>
    public const int MostPops = 20;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        IReadOnlyList<AviatorJackpotPopLine> pops;
        try
        {
            pops = (await jackpot.HistoryAsync(0, MostPops, cancellationToken)).Pops;
        }
        catch (Exception ex) when (DatabaseWork.IsTransient(ex) && !cancellationToken.IsCancellationRequested)
        {
            return request.Reply(AviatorClassicFrames.JackpotHistory([]));
        }

        return request.Reply(AviatorClassicFrames.JackpotHistory(
        [
            .. pops.Select(pop => new AviatorClassicJackpotPopShown(
                pop.Gn,
                pop.Amount,
                calendar.LocalTimeOf(pop.At).ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                [.. pop.Winners.Select(winner => new AviatorClassicJackpotShareShown(winner.DisplayName, winner.Won))])),
        ]));
    }

    public Closing? Refuse(ZoneRequest request, Unserved why) => why == Unserved.OverBudget ? request.Reply(AviatorClassicFrames.JackpotHistory([])) : null;
}
