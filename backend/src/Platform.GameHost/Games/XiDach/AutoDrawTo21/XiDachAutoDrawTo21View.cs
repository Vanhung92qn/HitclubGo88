using System.Globalization;
using System.Text.Json.Nodes;
using Games.XiDach;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.XiDach;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Games.XiDach.AutoDrawTo21;

/// <summary>The player a socket at an AutoDrawTo21 table is: its id on the wire, its name, avatar and wallet, its "chống non" setting.</summary>
internal sealed record XiDachAutoDrawTo21Viewer(long PlayerId, string DisplayName, string Avatar, long Wallet, bool AutoDraw, int AutoDrawScore)
{
    public string ExternalId => PlayerId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// What one seat of an AutoDrawTo21 table sees at a moment (docs/cong/go88/HOP-DONG-XI-DACH.md §3, L7): the player frame the Ktek client reads.
/// Its own cards from the deal — the client checks their count as it deals (GAME:192-230, W9) and turns them over itself —, its own pair's
/// result from phase 7; another player's cards, score, strength and result only once that hand is turned over: a natural at the start of
/// phase 7, a check of the dealer, "xét hết"; until then its count, and "Dằn" once it stood or the draws are over. The dealer's cards face
/// down until its reveal, each drawn card at its step. A pair bet's result only with the cards it names. A line is cut to 14 fields until
/// its hand's result (W10). A guest (docs/THIET-KE-XI-HOANG-GIA.md §19) sits among the players as it came: its bet from the moment it shows,
/// its wallet as its seat shows it — less its bet while the round is live —, its cards hidden as another player's are. Pure.
/// </summary>
internal static class XiDachAutoDrawTo21View
{
    /// <summary>What a seat with no name to show is called.</summary>
    private const string Nameless = "Người chơi";

    /// <summary>The dealer's seat, on the wire beside the players' (KT:86-110): a table of 4 players has 5 seats.</summary>
    public const int DealerSeats = 1;

    /// <summary>The table part of a table frame: its seats with the dealer's.</summary>
    public static XiDachAutoDrawTo21TableInfo TableOf(XiDachTableRow table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new XiDachAutoDrawTo21TableInfo(
            XiDachAutoDrawTo21Wire.TableId(table.Id), table.Id, table.Capacity + DealerSeats, table.Stake, table.Entry, table.MainMost, table.SideMost);
    }

    /// <summary>A table of the lobby's list: its seats taken and its seats, both with the dealer's (docs/cong/go88/HOP-DONG-XI-DACH.md §10.2).</summary>
    public static XiDachAutoDrawTo21ListedTable Listed(XiDachTableRow table, int seated)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new XiDachAutoDrawTo21ListedTable(XiDachAutoDrawTo21Wire.TableId(table.Id), table.Stake, table.Entry, seated + DealerSeats, table.Capacity + DealerSeats);
    }

    public static XiDachAutoDrawTo21PlayerState Build(XiDachTableRead read, XiDachAutoDrawTo21Viewer viewer, IReadOnlyDictionary<long, long> wallets, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(wallets);
        var tableId = XiDachAutoDrawTo21Wire.TableId(read.Table.Id);
        var autoDraw = XiDachAutoDrawTo21Frames.AutoDraw(viewer.AutoDraw, viewer.AutoDrawScore);
        var round = read.Round;
        var guests = read.Guests.ToDictionary(guest => guest.PlayerId);

        // The players and the guests in the order they came, then those of the round no longer seated.
        var people = read.Seats.Select(seat => (seat.PlayerId, seat.JoinedAt))
            .Concat(read.Guests.Select(guest => (guest.PlayerId, guest.JoinedAt)))
            .OrderBy(seat => seat.JoinedAt)
            .Select(seat => seat.PlayerId)
            .Concat(round?.Positions.Select(position => position.PlayerId) ?? [])
            .Concat(round?.GuestBets.Select(bet => bet.PlayerId) ?? [])
            .Distinct()
            .ToList();
        var others = people.Where(player => player != viewer.PlayerId).ToList();
        var seated = read.Seats.Any(seat => seat.PlayerId == viewer.PlayerId);
        string Name(long player) => player == viewer.PlayerId ? viewer.DisplayName : read.Names?.GetValueOrDefault(player) ?? Nameless;
        string Avatar(long player) => player == viewer.PlayerId ? viewer.Avatar : Cc30Rest.AvatarOf(player, read.Avatars.TryGetValue(player, out var chosen) ? chosen : null);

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
            var at = Milliseconds(now);
            XiDachAutoDrawTo21Line Bare(long player) =>
                new(Id(player), Name(player), Avatar(player), Wallet(player), IsReady: false, IsHost: false, BetAmount: 0, XiDachAutoDrawTo21WireHand.None);
            var bare = Bare(viewer.PlayerId);
            return new XiDachAutoDrawTo21PlayerState(
                tableId, 0, null, XiDachAutoDrawTo21Wire.PhaseStart, at, at, bare, [bare, .. others.Select(Bare), Dealer(XiDachAutoDrawTo21WireHand.None)],
                seated ? [XiDachAutoDrawTo21Wire.MayLeave] : [], [], [], [], [], [], [], [], [], [], null, [], autoDraw, null);
        }

        var timeline = XiDachAutoDrawTo21Timeline.Of(round);
        var phase = timeline.PhaseAt(now);
        var dealt = round.DealtAt is { } dealtAt && now >= dealtAt;
        var drawing = round.DrawAt is { } drawAt && now >= drawAt;
        var dealerShown = timeline.DealerRevealed(now);
        var settled = round.Status == XiDachRoundStatus.Settled && phase.Number >= XiDachAutoDrawTo21Wire.PhaseFinish;
        XiDachHandRow? HandOf(long player) => dealt ? round.Hands.SingleOrDefault(hand => hand.PlayerId == player) : null;

        // A hand is turned over for everyone at its result's moment; a pair on it is known to its owner from phase 7.
        bool Revealed(long player) => HandOf(player) is not null && timeline.ResultShown(player, now);
        bool PairKnownTo(long player) => Revealed(player) || (player == viewer.PlayerId && drawing);

        // A main bet: a player's, or a guest's once it shows.
        long MainOf(long player) => round.IsGuest(player) ? ShownBet(player)?.Amount ?? 0 : round.MainOn(player);

        XiDachAutoDrawTo21Line Line(long player)
        {
            var main = MainOf(player);
            var hand = HandOf(player) is { } row ? HandView(round, timeline, row, main, player == viewer.PlayerId, drawing, now) : XiDachAutoDrawTo21WireHand.None;
            return new XiDachAutoDrawTo21Line(Id(player), Name(player), Avatar(player), Wallet(player), main > 0, IsHost: false, main, hand);
        }

        var mine = round.StakesOf(viewer.PlayerId);

        // A cross bet goes on a player seated with a main bet, or on a guest seated whose bet shows, while bets are taken — as the store admits it.
        var crossable = phase.Number == XiDachAutoDrawTo21Wire.PhaseBetting
            ? others.Where(player => MainOf(player) > 0 && (guests.ContainsKey(player) || read.Seats.Any(seat => seat.PlayerId == player)))
                .Select(player => new XiDachAutoDrawTo21Cross(Id(player), XiDachAutoDrawTo21Wire.PlayerPairGate, MainOf(player)))
                .ToList()
            : [];
        var myCrosses = mine.Crosses.Where(cross => cross.Value > 0)
            .Select(cross => new XiDachAutoDrawTo21Cross(Id(cross.Key), XiDachAutoDrawTo21Wire.PlayerPairGate, cross.Value))
            .ToList();
        var othersCrosses = round.Bets
            .Where(bet => bet.Gate == BetGate.Cross && bet.PlayerId != viewer.PlayerId)
            .GroupBy(bet => bet.TargetId!.Value)
            .OrderBy(target => target.Key)
            .Select(target => new XiDachAutoDrawTo21Cross(Id(target.Key), XiDachAutoDrawTo21Wire.PlayerPairGate, target.Sum(bet => bet.Total)))
            .ToList();

        IReadOnlyList<XiDachAutoDrawTo21SideResult> SideResults(long player)
        {
            var stakes = round.StakesOf(player);
            var results = new List<XiDachAutoDrawTo21SideResult>();
            if (stakes.DealerPair > 0 && dealerShown)
            {
                results.Add(Result(XiDachAutoDrawTo21Wire.DealerPairGate, Showdown.IsPair(round.DealerCards), stakes.DealerPair));
            }

            if (stakes.PlayerPair > 0 && HandOf(player) is { } hand && PairKnownTo(player))
            {
                results.Add(Result(XiDachAutoDrawTo21Wire.PlayerPairGate, Showdown.IsPair(hand.Cards), stakes.PlayerPair));
            }

            return results;
        }

        IReadOnlyList<XiDachAutoDrawTo21CrossResult> CrossResults(long bettor) =>
            [.. round.StakesOf(bettor).Crosses
                .Where(cross => cross.Value > 0 && PairKnownTo(cross.Key) && HandOf(cross.Key) is not null)
                .OrderBy(cross => cross.Key)
                .Select(cross =>
                {
                    var won = Showdown.IsPair(HandOf(cross.Key)!.Cards);
                    return new XiDachAutoDrawTo21CrossResult(Id(cross.Key), XiDachAutoDrawTo21Wire.PlayerPairGate, won, Shown(won, cross.Value));
                })];

        var myHand = HandOf(viewer.PlayerId);
        var hasStake = round.Positions.Any(position => position.PlayerId == viewer.PlayerId)
                       && round.Status is XiDachRoundStatus.Betting or XiDachRoundStatus.Drawing or XiDachRoundStatus.Dealer;
        var actions = new List<string>();
        if (phase.Number == XiDachAutoDrawTo21Wire.PhaseBetting && seated)
        {
            actions.Add(XiDachAutoDrawTo21Wire.MayBet);
            actions.Add(XiDachAutoDrawTo21Wire.MaySideBet);
        }

        // A hand fixed at the deal — a natural on either side — is offered no draw and no stand (R6, Q5).
        if (phase.Number == XiDachAutoDrawTo21Wire.PhaseDraw && myHand is { IsDone: false, DealerCount: null })
        {
            if (!myHand.AutoDrawn)
            {
                actions.Add(XiDachAutoDrawTo21Wire.MayDraw);
            }

            actions.Add(XiDachAutoDrawTo21Wire.MayStand);
        }

        // Leave: no money of the player's in the live round. A leave pressed while there is waits for this (the client's own register, DLG:118-130).
        if (seated && !hasStake)
        {
            actions.Add(XiDachAutoDrawTo21Wire.MayLeave);
        }

        // What each player netted, from the settlement — the first phase-10 frame must carry it (FST:221-503, L6) —, and each guest on its
        // shown bet, by the same results.
        IReadOnlyList<(string, long)>? winners = null;
        if (settled)
        {
            var settlement = XiDachRoundStore.SettlementOf(round);
            winners =
            [
                .. settlement.Players.Select(player => (player.PlayerId, Net: checked(player.Returned - player.Stake - player.ExtraDue)))
                    .Concat(round.GuestBets
                        .Where(bet => settlement.Results.ContainsKey(bet.PlayerId))
                        .Select(bet => (bet.PlayerId, Net: XiDachRoundStore.ShownNet(bet.Amount, settlement.Results[bet.PlayerId]))))
                    .OrderBy(player => player.PlayerId)
                    .Select(player => (Id(player.PlayerId), player.Net)),
            ];
        }

        var me = Line(viewer.PlayerId);
        return new XiDachAutoDrawTo21PlayerState(
            tableId,
            round.Gn,
            PlaySession(round),
            phase.Number,
            Milliseconds(phase.Starts),
            Milliseconds(phase.Ends),
            me,
            [me, .. others.Select(Line), Dealer(dealt ? DealerHand(timeline, now) : XiDachAutoDrawTo21WireHand.None)],
            actions,
            [.. Sides(mine)],
            [.. others.Select(player => (Id(player), (IReadOnlyList<XiDachAutoDrawTo21Side>)[.. Sides(round.StakesOf(player))]))],
            SideResults(viewer.PlayerId),
            [.. others.Select(player => (Id(player), SideResults(player)))],
            crossable,
            myCrosses,
            CrossResults(viewer.PlayerId),
            othersCrosses,
            [.. others.Select(player => (Id(player), CrossResults(player)))],
            winners,
            [.. people.Where(player => MainOf(player) > 0).Select(Id)],
            autoDraw,
            null);
    }

    /// <summary>
    /// What just happened for a seat, <c>le</c> (GS:358-547, KNS:1693-1697): <c>bad</c>, its own "chống non" drew a card for it — the client's bubble
    /// (CUR:478-482). Nothing else the client reads of <c>le</c> is this server's to say: <c>wnb</c> and <c>nAMM</c> ask for a top-up, <c>lob</c>
    /// only flies the others' cross chips, which <c>otb</c> shows.
    /// </summary>
    public static JsonObject? Events(XiDachAutoDrawTo21PlayerState? before, XiDachAutoDrawTo21PlayerState now, XiDachTableRead read, XiDachAutoDrawTo21Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(viewer);
        if (before is not null && before.PlaySession == now.PlaySession && now.PlaySession is not null
            && read.Round is { } round && round.Hands.Any(hand => hand.PlayerId == viewer.PlayerId && hand.AutoDrawn)
            && now.Me.Hand.NumOfCards > before.Me.Hand.NumOfCards)
        {
            return new JsonObject { ["bad"] = 1 };
        }

        return null;
    }

    /// <summary>The round's session, <c>psId</c>: a new one is a new round to the client (GAME:90-114).</summary>
    public static string PlaySession(XiDachRoundRow round)
    {
        ArgumentNullException.ThrowIfNull(round);
        return round.Id.ToString(CultureInfo.InvariantCulture);
    }

    private static XiDachAutoDrawTo21WireHand HandView(XiDachRoundRow round, XiDachAutoDrawTo21Timeline timeline, XiDachHandRow hand, long stake, bool mine, bool drawing, DateTimeOffset now)
    {
        var value = hand.Hand;
        var revealed = timeline.ResultShown(hand.PlayerId, now);
        var known = revealed || mine;
        string? winLose = null;
        long won = 0;
        if (revealed && hand.DealerCount is { } count)
        {
            var result = Showdown.Of(value, Hand.Of([.. round.DealerCards.Take(count)]));
            winLose = ResultWord(result);
            won = result switch
            {
                HandResult.WinDouble or HandResult.Win => Paytable.MainReturned(stake, result) - stake,
                HandResult.Tie => 0,
                _ => -stake - Paytable.MainExtra(stake, result),
            };
        }

        // A hand the viewer may not see shows "Dằn" once its player stood or the draws are over — both fields from that one value: a hand
        // that stopped by itself (quắc, 21, five cards) looks like one still deciding until then; its line tells nothing its cards did.
        var standShown = drawing && (hand.Stood || (round.HostAt is { } hostAt && now >= hostAt));
        return new XiDachAutoDrawTo21WireHand(
            hand.Cards.Count,
            known ? [.. hand.Cards.Select(card => card.Code)] : [],
            known ? hand.Stood : standShown,
            revealed,
            known ? Score(value) : string.Empty,
            known ? Strength(value, hand.IsDone, Hand.PlayerAge) : standShown ? XiDachAutoDrawTo21Wire.Stood : null,
            winLose,
            won);
    }

    private static XiDachAutoDrawTo21WireHand DealerHand(XiDachAutoDrawTo21Timeline timeline, DateTimeOffset now)
    {
        var count = timeline.DealerCount(now);
        var shown = timeline.DealerShown(now);
        if (shown.Count == 0)
        {
            return new XiDachAutoDrawTo21WireHand(count, [], false, false, string.Empty, null, null, 0);
        }

        var value = Hand.Of(shown);
        return new XiDachAutoDrawTo21WireHand(shown.Count, [.. shown.Select(card => card.Code)], false, true, Score(value), Strength(value, done: false, Hand.DealerAge), null, 0);
    }

    /// <summary>The dealer's line (KT:177-267): the one host, dealt to (GAME:342-375 deals only to the ready); no name, no money, no bet.</summary>
    private static XiDachAutoDrawTo21Line Dealer(XiDachAutoDrawTo21WireHand hand) =>
        new(XiDachAutoDrawTo21Wire.DealerId, string.Empty, string.Empty, 0, IsReady: true, IsHost: true, 0, hand);

    private static IEnumerable<XiDachAutoDrawTo21Side> Sides(PlayerStakes stakes)
    {
        if (stakes.DealerPair > 0)
        {
            yield return new XiDachAutoDrawTo21Side(XiDachAutoDrawTo21Wire.DealerPairGate, stakes.DealerPair);
        }

        if (stakes.PlayerPair > 0)
        {
            yield return new XiDachAutoDrawTo21Side(XiDachAutoDrawTo21Wire.PlayerPairGate, stakes.PlayerPair);
        }
    }

    private static XiDachAutoDrawTo21SideResult Result(int gate, bool won, long stake) => new(gate, won, Shown(won, stake));

    /// <summary>A pair bet's amount as shown: the win alone when it won (the client adds the stake back, FST:441-455), the stake when lost.</summary>
    private static long Shown(bool won, long stake) => won ? checked(stake * (Paytable.PairReturnMultiple - 1)) : stake;

    /// <summary>A score as the client shows it: "low/high" while an ace gives two totals under 21, one total otherwise.</summary>
    internal static string Score(Hand hand) =>
        hand.HasTwoTotals && hand.Total <= Hand.Best
            ? string.Create(CultureInfo.InvariantCulture, $"{hand.Low}/{hand.Total}")
            : hand.Total.ToString(CultureInfo.InvariantCulture);

    /// <summary>A hand's strength word (PM:245-264): its kind; a player's hand done under its age is "non".</summary>
    internal static string Strength(Hand hand, bool done, int age) => hand.Kind switch
    {
        HandKind.DoubleAces => XiDachAutoDrawTo21Wire.DoubleAces,
        HandKind.Blackjack => XiDachAutoDrawTo21Wire.Blackjack,
        HandKind.FiveCards => XiDachAutoDrawTo21Wire.FiveCards,
        HandKind.Busted => XiDachAutoDrawTo21Wire.Busted,
        HandKind.OverPoint => XiDachAutoDrawTo21Wire.OverPoint,
        _ when done && hand.IsUnderage(age) => XiDachAutoDrawTo21Wire.LowerPoint,
        _ => XiDachAutoDrawTo21Wire.Point,
    };

    internal static string ResultWord(HandResult result) => result switch
    {
        HandResult.WinDouble => XiDachAutoDrawTo21Wire.WinDouble,
        HandResult.Win => XiDachAutoDrawTo21Wire.Win,
        HandResult.Tie => XiDachAutoDrawTo21Wire.Tie,
        HandResult.Lose => XiDachAutoDrawTo21Wire.Lose,
        _ => XiDachAutoDrawTo21Wire.LoseDouble,
    };

    internal static long Milliseconds(DateTimeOffset at) => at.ToUnixTimeMilliseconds();

    private static string Id(long player) => player.ToString(CultureInfo.InvariantCulture);
}
