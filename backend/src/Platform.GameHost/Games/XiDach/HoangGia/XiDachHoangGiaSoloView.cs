using System.Globalization;
using Games.XiDach;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Games.XiDach.HoangGia;

/// <summary>The one player of a solo table, as its frames name it: its id on the wire, name, avatar, wallet.</summary>
internal sealed record XiDachHoangGiaViewer(long PlayerId, string DisplayName, string Avatar, long Wallet, bool AutoDraw, int AutoDrawScore)
{
    public string ExternalId => PlayerId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// What a solo table's player sees at a moment (docs/THIET-KE-XI-HOANG-GIA.md §7.5, §8; PRV:136-225): its own hands' cards from the
/// deal, turned over in phase 7; the dealer's two cards face down until its reveal, each drawn card at its step; a hand's result at its
/// check or at "xét hết"; the dealer's pair at its reveal. Pure: the round as stored and a moment in, the whole state out — the
/// narrator adds the version and what just happened (<c>le</c>).
/// </summary>
internal static class XiDachHoangGiaSoloView
{
    /// <summary>The state of <paramref name="read"/>'s newest round for its owner at <paramref name="now"/>.</summary>
    public static XiDachHoangGiaSoloState Build(XiDachTableRead read, XiDachHoangGiaViewer viewer, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(viewer);
        if (!read.Table.Solo || read.Table.OwnerId != viewer.PlayerId)
        {
            throw new InvalidOperationException($"Xi Dach table {read.Table.Id} is not player {viewer.PlayerId}'s solo table.");
        }

        var tableId = XiDachHoangGiaWire.TableId(read.Table.Id);
        var seated = read.Seats.Any(seat => seat.PlayerId == viewer.PlayerId);
        var me = new XiDachHoangGiaLine(viewer.ExternalId, viewer.DisplayName, viewer.Avatar, viewer.Wallet, IsReady: true, BetAmount: null, XiDachHoangGiaWireHand.None);
        var autoDraw = XiDachHoangGiaFrames.AutoDraw(enabled: true, AutoDraw.LeastTarget);
        if (read.Round is not { } round)
        {
            // No round yet: the table waits in phase 0 for the driver's first.
            var at = Milliseconds(now);
            return new XiDachHoangGiaSoloState(0, tableId, 0, XiDachHoangGiaWire.PhaseStart, at, at, me, seated ? [XiDachHoangGiaWire.MayLeave] : [], [], null, [], [], [], null, [], [], null, null, autoDraw, false, null);
        }

        var timeline = XiDachHoangGiaTimeline.Of(round);
        var phase = timeline.PhaseAt(now);
        var stakes = round.StakesOf(viewer.PlayerId);
        var betting = phase.Number == XiDachHoangGiaWire.PhaseBetting;
        var settled = round.Status == XiDachRoundStatus.Settled && phase.Number >= XiDachHoangGiaWire.PhaseFinish;
        var dealt = round.DealtAt is { } dealtAt && now >= dealtAt;
        var shownOwn = round.DrawAt is { } drawAt && now >= drawAt;
        var settlement = settled ? XiDachRoundStore.SettlementOf(round) : null;

        var hands = dealt
            ? round.Hands
                .Where(hand => hand.Key.PlayerId == viewer.PlayerId)
                .OrderBy(hand => hand.Key.HandNo)
                .Select(hand => new XiDachHoangGiaSoloHand(hand.Key.HandNo, stakes.Mains[hand.Key.HandNo], OwnHand(round, timeline, hand, now, shownOwn)))
                .ToList()
            : [];
        var dealer = dealt ? DealerHand(round, timeline, now) : null;

        var sides = new List<XiDachHoangGiaSoloSide>();
        if (stakes.DealerPair > 0)
        {
            sides.Add(new XiDachHoangGiaSoloSide(0, DealerPairGate, stakes.DealerPair));
        }

        for (var hand = 0; hand < HandKey.SoloHands; hand++)
        {
            if (stakes.PlayerPairs[hand] > 0)
            {
                sides.Add(new XiDachHoangGiaSoloSide(hand, PlayerPairGate, stakes.PlayerPairs[hand]));
            }
        }

        var results = new List<XiDachHoangGiaSoloSideResult>();
        if (stakes.DealerPair > 0 && timeline.DealerRevealed(now))
        {
            var pair = Showdown.IsPair(round.DealerCards);
            results.Add(new XiDachHoangGiaSoloSideResult(0, DealerPairGate, pair, pair ? WonBy(stakes.DealerPair) : stakes.DealerPair));
        }

        foreach (var hand in round.Hands.Where(h => h.Key.PlayerId == viewer.PlayerId && stakes.PlayerPairs[h.Key.HandNo] > 0))
        {
            if (shownOwn)
            {
                var stake = stakes.PlayerPairs[hand.Key.HandNo];
                var pair = Showdown.IsPair(hand.Cards);
                results.Add(new XiDachHoangGiaSoloSideResult(hand.Key.HandNo, PlayerPairGate, pair, pair ? WonBy(stake) : stake));
            }
        }

        var turn = round is { Status: XiDachRoundStatus.Drawing, TurnHand: { } turnHand, TurnEndsAt: { } turnEnds } && shownOwn
            ? ((int, long, long)?)(turnHand, Milliseconds(turnEnds - XiDachVariants.HoangGia.Timings.SoloTurn), Milliseconds(turnEnds))
            : null;
        var actions = Actions(round, phase, stakes, seated, settled, turn is not null && round.Hands.Any(h => h.Key == new HandKey(viewer.PlayerId, turn.Value.Item1) && !h.IsDone && !h.AutoDrawn));
        var bettable = betting ? Bettable(stakes) : [];
        IReadOnlyList<(int, long)>? winnings = settlement is null
            ? null
            : [.. round.Hands
                .Where(hand => hand.Key.PlayerId == viewer.PlayerId)
                .Select(hand => (hand.Key.HandNo, Returned: Paytable.MainReturned(stakes.Mains[hand.Key.HandNo], settlement.Results[hand.Key])))
                .Where(won => won.Returned > 0)];

        return new XiDachHoangGiaSoloState(
            0,
            tableId,
            round.Gn,
            phase.Number,
            Milliseconds(phase.Starts),
            Milliseconds(phase.Ends),
            me with { BetAmount = stakes.Mains[0] },
            actions,
            hands,
            dealer,
            [.. Enumerable.Range(0, HandKey.SoloHands).Where(hand => stakes.Mains[hand] > 0).Select(hand => (hand, stakes.Mains[hand]))],
            sides,
            results,
            turn,
            [.. timeline.CheckedAlone(now).Where(key => key.PlayerId == viewer.PlayerId).Select(key => key.HandNo)],
            bettable,
            betting ? (Milliseconds(round.BettingAt), Milliseconds(round.ClosesAt)) : null,
            winnings,
            autoDraw,
            false,
            null);
    }

    /// <summary>The client's side gates of a solo hand (PRV:899-901): 1 the dealer's pair (middle hand), 2 the hand's own pair.</summary>
    public const int DealerPairGate = 1;

    public const int PlayerPairGate = 2;

    /// <summary>What a won pair bet is shown as: one eats fifteen — the win, the stake apart (FinishState3966.ts:149 adds a fifteenth back).</summary>
    private static long WonBy(long stake) => checked(stake * (Paytable.PairReturnMultiple - 1));

    private static XiDachHoangGiaWireHand OwnHand(XiDachRoundRow round, XiDachHoangGiaTimeline timeline, XiDachHandRow hand, DateTimeOffset now, bool shown)
    {
        var cards = hand.Cards;
        var value = hand.Hand;
        var resultShown = timeline.ResultShown(hand.Key, now);
        string? winLose = null;
        long won = 0;
        if (resultShown && hand.DealerCount is { } count)
        {
            var result = Showdown.Of(value, Hand.Of([.. round.DealerCards.Take(count)]));
            winLose = ResultWord(result);
            var stake = round.MainOn(hand.Key);
            won = result switch
            {
                HandResult.WinDouble or HandResult.Win => Paytable.MainReturned(stake, result) - stake,
                HandResult.Tie => 0,
                _ => -stake - Paytable.MainExtra(stake, result),
            };
        }

        // Its own cards from the deal (the client keeps them face down until phase 7, PRV:292-329); turned over from phase 7 on.
        return new XiDachHoangGiaWireHand(
            cards.Count,
            [.. cards.Select(card => card.Code)],
            hand.Stood && shown,
            shown,
            shown ? Score(value) : "0",
            shown ? Strength(value, hand.IsDone, Hand.PlayerAge) : null,
            winLose,
            won);
    }

    private static XiDachHoangGiaWireHand DealerHand(XiDachRoundRow round, XiDachHoangGiaTimeline timeline, DateTimeOffset now)
    {
        var count = timeline.DealerCount(now);
        var shown = timeline.DealerShown(now);
        if (shown.Count == 0)
        {
            return new XiDachHoangGiaWireHand(count, [], false, false, "0", null, null, 0);
        }

        var value = Hand.Of(shown);
        return new XiDachHoangGiaWireHand(shown.Count, [.. shown.Select(card => card.Code)], false, true, Score(value), Strength(value, done: false, Hand.DealerAge), null, 0);
    }

    private static List<string> Actions(XiDachRoundRow round, XiDachHoangGiaPhase phase, PlayerStakes stakes, bool seated, bool settled, bool mayDraw)
    {
        var actions = new List<string>();
        if (phase.Number == XiDachHoangGiaWire.PhaseBetting)
        {
            actions.Add(XiDachHoangGiaWire.MayBet);
            actions.Add(XiDachHoangGiaWire.MaySideBet);
            if (stakes.Mains[0] > 0)
            {
                actions.Add(XiDachHoangGiaWire.MayConfirmBet);
            }
        }

        if (phase.Number == XiDachHoangGiaWire.PhaseDraw && mayDraw)
        {
            actions.Add(XiDachHoangGiaWire.MayDraw);
            actions.Add(XiDachHoangGiaWire.MayStand);
        }

        if (settled)
        {
            actions.Add(XiDachHoangGiaWire.MayNextGame);
        }

        // Leave when no money of the player stands in the round: before its bets, after its settlement, or a round it sat out.
        if (seated && (stakes.MainTotal == 0 && stakes.DealerPair == 0 && stakes.PlayerPairs.All(p => p == 0)
                       || settled || round.Status is XiDachRoundStatus.Empty or XiDachRoundStatus.Voided))
        {
            actions.Add(XiDachHoangGiaWire.MayLeave);
        }

        return actions;
    }

    /// <summary>
    /// <c>pac</c>: the middle hand is open to a main bet, the left and right ones once it has one (Q17); each hand with a main bet is open
    /// to its own pair, the middle one to the dealer's.
    /// </summary>
    private static List<(int, IReadOnlyList<int>)> Bettable(PlayerStakes stakes)
    {
        var open = new List<(int, IReadOnlyList<int>)>();
        for (var hand = 0; hand < HandKey.SoloHands; hand++)
        {
            if (hand > 0 && stakes.Mains[0] <= 0)
            {
                continue;
            }

            IReadOnlyList<int> gates = stakes.Mains[hand] <= 0 ? [] : hand == 0 ? [DealerPairGate, PlayerPairGate] : [PlayerPairGate];
            open.Add((hand, gates));
        }

        return open;
    }

    /// <summary>A score as the client shows it (Q3): "low/high" while an ace gives two totals under 21, one total otherwise.</summary>
    internal static string Score(Hand hand) =>
        hand.HasTwoTotals && hand.Total <= Hand.Best
            ? string.Create(CultureInfo.InvariantCulture, $"{hand.Low}/{hand.Total}")
            : hand.Total.ToString(CultureInfo.InvariantCulture);

    /// <summary>A hand's strength word (CFG:217-226): its kind; a player's hand done under its age is "non".</summary>
    internal static string Strength(Hand hand, bool done, int age) => hand.Kind switch
    {
        HandKind.DoubleAces => XiDachHoangGiaWire.DoubleAces,
        HandKind.Blackjack => XiDachHoangGiaWire.Blackjack,
        HandKind.FiveCards => XiDachHoangGiaWire.FiveCards,
        HandKind.Busted => XiDachHoangGiaWire.Busted,
        HandKind.OverPoint => XiDachHoangGiaWire.OverPoint,
        _ when done && hand.IsUnderage(age) => XiDachHoangGiaWire.LowerPoint,
        _ => XiDachHoangGiaWire.Point,
    };

    internal static string ResultWord(HandResult result) => result switch
    {
        HandResult.WinDouble => XiDachHoangGiaWire.WinDouble,
        HandResult.Win => XiDachHoangGiaWire.Win,
        HandResult.Tie => XiDachHoangGiaWire.Tie,
        HandResult.Lose => XiDachHoangGiaWire.Lose,
        _ => XiDachHoangGiaWire.LoseDouble,
    };

    internal static long Milliseconds(DateTimeOffset at) => at.ToUnixTimeMilliseconds();
}
