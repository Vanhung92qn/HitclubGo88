using Games.TaiXiu.Live;
using Platform.Core.Live;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>
/// What Tài Xỉu Live's frames are made of, from what the core's table read says (docs/THIET-KE-TAI-XIU-LIVE.md §4.3–§4.5): pure, no I/O, the
/// clock passed in — the narrator and the commands call these, and the tests do without a host.
/// </summary>
internal static class TaiXiuLiveNarration
{
    /// <summary>The length of a 1950 history the client throws on (TaiXiuLiveStreamController.ts:1199).</summary>
    public const int FatalHistoryLength = 100;

    /// <summary>The client's own stop when no round of ours says its margin (TaiXiuLiveStreamController.ts:260).</summary>
    public const long DefaultStopBetSeconds = 3;

    private static readonly TaiXiuLiveRules Rules = new();

    /// <summary>
    /// Whole seconds left to bet on the Dealer's clock, rounded DOWN (§4.5): the client counts whole seconds and stops at
    /// <c>stopBetSecond</c>, so it stops as the core closes, or up to a second before — never after.
    /// </summary>
    public static long CountdownOf(DateTimeOffset dealerCloses, DateTimeOffset now) =>
        dealerCloses <= now ? 0 : (long)Math.Floor((dealerCloses - now).TotalSeconds);

    /// <summary>The client's stop: the round's margin between the Dealer's close and ours, rounded UP; the client's own when none.</summary>
    public static long StopBetOf(LiveBetRoundRecord? round) =>
        round is null ? DefaultStopBetSeconds : (long)Math.Ceiling((round.DealerClosesAt - round.ClosesAt).TotalSeconds);

    /// <summary>Our round laid on the newest Dealer round, when the newest of ours is that one.</summary>
    public static LiveBetRoundRecord? RoundOf(LiveTableRead table) =>
        table is { Round: { } round, Dealer: { } dealer } && round.SessionId == dealer.SessionId ? round : null;

    /// <summary>Whether a player can bet on the newest Dealer round now: ours is laid on it, open, before its close.</summary>
    public static bool TakesBets(LiveTableRead table, DateTimeOffset now) =>
        RoundOf(table) is { Status: LiveBetRoundStatus.Open } round && round.ClosesAt > now;

    /// <summary>When the newest Dealer round opened: as the upstream said, or our round's opening, or <paramref name="now"/>.</summary>
    public static DateTimeOffset StartOf(LiveTableRead table, DateTimeOffset now) =>
        table.Dealer?.OpensAt ?? RoundOf(table)?.OpensAt ?? now;

    /// <summary>The four gates in order, the money and the bettors of ours on the newest Dealer round (zeros when none of ours is laid on it).</summary>
    public static IReadOnlyList<TaiXiuLiveGateTotal> Totals(LiveTableRead table)
    {
        var ours = RoundOf(table) is not null;
        return
        [
            .. Rules.Gates.Select(gate => new TaiXiuLiveGateTotal(
                TaiXiuLiveWire.EidOf(gate),
                ours ? table.Totals.GetValueOrDefault(gate) : 0,
                ours ? table.PlayersByGate.GetValueOrDefault(gate) : 0)),
        ];
    }

    /// <summary>What a player holds, gate by gate in order, the gates held only (1950's <c>b</c>, 1952's <c>bs</c>).</summary>
    public static IReadOnlyList<TaiXiuLiveStake> Held(IReadOnlyDictionary<short, long> stakes)
    {
        ArgumentNullException.ThrowIfNull(stakes);
        return [.. Rules.Gates.Where(gate => stakes.GetValueOrDefault(gate) > 0).Select(gate => new TaiXiuLiveStake(TaiXiuLiveWire.EidOf(gate), stakes[gate]))];
    }

    /// <summary>
    /// The Dealer's results as 1950's <c>htr</c> (§4.4): OLDEST first, those the client can read (three faces; it reads <c>+resultRaw[0..2]</c>),
    /// but the round whose result is not told yet; never exactly 100 rows — the oldest is dropped then.
    /// </summary>
    public static IReadOnlyList<TaiXiuLiveHistoryResult> History(IReadOnlyList<LiveResult> newestFirst, long untoldSession)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var told = newestFirst
            .Where(result => result.SessionId != untoldSession && TaiXiuLiveRules.TryReadDice(result.ResultRaw) is not null)
            .Reverse()
            .Select(result => new TaiXiuLiveHistoryResult(result.ResultRaw, result.SessionId, result.OpensAt ?? result.RecordedAt))
            .ToList();
        return told.Count == FatalHistoryLength ? told[1..] : told;
    }

    /// <summary>The gates a result wins, in gate order (<c>betTypeResult</c>); none for a string the rules do not read.</summary>
    public static IReadOnlyList<string> WinningEids(string resultRaw) =>
        Rules.Returns(resultRaw) is { } returns
            ? [.. Rules.Gates.Where(gate => returns[gate] > LiveSettlement.BasisPoints).Select(TaiXiuLiveWire.EidOf)]
            : [];

    /// <summary>
    /// The table a 1950 shows (§4.4), as the narrator has told it: the newest Dealer round, ours on it and what <paramref name="own"/> holds there,
    /// the results told so far.
    /// </summary>
    /// <param name="resultTold">Whether the newest Dealer round's result has been told (1956): its countdown is then 0 and its result in the history.</param>
    public static TaiXiuLiveTable TableOf(
        LiveTableRead table,
        IReadOnlyList<LiveResult> results,
        bool resultTold,
        IReadOnlyDictionary<short, long> own,
        DateTimeOffset now,
        long? jackpot)
    {
        ArgumentNullException.ThrowIfNull(table);
        var dealer = table.Dealer;
        var round = RoundOf(table);
        var countdown = !resultTold && TakesBets(table, now) ? CountdownOf(round!.DealerClosesAt, now) : 0;
        return new TaiXiuLiveTable(
            SessionId: dealer?.SessionId ?? 0,
            DealerName: dealer?.DealerName,
            StartTime: StartOf(table, now),
            CountdownSeconds: countdown,
            StopBetSeconds: StopBetOf(round),
            Gates: Totals(table),
            Own: Held(own),
            History: History(results, resultTold || dealer is null ? 0 : dealer.SessionId),
            JackpotAmount: jackpot,
            Maintenance: false);
    }

    /// <summary>One round of the player's history (1954) as the item reads it: the dice once settled, "(Đã Huỷ)" for a refund, its net.</summary>
    public static TaiXiuLiveHistoryItem HistoryItemOf(LivePlayerRound round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return new TaiXiuLiveHistoryItem(
            round.SessionId,
            round.Status == LiveBetRoundStatus.Settled ? round.ResultRaw : null,
            Refunded: round.Status == LiveBetRoundStatus.Voided,
            round.FirstBetAt,
            round.Net ?? 0,
            Held(round.Stakes));
    }

    /// <summary>
    /// A chat line as the room is told it (§12): a tag's brackets turned into their look-alikes, nothing else changed — a Dealer's chat view puts
    /// the line into a rich text unescaped (TXLiveStreamChatItem.ts:106-110), where <c>&lt;color=…&gt;</c> or <c>&lt;size=…&gt;</c> would take effect.
    /// </summary>
    public static string ShownChat(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace('<', '‹').Replace('>', '›');
    }

    /// <summary>
    /// A line of the room (the core's, live-core-3) as 1958 / 1959 show it (TXLiveStreamChatController.ts:70-109): its writer and words, the
    /// brackets turned (<see cref="ShownChat"/>, the name too: the Dealer's view puts it in the rich text as well); a tip's line
    /// <c>t: "TIP"</c> with the Dealer and the amount, its <c>mgs</c> a string all the same — a line without one is dropped (:76, 98). A tip that
    /// names no Dealer — a guest's, shown only (live-shared-1) — names the one at the table now (<paramref name="dealerNow"/>), else "Dealer".
    /// </summary>
    public static TaiXiuLiveChatLine ChatLineOf(LivestreamChatLine line, string? dealerNow = null)
    {
        ArgumentNullException.ThrowIfNull(line);
        var name = ShownChat(line.SenderName);
        var text = ShownChat(line.Text ?? "");
        return line.Kind == LivestreamChatKind.Tip
            ? new TaiXiuLiveChatLine(name, text, new TaiXiuLiveTip(ShownChat(line.DealerName ?? dealerNow ?? DealerFallback), line.TipAmount ?? 0))
            : new TaiXiuLiveChatLine(name, text);
    }

    /// <summary>How many of the newest results the guests read the road over.</summary>
    public const int RoadRead = 30;

    /// <summary>The road of the Dealer's results the table holds (newest first, those the rules read), as the guests talk of it.</summary>
    public static TaiXiuLiveRoad RoadOf(IReadOnlyList<LiveResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        return TaiXiuLiveRoad.Of(
        [
            .. newestFirst.Select(result => TaiXiuLiveRules.TryReadDice(result.ResultRaw))
                .Where(dice => dice is not null)
                .Take(RoadRead)
                .Select(dice => dice!.Value.Winner),
        ]);
    }

    /// <summary>What a tip's line calls the Dealer when its tip names none.</summary>
    public const string DealerFallback = "Dealer";

    /// <summary>
    /// The jackpot 1956 shows popped on our table (<c>totalBetJackpotAmount</c>: above 0, the client plays its pop, TXC:590-603): Sunwin's amount
    /// when the core shared it here, or found nobody on the popped gates; 0 when nothing popped, or a brake held it (the round voided, an
    /// amount not known or contradicted, the guests not known, the escrow short) — never a number of our own.
    /// </summary>
    public static long PoppedAmount(LiveJackpotPop? pop) =>
        pop is { Reason: LiveJackpotReason.Shared or LiveJackpotReason.Nobody, Jackpot: > 0 and var amount } ? amount : 0;

    /// <summary>A player's own share of a pop shown (1956 <c>Jws</c>: the client reads only its own uid, TXC:595-597), paid to its wallet; null for none.</summary>
    public static TaiXiuLiveJackpotWin? OwnJackpot(LiveJackpotPop? pop, long playerId) =>
        PoppedAmount(pop) > 0 && pop!.Shares.FirstOrDefault(share => share.Wallet && share.PersonId == playerId) is { Won: > 0 } own
            ? new TaiXiuLiveJackpotWin(playerId, own.Won)
            : null;

    /// <summary>How long a Dealer round runs before its result (Sunwin's ~58 s a round, measured on its frames): its opening, when the feed missed it.</summary>
    public static readonly TimeSpan RoundBeforeItsResult = TimeSpan.FromSeconds(58);

    /// <summary>Our betting window on a Sunwin round we did not run: its 35 s of betting less our 3 s margin.</summary>
    public static readonly TimeSpan PlannedBetting = TimeSpan.FromSeconds(32);

    /// <summary>
    /// One of Sunwin's pops as 1963 lists it (§11.1, live-core-7; the owner's (b)): Sunwin's amount (0 when the feed recorded none), when its result
    /// came, its faces, the round, and its shares — those OUR table paid when it had a round there (the core's, players' and guests', a brake's as it
    /// left them, never made up), otherwise <paramref name="guests"/>: the virtual table's, shown only (<see cref="GuestShares"/>). The faces are the
    /// table's three dice then the mini slot's two (<c>"3,3,3,3,3"</c>): the history item draws four or five dice from them, unchecked
    /// (TaiXiuLiveStreamJackpotHistoryItemView.ts:86-97).
    /// </summary>
    public static TaiXiuLiveJackpotPopShown SunwinPopShown(LiveSunwinPop pop, IReadOnlyList<TaiXiuLiveJackpotWinnerShown> guests)
    {
        ArgumentNullException.ThrowIfNull(pop);
        ArgumentNullException.ThrowIfNull(guests);
        var faces = pop.ResultRaw is { Length: 3 } raw && TaiXiuLiveRules.TryReadDice(raw) is not null
            ? string.Join(',', raw[0], raw[1], raw[2], pop.JackpotRaw)
            : pop.JackpotRaw;
        return new TaiXiuLiveJackpotPopShown(
            pop.Jackpot ?? 0,
            pop.PoppedAt,
            faces,
            pop.SessionId,
            pop.Ours is { } ours ? [.. ours.Shares.Select(share => new TaiXiuLiveJackpotWinnerShown(share.Name, share.Won, share.Stake))] : guests);
    }

    /// <summary>A Dealer result among those the table holds, as the analytics' head shows it; null when it is not one of them, or not readable.</summary>
    public static TaiXiuLiveHistoryResult? ResultOf(IReadOnlyList<LiveResult> results, long sessionId) =>
        results.FirstOrDefault(result => result.SessionId == sessionId) is { } result && TaiXiuLiveRules.TryReadDice(result.ResultRaw) is not null
            ? new TaiXiuLiveHistoryResult(result.ResultRaw, result.SessionId, result.OpensAt ?? result.RecordedAt)
            : null;

    /// <summary>
    /// The shares of a Sunwin pop our table did not share (§11.1; the owner's (b), 2026-11-13: "nổ thật Sunwin, xếp hạng có khách ảo"): the
    /// guests the virtual table's plan puts on the popped <paramref name="gates"/> that round, sharing Sunwin's <paramref name="jackpot"/> by
    /// stake, by the core's own rule (<see cref="JackpotShares.Split"/>: floors, the coins left to the largest remainders) — best first, at
    /// most <paramref name="most"/>. 🔴 Shown only: never a row, never the ledger, never mixed into the core's pops. None without an amount,
    /// or with nobody on the gates.
    /// </summary>
    public static IReadOnlyList<TaiXiuLiveJackpotWinnerShown> GuestShares(
        long? jackpot,
        IReadOnlyList<short> gates,
        IReadOnlyList<(TaiXiuLiveGuestName Guest, short Gate, long Stake, DateTimeOffset At)> shown,
        int most)
    {
        ArgumentNullException.ThrowIfNull(gates);
        ArgumentNullException.ThrowIfNull(shown);
        if (jackpot is not > 0)
        {
            return [];
        }

        var stakes = shown.Where(bet => gates.Contains(bet.Gate))
            .Select(bet => new JackpotStake(bet.Guest.PlayerId, bet.Guest.DisplayName, bet.Stake))
            .ToList();
        return stakes.Count == 0
            ? []
            : [.. JackpotShares.Split(jackpot.Value, stakes).Take(most).Select(share => new TaiXiuLiveJackpotWinnerShown(share.DisplayName, share.Won, share.Stake))];
    }

    /// <summary>The most bets of guests a gate's list shows (1965; the view pages them by seven): the players' are all shown.</summary>
    public const int MostGuestBetsShown = 500;

    /// <summary>
    /// A round's bets as 1965 lists them (§4.9), gate by gate in order (Tài, Xỉu, Chẵn, Lẻ), each list by the time its bets were put down: the
    /// players' (the core's, live-core-6; every one of them) and the guests' as the table showed them (at most <see cref="MostGuestBetsShown"/> a gate).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<TaiXiuLiveAnalyticsBet>> AnalyticsBets(
        IReadOnlyList<LiveRoundBet> players,
        IReadOnlyList<(TaiXiuLiveGuestName Guest, short Gate, long Stake, DateTimeOffset At)> guests)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(guests);
        return
        [
            .. Rules.Gates.Select(gate => (IReadOnlyList<TaiXiuLiveAnalyticsBet>)
            [
                .. players.Where(bet => bet.Gate == gate)
                    .Select(bet => new TaiXiuLiveAnalyticsBet(bet.Amount, bet.DisplayName, bet.PlacedAt))
                    .Concat(guests.Where(bet => bet.Gate == gate)
                        .Take(MostGuestBetsShown)
                        .Select(bet => new TaiXiuLiveAnalyticsBet(bet.Stake, bet.Guest.DisplayName, bet.At)))
                    .OrderBy(bet => bet.At),
            ]),
        ];
    }
}
