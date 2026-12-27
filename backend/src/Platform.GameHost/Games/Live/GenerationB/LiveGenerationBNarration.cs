using Platform.Core.Live;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.Live;

namespace Platform.GameHost.Games.Live.GenerationB;

/// <summary>
/// What a gen-B Live game's frames are made of, from what the core's table read says (docs/cong/go88/HOP-DONG-LIVE.md §2.2, §3.2): pure, no
/// I/O, the clock passed in — the narrator and the commands call these, and the tests do without a host.
/// </summary>
internal static class LiveGenerationBNarration
{
    /// <summary>Our round laid on the newest Dealer round, when the newest of ours is that one.</summary>
    public static LiveBetRoundRecord? RoundOf(LiveTableRead table) =>
        table is { Round: { } round, Dealer: { } dealer } && round.SessionId == dealer.SessionId ? round : null;

    /// <summary>Whether a player can bet on the newest Dealer round now: ours is laid on it, open, before its close.</summary>
    public static bool TakesBets(LiveTableRead table, DateTimeOffset now) =>
        RoundOf(table) is { Status: LiveBetRoundStatus.Open } round && round.ClosesAt > now;

    /// <summary>
    /// Whole milliseconds left until <paramref name="until"/>, never below 0. The pages count the Dealer's close down (<c>rmT</c>,
    /// <c>rmTSed</c>) and stop taking bets 5 s before its 0 (timeNgungCuoc…: G T099/TXLiveController.ts:97, 443): our close comes the money's
    /// margin before the Dealer's, so the page stops before ours.
    /// </summary>
    public static long MillisecondsUntil(DateTimeOffset until, DateTimeOffset now) => until <= now ? 0 : (long)(until - now).TotalMilliseconds;

    /// <summary>The newest Dealer round's betting window (<c>tFB</c>): as the upstream said it, else our round's on its close, else 0.</summary>
    public static long WindowOf(LiveTableRead table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.Dealer is { OpensAt: { } opens, ClosesAt: { } closes } && closes > opens)
        {
            return (long)(closes - opens).TotalMilliseconds;
        }

        return RoundOf(table) is { } round && round.DealerClosesAt > round.OpensAt ? (long)(round.DealerClosesAt - round.OpensAt).TotalMilliseconds : 0;
    }

    /// <summary>
    /// Every gate of ours on the newest Dealer round, with <paramref name="own"/>'s stakes — zeros where no round of ours is laid on it. A
    /// gate's total and bettors are never below the player's own: the table is read every 500 ms, the player's own after its COMMIT.
    /// </summary>
    public static IReadOnlyList<LiveGenerationBGate> GatesOf(ILiveGenerationBGame game, LiveTableRead table, IReadOnlyDictionary<short, long> own)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(own);
        var ours = RoundOf(table) is not null;
        return
        [
            .. game.Gates.Select(gate => GateOf(
                game, gate, ours ? table.Totals.GetValueOrDefault(gate) : 0, ours ? table.PlayersByGate.GetValueOrDefault(gate) : 0, own.GetValueOrDefault(gate))),
        ];
    }

    /// <summary>What a player holds, the gates held only (a bet's answer), with the gates' totals as <paramref name="table"/> read them.</summary>
    public static IReadOnlyList<LiveGenerationBGate> HeldOf(ILiveGenerationBGame game, IReadOnlyDictionary<short, long> stakes, LiveTableRead? table)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(stakes);
        var ours = table is not null && RoundOf(table) is not null;
        return
        [
            .. game.Gates.Where(gate => stakes.GetValueOrDefault(gate) > 0)
                .Select(gate => GateOf(
                    game, gate, ours ? table!.Totals.GetValueOrDefault(gate) : 0, ours ? table!.PlayersByGate.GetValueOrDefault(gate) : 0, stakes[gate])),
        ];
    }

    /// <summary>The Dealer's results as the road (<c>htr</c>): OLDEST first, those the rules read, but the round whose result is not told yet.</summary>
    public static IReadOnlyList<LiveGenerationBResult> History(ILiveGenerationBGame game, IReadOnlyList<LiveResult> newestFirst, long untoldSession)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(newestFirst);
        return
        [
            .. newestFirst
                .Where(result => result.SessionId != untoldSession)
                .Select(result => game.ResultOf(result.ResultRaw, result.SessionId))
                .OfType<LiveGenerationBResult>()
                .Reverse(),
        ];
    }

    /// <summary>
    /// The table a snapshot shows, as the narrator has told it (<paramref name="resultTold"/>: the newest Dealer round's result was told), with
    /// what the zone's own player holds and got back there (<paramref name="standing"/>, read now), the room's newest lines and its count, and
    /// the jackpot's pool as told.
    /// </summary>
    public static LiveGenerationBTable TableOf(
        ILiveGenerationBGame game,
        LiveTableView view,
        bool resultTold,
        LivePlayerStanding? standing,
        IReadOnlyList<LivestreamChatLine> chat,
        long users,
        long jackpot,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(chat);
        var table = view.Table;
        var dealer = table.Dealer;
        var round = RoundOf(table);
        var result = resultTold && dealer is not null ? game.ResultOf(dealer.ResultRaw, dealer.SessionId) : null;
        var phase = result is not null
            ? LiveGenerationBPhase.Result
            : !resultTold && TakesBets(table, now) ? LiveGenerationBPhase.Betting : LiveGenerationBPhase.Waiting;
        var history = History(game, view.Results, resultTold || dealer is null ? 0 : dealer.SessionId);
        if (result is not null && (history.Count == 0 || history[^1].SessionId != result.SessionId))
        {
            // With the result at its root a page takes the road's last for the round shown (T095/TXController.ts:833-834): it is that round,
            // read or not yet.
            history = [.. history.Where(past => past.SessionId != result.SessionId), result];
        }

        var own = standing?.Stakes ?? new Dictionary<short, long>();
        return new LiveGenerationBTable(
            SessionId: dealer?.SessionId ?? 0,
            Phase: phase,
            RemainingMilliseconds: phase == LiveGenerationBPhase.Betting ? MillisecondsUntil(round!.DealerClosesAt, now) : 0,
            BettingMilliseconds: WindowOf(table),
            History: history,
            Gates: GatesOf(game, table, own),
            Result: result,
            Won: result is not null && round is { Status: LiveBetRoundStatus.Settled } ? standing?.Returned ?? 0 : 0,
            DealerName: dealer?.DealerName ?? "",
            Chat: [.. chat.Select(line => ChatLineOf(game, line, stamp: null)).OfType<LiveGenerationBChatLine>()],
            Users: users,
            Jackpot: jackpot);
    }

    /// <summary>
    /// What the game's icon in the lobby is told now (10003 / 10004, docs/cong/go88/HOP-DONG-LIVE.md §4), from the table as told
    /// (<paramref name="resultTold"/>, as <see cref="TableOf"/> reads it): under maintenance, that alone; the newest round's result once told;
    /// while ours takes bets, what is left of the Dealer's window — the page's own count (<see cref="TableOf"/>'s <c>rmT</c>) — but none when
    /// nothing is left (the lead of the portals, L4d: never 0 or below, the icon would count it down as a round); else nothing but the code.
    /// </summary>
    public static LiveGenerationBLobby LobbyOf(ILiveGenerationBGame game, LiveTableView view, bool resultTold, bool closed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(view);
        if (closed)
        {
            return new LiveGenerationBLobby(null, null, Closed: true);
        }

        var table = view.Table;
        if (resultTold && table.Dealer is { } dealer && game.ResultOf(dealer.ResultRaw, dealer.SessionId) is { } result)
        {
            return new LiveGenerationBLobby(null, result, Closed: false);
        }

        var left = !resultTold && TakesBets(table, now) ? MillisecondsUntil(RoundOf(table)!.DealerClosesAt, now) : 0;
        return new LiveGenerationBLobby(left > 0 ? left : null, null, Closed: false);
    }

    /// <summary>
    /// A line of the room as the pages show it: the writer's name, its words as the game tells them. A tip's (<see cref="LivestreamChatKind.Tip"/>,
    /// written with the tip: LiveTipStore) names its gift by its amount — null, not told, for an amount that is no gift's (none is: the tip
    /// command takes only theirs) — and the dealer the tip kept, <see cref="DealerFallback"/> for none.
    /// </summary>
    public static LiveGenerationBChatLine? ChatLineOf(ILiveGenerationBGame game, LivestreamChatLine line, long? stamp)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(line);
        if (line.Kind == LivestreamChatKind.Notice)
        {
            // Red, without a name, as a refusal's: the pages know no other line of the room's own.
            return new LiveGenerationBChatLine(null, line.Text ?? "", stamp, LiveGenerationBWire.SystemLine);
        }

        if (line.Kind != LivestreamChatKind.Tip)
        {
            return new LiveGenerationBChatLine(line.SenderName, game.ShownChat(line.Text ?? ""), stamp, LiveGenerationBWire.PlayerLine);
        }

        return line.TipAmount is { } amount && LiveGenerationBGifts.ByPrice(amount) is { } gift
            ? new LiveGenerationBChatLine(Unbracketed(line.SenderName), "", stamp, LiveGenerationBWire.TipLine, new LiveGenerationBTip(gift.Id, DealerOf(line.DealerName)))
            : null;
    }

    /// <summary>What a tip's line calls the dealer when its tip names none (a tip made while the table had no dealer).</summary>
    public const string DealerFallback = "Dealer";

    /// <summary>
    /// The dealer's name as a tip's line shows it: inside the page's rich text (T099/ItemChatLive.ts:60), where a bracket would open a tag of
    /// its own — the name comes from the live source, not from us. Blank: <see cref="DealerFallback"/>.
    /// </summary>
    private static string DealerOf(string? dealer)
    {
        var shown = Unbracketed(dealer ?? "").Trim();
        return shown.Length == 0 ? DealerFallback : shown;
    }

    /// <summary>The name without the brackets the page's rich text reads as a tag's.</summary>
    private static string Unbracketed(string name) => name.Replace("<", "", StringComparison.Ordinal).Replace(">", "", StringComparison.Ordinal);

    private static LiveGenerationBGate GateOf(ILiveGenerationBGame game, short gate, long total, long bettors, long own) =>
        new(game.EidOf(gate), own, own > 0 ? Math.Max(bettors, 1) : bettors, Math.Max(total, own));
}
