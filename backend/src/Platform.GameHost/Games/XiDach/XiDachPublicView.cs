using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// What one seat of a public table sees at a moment (docs/THIET-KE-XI-HOANG-GIA.md §7.2, §8; PUB:1781-1829). Its own cards from phase 7 (the
/// first phase-7 frame must carry them: the client turns them over once, PUB:1338-1355); another player's cards — even a card it just drew —
/// only once that hand is turned over: a natural at the start of phase 7, a check of the dealer, "xét hết"; until then its count, whether it
/// stood, nothing else. The dealer as at a solo table. A pair bet's result only with the cards it names: the player's own pair with its cards,
/// the dealer's pair with the dealer's, a cross bet on X with X's. A guest (§19) sits among the players as it came: its bet from the moment
/// it shows, its wallet as its seat shows it (less its bet while the round is live), its cards hidden as another player's are. Pure.
/// </summary>
internal static class XiDachPublicView
{
    /// <summary>A public table's pair gates on the wire (PUB:1123-1143): 1 the dealer's pair, 2 the player's own — a cross bet is on a pair, 2.</summary>
    public const int DealerPairGate = 1;

    public const int PlayerPairGate = 2;

    /// <summary>What a seat with no name to show is called.</summary>
    private const string Nameless = "Người chơi";

    public static XiDachPublicState Build(XiDachTableRead read, XiDachViewer viewer, IReadOnlyDictionary<long, long> wallets, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(wallets);
        if (read.Table.Solo)
        {
            throw new InvalidOperationException($"Xi Dach table {read.Table.Id} is a solo table.");
        }

        var tableId = XiDachWire.TableId(read.Table.Id);
        var autoDraw = XiDachFrames.AutoDraw(viewer.AutoDraw, viewer.AutoDrawScore);
        var round = read.Round;
        var guests = read.Guests.ToDictionary(guest => guest.PlayerId);

        // Players and guests in the order they came (a stable sort: seats keep their own order), then those of the round no longer seated.
        var people = read.Seats.Select(seat => (seat.PlayerId, seat.JoinedAt))
            .Concat(read.Guests.Select(guest => (guest.PlayerId, guest.JoinedAt)))
            .OrderBy(seat => seat.JoinedAt)
            .Select(seat => seat.PlayerId)
            .Concat(round?.Positions.Select(position => position.PlayerId) ?? [])
            .Concat(round?.GuestBets.Select(bet => bet.PlayerId) ?? [])
            .Distinct()
            .ToList();
        var seated = read.Seats.Any(seat => seat.PlayerId == viewer.PlayerId);
        string Name(long player) => player == viewer.PlayerId ? viewer.DisplayName : read.Names?.GetValueOrDefault(player) ?? Nameless;

        // A guest's bet shows from its moment; while the round is live its seat's wallet shows less it, as a player's balance does.
        XiDachGuestBet? ShownBet(long player) => round?.GuestBetOf(player) is { } bet && bet.ShownAt <= now ? bet : null;
        long Wallet(long player)
        {
            if (player == viewer.PlayerId)
            {
                return viewer.Wallet;
            }

            if (!guests.TryGetValue(player, out var guest))
            {
                return wallets.GetValueOrDefault(player);
            }

            return round is { Status: XiDachRoundStatus.Betting or XiDachRoundStatus.Drawing or XiDachRoundStatus.Dealer } && ShownBet(player) is { } bet
                ? Math.Max(0, guest.WalletShown - bet.Amount)
                : guest.WalletShown;
        }

        if (round is null)
        {
            var at = XiDachSoloView.Milliseconds(now);
            XiDachLine Bare(long player) => new(Id(player), Name(player), Cc30Rest.AvatarOf(player), Wallet(player), false, 0, XiDachWireHand.None);
            return new XiDachPublicState(
                0, tableId, 0, XiDachWire.PhaseStart, at, at, Bare(viewer.PlayerId),
                [.. people.Where(player => player != viewer.PlayerId).Select(Bare), Dealer(XiDachWireHand.None)],
                seated ? [XiDachWire.MayLeave, XiDachWire.MayJoinSolo] : [], [], [], [], [], [], [], [], [], [], null, autoDraw, false, null);
        }

        var timeline = XiDachTimeline.Of(round);
        var phase = timeline.PhaseAt(now);
        var dealt = round.DealtAt is { } dealtAt && now >= dealtAt;
        var ownShown = round.DrawAt is { } drawAt && now >= drawAt;
        var dealerShown = timeline.DealerRevealed(now);
        var settled = round.Status == XiDachRoundStatus.Settled && phase.Number >= XiDachWire.PhaseFinish;
        XiDachHandRow? HandOf(long player) => dealt ? round.Hands.SingleOrDefault(hand => hand.Key == new HandKey(player, 0)) : null;

        // A hand is turned over for everyone at its result's moment; its owner sees its cards from phase 7.
        bool Revealed(long player) => HandOf(player) is { } hand && timeline.ResultShown(hand.Key, now);
        bool KnownTo(long player) => Revealed(player) || (player == viewer.PlayerId && ownShown);

        // A main bet on hand 0: a player's, or a guest's once it shows.
        long MainOf(long player) => round.IsGuest(new HandKey(player, 0)) ? ShownBet(player)?.Amount ?? 0 : round.MainOn(new HandKey(player, 0));

        XiDachLine Line(long player)
        {
            var main = MainOf(player);
            var hand = HandOf(player) is { } row ? HandView(round, timeline, row, main, player == viewer.PlayerId, ownShown, now) : XiDachWireHand.None;
            return new XiDachLine(Id(player), Name(player), Cc30Rest.AvatarOf(player), Wallet(player), main > 0, main, hand);
        }

        var dealerHand = dealt ? DealerHand(timeline, now) : XiDachWireHand.None;
        var mine = round.StakesOf(viewer.PlayerId);
        var others = people.Where(player => player != viewer.PlayerId).ToList();

        // A cross bet may go on a player seated with a main bet, or on a guest seated whose bet shows (§19.3) — as the store admits them.
        var crossable = phase.Number == XiDachWire.PhaseBetting
            ? others.Where(player => MainOf(player) > 0 && (read.Seats.Any(seat => seat.PlayerId == player) || guests.ContainsKey(player)))
                .Select(player => new XiDachCross(Id(player), PlayerPairGate, MainOf(player)))
                .ToList()
            : [];
        var myCrosses = mine.Crosses.Where(cross => cross.Value > 0).Select(cross => new XiDachCross(Id(cross.Key), PlayerPairGate, cross.Value)).ToList();
        var othersCrosses = round.Bets
            .Where(bet => bet.Gate == BetGate.Cross && bet.PlayerId != viewer.PlayerId)
            .GroupBy(bet => bet.TargetId!.Value)
            .Select(target => new XiDachCross(Id(target.Key), PlayerPairGate, target.Sum(bet => bet.Total)))
            .ToList();

        static XiDachSideResult? PairResult(int gate, long stake, bool shown, IReadOnlyList<Card> cards) =>
            stake > 0 && shown ? Result(gate, Showdown.IsPair(cards), stake) : null;
        IReadOnlyList<XiDachSideResult> SideResults(long player)
        {
            var stakes = round.StakesOf(player);
            var results = new List<XiDachSideResult>();
            if (PairResult(DealerPairGate, stakes.DealerPair, dealerShown, round.DealerCards) is { } dealerPair)
            {
                results.Add(dealerPair);
            }

            if (HandOf(player) is { } hand && PairResult(PlayerPairGate, stakes.PlayerPairs[0], KnownTo(player), hand.Cards) is { } ownPair)
            {
                results.Add(ownPair);
            }

            return results;
        }

        IReadOnlyList<XiDachCrossResult> CrossResults(long bettor) =>
            [.. round.StakesOf(bettor).Crosses
                .Where(cross => cross.Value > 0 && KnownTo(cross.Key) && HandOf(cross.Key) is not null)
                .Select(cross => new XiDachCrossResult(Id(cross.Key), PlayerPairGate, Showdown.IsPair(HandOf(cross.Key)!.Cards), Shown(Showdown.IsPair(HandOf(cross.Key)!.Cards), cross.Value)))];

        var settlement = settled ? XiDachRoundStore.SettlementOf(round) : null;
        var myHand = HandOf(viewer.PlayerId);
        var hasStake = round.Positions.Any(position => position.PlayerId == viewer.PlayerId) && round.Status is XiDachRoundStatus.Betting or XiDachRoundStatus.Drawing or XiDachRoundStatus.Dealer;
        var actions = new List<string>();
        if (phase.Number == XiDachWire.PhaseBetting && seated)
        {
            actions.Add(XiDachWire.MayBet);
            actions.Add(XiDachWire.MaySideBet);
        }

        // A hand fixed at the deal — a natural on either side — is offered no draw and no stand (R6, Q5; the review of 2026-11-07, 2).
        if (phase.Number == XiDachWire.PhaseDraw && myHand is { IsDone: false, DealerCount: null })
        {
            if (!myHand.AutoDrawn)
            {
                actions.Add(XiDachWire.MayDraw);
            }

            actions.Add(XiDachWire.MayStand);
        }

        if (seated && !hasStake)
        {
            actions.Add(XiDachWire.MayLeave);
            actions.Add(XiDachWire.MayJoinSolo);
        }

        return new XiDachPublicState(
            0,
            tableId,
            round.Gn,
            phase.Number,
            XiDachSoloView.Milliseconds(phase.Starts),
            XiDachSoloView.Milliseconds(phase.Ends),
            Line(viewer.PlayerId),
            [.. others.Select(Line), Dealer(dealerHand)],
            actions,
            [.. Sides(mine)],
            [.. others.Select(player => (Id(player), (IReadOnlyList<XiDachSide>)[.. Sides(round.StakesOf(player))]))],
            crossable,
            myCrosses,
            othersCrosses,
            SideResults(viewer.PlayerId),
            [.. others.Select(player => (Id(player), SideResults(player)))],
            CrossResults(viewer.PlayerId),
            [.. others.Select(player => (Id(player), CrossResults(player)))],
            settlement is null ? null : [.. settlement.Players.Where(player => player.Returned > 0).Select(player => (Id(player.PlayerId), player.Returned))],
            autoDraw,
            false,
            null);
    }

    /// <summary>
    /// What changed for a seat since its last frame, <c>le</c> (PUB:893-939, 1165-1211, 1306-1308, 1647-1779): <c>dl</c> the players whose results
    /// the dealer now collects or pays; <c>bad</c>/<c>ai</c> its own "chống non"; <c>iPAPs</c> "xét hết"; <c>wnb</c> the warning to bet;
    /// <c>lps</c>/<c>jps</c> who left and came; <c>lbds</c>/<c>lob</c> the others' new side and cross bets, for their chips to fly.
    /// </summary>
    public static JsonObject? Events(XiDachPublicState? before, XiDachPublicState now, XiDachTableRead read, XiDachViewer viewer, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(read);
        var events = new JsonObject();
        var sameRound = before is not null && before.GameNumber == now.GameNumber;
        if (sameRound)
        {
            var settled = Settled(now).Except(Settled(before!)).ToList();
            if (settled.Count > 0)
            {
                events["dl"] = string.Join(',', settled);
            }

            if (read.Round is { } round
                && round.Hands.Any(hand => hand.Key.PlayerId == viewer.PlayerId && hand.AutoDrawn)
                && now.Me.Hand.NumOfCards > before!.Me.Hand.NumOfCards)
            {
                events["bad"] = 1;
                events["ai"] = 1;
            }

            var newSides = new JsonObject();
            foreach (var (player, sides) in now.OthersSides)
            {
                var was = before!.OthersSides.FirstOrDefault(other => other.Player == player).Sides ?? [];
                var grew = sides.Select(side => new XiDachSide(side.Gate, side.Amount - was.Where(old => old.Gate == side.Gate).Sum(old => old.Amount)))
                    .Where(side => side.Amount > 0)
                    .ToList();
                if (grew.Count > 0)
                {
                    newSides[player] = string.Join(',', grew.Select(side => string.Create(CultureInfo.InvariantCulture, $"{side.Gate}:{side.Amount}")));
                }
            }

            if (newSides.Count > 0)
            {
                events["lbds"] = newSides;
            }
        }

        if (now.Phase == XiDachWire.PhaseResult && (!sameRound || before!.Phase != XiDachWire.PhaseResult)
            && read.Round is { } checking && XiDachTimeline.Of(checking).CheckingAll(at))
        {
            events["iPAPs"] = 1;
        }

        if (now.Phase == XiDachWire.PhaseBetting && (!sameRound || before!.Phase != XiDachWire.PhaseBetting)
            && read.Seats.FirstOrDefault(seat => seat.PlayerId == viewer.PlayerId) is { IdleRounds: >= XiDachRoundStore.IdleWarningFrom })
        {
            events["wnb"] = 1;
        }

        if (before is not null)
        {
            var then = before.Others.Select(line => line.ExternalId).ToHashSet();
            var present = now.Others.Select(line => line.ExternalId).ToHashSet();
            var left = then.Except(present).Where(id => id != XiDachWire.DealerId).ToList();
            var came = now.Others.Where(line => line.ExternalId != XiDachWire.DealerId && !then.Contains(line.ExternalId)).ToList();
            if (left.Count > 0)
            {
                events["lps"] = string.Join(',', left);
            }

            if (came.Count > 0)
            {
                events["jps"] = string.Join(',', came.Select(line => line.ToWire()));
            }
        }

        return events.Count > 0 ? events : null;
    }

    /// <summary>The players whose results a frame shows for the dealer to collect or pay: a main hand not tied, or any side or cross result.</summary>
    private static IEnumerable<string> Settled(XiDachPublicState state)
    {
        var lines = state.Others.Prepend(state.Me).Where(line => line.ExternalId != XiDachWire.DealerId);
        foreach (var line in lines.Where(line => line.Hand.WinLose is { } result && result != XiDachWire.Tie))
        {
            yield return line.ExternalId;
        }

        if (state.MySideResults.Count > 0 || state.MyCrossResults.Count > 0)
        {
            yield return state.Me.ExternalId;
        }

        foreach (var (player, results) in state.OthersSideResults.Where(other => other.Results.Count > 0))
        {
            yield return player;
        }

        foreach (var (player, results) in state.OthersCrossResults.Where(other => other.Results.Count > 0))
        {
            yield return player;
        }
    }

    private static XiDachWireHand HandView(XiDachRoundRow round, XiDachTimeline timeline, XiDachHandRow hand, long stake, bool mine, bool ownShown, DateTimeOffset now)
    {
        var value = hand.Hand;
        var revealed = timeline.ResultShown(hand.Key, now);
        var known = revealed || (mine && ownShown);
        string? winLose = null;
        long won = 0;
        if (revealed && hand.DealerCount is { } count)
        {
            var result = Showdown.Of(value, Hand.Of([.. round.DealerCards.Take(count)]));
            winLose = XiDachSoloView.ResultWord(result);
            won = result switch
            {
                HandResult.WinDouble or HandResult.Win => Paytable.MainReturned(stake, result) - stake,
                HandResult.Tie => 0,
                _ => -stake - Paytable.MainExtra(stake, result),
            };
        }

        // A hand the viewer may not see shows "Dằn" once its player stood or the draw phase is over — both fields from that one value: a hand
        // that stopped by itself (quắc, 21, five cards) looks like one still deciding until then; its line tells nothing its cards did (§8;
        // review 2026-11-06, M2).
        var standShown = ownShown && (hand.Stood || (round.HostAt is { } hostAt && now >= hostAt));
        string? strength = known
            ? XiDachSoloView.Strength(value, hand.IsDone, global::Games.XiDach.Hand.PlayerAge)
            : standShown ? Stand : null;
        return new XiDachWireHand(
            hand.Cards.Count,
            known ? [.. hand.Cards.Select(card => card.Code)] : [],
            known ? hand.Stood && ownShown : standShown,
            revealed,
            known ? XiDachSoloView.Score(value) : "0",
            strength,
            winLose,
            won);
    }

    private static XiDachWireHand DealerHand(XiDachTimeline timeline, DateTimeOffset now)
    {
        var count = timeline.DealerCount(now);
        var shown = timeline.DealerShown(now);
        if (shown.Count == 0)
        {
            return new XiDachWireHand(count, [], false, false, "0", null, null, 0);
        }

        var value = global::Games.XiDach.Hand.Of(shown);
        return new XiDachWireHand(shown.Count, [.. shown.Select(card => card.Code)], false, true, XiDachSoloView.Score(value), XiDachSoloView.Strength(value, done: false, global::Games.XiDach.Hand.DealerAge), null, 0);
    }

    /// <summary>The dealer's line: no name, no money, no bet (PUB:1107-1121 throws on one).</summary>
    private static XiDachLine Dealer(XiDachWireHand hand) => new(XiDachWire.DealerId, string.Empty, string.Empty, 0, false, null, hand);

    private static IEnumerable<XiDachSide> Sides(PlayerStakes stakes)
    {
        if (stakes.DealerPair > 0)
        {
            yield return new XiDachSide(DealerPairGate, stakes.DealerPair);
        }

        if (stakes.PlayerPairs[0] > 0)
        {
            yield return new XiDachSide(PlayerPairGate, stakes.PlayerPairs[0]);
        }
    }

    private static XiDachSideResult Result(int gate, bool won, long stake) => new(gate, won, Shown(won, stake));

    /// <summary>A pair bet's amount as shown: the win alone when it won (fifteen times, the client adds the stake back), the stake when lost.</summary>
    private static long Shown(bool won, long stake) => won ? checked(stake * (Paytable.PairReturnMultiple - 1)) : stake;

    /// <summary>"Dằn" (CFG:225 DAN): another player's hand that stood, its points unseen.</summary>
    private const string Stand = "STAND";

    private static string Id(long player) => player.ToString(CultureInfo.InvariantCulture);
}
