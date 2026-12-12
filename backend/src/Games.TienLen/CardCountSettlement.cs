using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// Why a seat owes or receives cards; every line of a settlement carries one, so a screen or an audit can show a seat's sum
/// by its parts. 1 to 9 are what a loser owes the winner at the end of the round; 10 and 11 are chop money, owed whoever
/// wins; 12 is what the winner collects. The numbers quoted are LightBombs' (Sunwin's rule sheet); a variant's own are in
/// its <see cref="CardCountPrices"/>.
/// </summary>
public enum SettlementReason
{
    /// <summary>"Mỗi lá bài là 1 lần tiền cược": one stake per card still held.</summary>
    CardsLeft = 1,

    /// <summary>"Thua Cóng: phạt 26 lá": the loser never played a card; this replaces <see cref="CardsLeft"/>.</summary>
    NeverPlayed = 2,

    /// <summary>"Bị Đút 3 Bích: Phạt gấp đôi số lá bài đang còn lại trên tay": the card count once more.</summary>
    ThreeOfSpadesFinish = 3,

    /// <summary>"Heo Đỏ: phạt 6 lá", for each red two held.</summary>
    HeldRedTwo = 4,

    /// <summary>"Heo Đen: phạt 3 lá", for each black two held.</summary>
    HeldBlackTwo = 5,

    /// <summary>"Thối Ba Đôi Thông: phạt 6 lá."</summary>
    HeldThreePairStraight = 6,

    /// <summary>"Thối Tứ quý: phạt 10 lá."</summary>
    HeldFourOfAKind = 7,

    /// <summary>"Thối Tứ Đôi Thông: phạt 10 lá."</summary>
    HeldFourPairStraight = 8,

    /// <summary>"Ăn trắng: thì các người chơi còn lại mỗi người bị phạt 26 lá."</summary>
    InstantWin = 9,

    /// <summary>
    /// "Người bị chặt trả cho người chặt": the seat's two, pair of twos or bomb was chopped and it owes the chopper its
    /// price. One line for every chop the seat suffered; <see cref="RoundSettlement.Chops"/> has each of them.
    /// </summary>
    ChopPaid = 10,

    /// <summary>
    /// The chops paid to the seat: one line for all of them, counting each. A chop is paid to its chopper — or, when the
    /// round's rules pay a chain of chops to its last chopper (<see cref="ChainedChopPayee.LastChopper"/>), every link of
    /// the chain is paid to that seat, its own cards chopped at the start of the chain included.
    /// </summary>
    ChopReceived = 11,

    /// <summary>The winner: what the losers' end-of-round bills (reasons 1 to 9) add up to — what the rake is taken from.</summary>
    Collected = 12,
}

/// <summary>One line of what a seat owes or of what it receives. Every number of a line is above zero.</summary>
/// <param name="Count">
/// How many of the thing the reason names: cards left, twos, bombs, chops, bills collected; 1 for a flat penalty.
/// </param>
/// <param name="Cards">What the line is worth, in cards.</param>
/// <param name="Amount"><paramref name="Cards"/> times the stake.</param>
public readonly record struct SettlementLine(SettlementReason Reason, int Count, int Cards, long Amount);

/// <summary>
/// What a finished round does to ONE seat, by its parts. A seat's <see cref="Net"/> may be of either sign whoever it is:
/// a loser that chopped may end above zero, the winner that was chopped may end below it, and a net may be exactly 0.
/// <para>
/// THE GUARD AT THE HOLD is here: a seat that owes more than the maximum it is built with
/// (<see cref="CardCountPrices.MaximumBillInCards"/> of the round's prices) — its end-of-round bill and its chop debts
/// together, every line of <see cref="Owes"/> — cannot be built, as a round that does not balance cannot
/// (<see cref="RoundSettlement"/>). What the server held at the deal would not cover it, so it stops here, before any
/// money moves. It cannot fire while that maximum is the maximum, which the variant's MaximumLossTests prove for every
/// hand and every chop: it is there for the day a rule changes and the proof was not run again.
/// </para>
/// </summary>
public sealed record SeatSettlement
{
    /// <param name="owes">What the seat pays other seats: a loser's end-of-round lines, then its chop debts.</param>
    /// <param name="receives">What other seats pay it: for the winner what it collects, then the chop money owed to it.</param>
    /// <param name="rakePaid">The house's part of what the seat collects: the round's rake for the winner, 0 for any other seat.</param>
    /// <param name="maximumOwedInCards">What the server held at the deal, in cards: <see cref="CardCountPrices.MaximumBillInCards"/>.</param>
    public SeatSettlement(int seat, ImmutableArray<SettlementLine> owes, ImmutableArray<SettlementLine> receives, long rakePaid, int maximumOwedInCards)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rakePaid);
        Seat = seat;
        Owes = owes;
        Receives = receives;
        RakePaid = rakePaid;
        if (OwedInCards > maximumOwedInCards)
        {
            throw new InvalidOperationException(
                $"Seat {seat} owes {OwedInCards} cards, its end-of-round bill and its chop debts together: above the maximum loss of {maximumOwedInCards} cards.");
        }

        Net = checked(AmountOf(receives) - AmountOf(owes) - rakePaid);
    }

    public int Seat { get; }

    public ImmutableArray<SettlementLine> Owes { get; }

    public ImmutableArray<SettlementLine> Receives { get; }

    public long RakePaid { get; }

    /// <summary>What the seat's balance changes by: everything it receives, less everything it owes, less the rake it paid.</summary>
    public long Net { get; }

    /// <summary>Everything the seat owes, in cards: what the hold taken at the deal has to cover.</summary>
    public int OwedInCards => Owes.Sum(line => line.Cards);

    private static long AmountOf(ImmutableArray<SettlementLine> lines)
    {
        long amount = 0;
        foreach (var line in lines)
        {
            amount = checked(amount + line.Amount);
        }

        return amount;
    }
}

/// <summary>
/// The money of a finished round: one net a seat, of either sign, and the rake. Nothing moves before it — a chop is owed
/// when it is made and paid here. <c>Σ Seats.Net + Rake = 0</c> to the coin: a settlement that does not balance cannot be
/// built.
/// </summary>
public sealed record RoundSettlement
{
    /// <param name="seats">Every seat of the round, by ascending seat.</param>
    /// <param name="chops">The chops of the round, in the order they were made; the seats' chop lines add them up.</param>
    /// <param name="collected">What the losers' end-of-round bills add up to: the base of the rake. Chop money is no part of it.</param>
    /// <param name="rake">The house's part of <paramref name="collected"/>, rounded down.</param>
    public RoundSettlement(
        int winnerSeat, long stake, int rakeBasisPoints, ImmutableArray<SeatSettlement> seats, ImmutableArray<Chop> chops, long collected, long rake)
    {
        long nets = 0;
        long rakePaid = 0;
        foreach (var seat in seats)
        {
            nets = checked(nets + seat.Net);
            rakePaid = checked(rakePaid + seat.RakePaid);
        }

        if (nets + rake != 0 || rakePaid != rake)
        {
            throw new InvalidOperationException(
                $"The round does not balance: its seats' nets add up to {nets}, they paid {rakePaid} of rake, and the rake is {rake}.");
        }

        WinnerSeat = winnerSeat;
        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
        Seats = seats;
        Chops = chops;
        Collected = collected;
        Rake = rake;
    }

    public int WinnerSeat { get; }

    public long Stake { get; }

    public int RakeBasisPoints { get; }

    public ImmutableArray<SeatSettlement> Seats { get; }

    public ImmutableArray<Chop> Chops { get; }

    public long Collected { get; }

    public long Rake { get; }
}

/// <summary>
/// Card counting ("Mỗi lá bài là 1 lần tiền cược"), the settlement of every variant that plays it — each with its own
/// numbers (<see cref="CardCountPrices"/>), which the round carries to its end (<see cref="RoundOutcome.Rules"/>).
/// A loser of a round that was played pays:
/// <list type="number">
/// <item>its cards left, one stake each — or <see cref="CardCountPrices.NeverPlayed"/> instead when it never played a
///   card ("cóng": it still holds all thirteen);</item>
/// <item>that same count once more when the winner went out on the 3♠ alone ("đút 3 bích" doubles the count, not the
///   penalties);</item>
/// <item>a penalty for each two it holds — which is also counted as a card in (1);</item>
/// <item>a penalty for each bomb it holds ("hàng": three pair-straights, four of a kind, four pair-straights), its cards
///   being split into bombs the way that costs it most, a card in one bomb at most. Four twos are a four of a kind and
///   four twos at once.</item>
/// </list>
/// A loser of an instant win pays <see cref="CardCountPrices.InstantWin"/> and nothing else. The rake is taken once, from
/// everything the winner collects, rounded down; no bill is capped — the server holds
/// <see cref="CardCountPrices.MaximumLoss"/> at the deal.
/// <para>
/// Chop money (owner decision 2026-10-10, "chặt nào tính chặt đó"; docs/soat/p6/tien-chat.md §4.1) comes on top, seat to
/// seat: for every chop of the round the chopped seat owes <see cref="CardCountPrices.ChopPriceInCards"/> stakes, whoever
/// wins. Every chop is its own debt — a chop that is chopped in turn is still owed — and nothing is cancelled or refunded.
/// Who is paid is the round's rules' (<see cref="TienLenRules.ChainedChops"/>): the chopper, or for a chain of chops its
/// last chopper; a seat owes for its own cards alone either way. It is not doubled by "đút 3 bích", what was chopped is no
/// longer held and so is not charged again as "thối", and NO rake is taken from it: the rake stays on what the winner
/// collects at the end.
/// </para>
/// </summary>
public static class CardCountSettlement
{
    /// <summary>Ratios are integers in basis points (CLAUDE.md rule 8).</summary>
    public const int WholeInBasisPoints = 10_000;

    /// <param name="stake">The table's stake: the price of one card.</param>
    /// <param name="rakeBasisPoints">The house's part of what the winner collects, in basis points.</param>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var prices = outcome.Rules.Prices;
        prices.RequireStake(stake, outcome.Hands.Length);
        if (rakeBasisPoints is < 0 or > WholeInBasisPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points.");
        }

        RequireWinner(outcome);
        RequireChops(outcome, prices);

        // The end of the round: what each loser owes the winner for what it still holds, and what that adds up to.
        var endLines = new ImmutableArray<SettlementLine>[outcome.Hands.Length];
        var collectedCards = 0;
        for (var i = 0; i < endLines.Length; i++)
        {
            var (seat, hand) = outcome.Hands[i];
            endLines[i] = seat == outcome.WinnerSeat ? []
                : outcome.InstantWin is null ? LinesOfPlayedRound(hand, outcome.ThreeOfSpadesFinish, stake, prices)
                : [Line(SettlementReason.InstantWin, 1, prices.InstantWin, stake)];
            collectedCards += CardsOf(endLines[i]);
        }

        // The rake is taken from this and from nothing else: no chop money is in it.
        var collected = checked(collectedCards * stake);
        var rake = RakeOf(collected, rakeBasisPoints);

        var payees = PayeesOf(outcome.Chops, outcome.Rules.ChainedChops);
        var seats = ImmutableArray.CreateBuilder<SeatSettlement>(outcome.Hands.Length);
        for (var i = 0; i < endLines.Length; i++)
        {
            var seat = outcome.Hands[i].Seat;
            var isWinner = seat == outcome.WinnerSeat;

            // Chop money, seat to seat: owed by the seat that was chopped to the seat it is paid to, whoever won.
            var owes = WithChopLine(endLines[i], SettlementReason.ChopPaid, outcome.Chops, payees, seat, stake);
            ImmutableArray<SettlementLine> collects = isWinner ? [Line(SettlementReason.Collected, outcome.Hands.Length - 1, collectedCards, stake)] : [];
            var receives = WithChopLine(collects, SettlementReason.ChopReceived, outcome.Chops, payees, seat, stake);

            // Building the seat is where the hold is guarded: one that owes more than MaximumBillInCards cannot be built
            // (SeatSettlement). It cannot happen while MaximumBillInCards is the maximum - which MaximumLossTests proves,
            // and which a change of the prices must prove again.
            seats.Add(new SeatSettlement(seat, owes, receives, isWinner ? rake : 0, prices.MaximumBillInCards));
        }

        return new RoundSettlement(outcome.WinnerSeat, stake, rakeBasisPoints, seats.MoveToImmutable(), outcome.Chops, collected, rake);
    }

    /// <summary>
    /// The same settlement, for the server that took the hold: <paramref name="heldPerSeat"/> is what it held of each seat
    /// at the deal. That must be what the round's own rules hold (<see cref="CardCountPrices.MaximumLoss"/>): a hold worked
    /// out from another variant's numbers is refused in EVERY round, not only in the rare one that would owe past it.
    /// </summary>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints, long heldPerSeat)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var hold = outcome.Rules.Prices.MaximumLoss(stake, outcome.Hands.Length);
        if (heldPerSeat != hold)
        {
            throw new ArgumentException(
                $"The server held {heldPerSeat} of each seat, and the round's rules hold {hold} at a stake of {stake}: the hold and the round are of two variants.",
                nameof(heldPerSeat));
        }

        return Settle(outcome, stake, rakeBasisPoints);
    }

    /// <summary>
    /// What a chop moves the moment it is made, in cards, for a table that shows each chop as it happens: from the seat
    /// chopped (<see cref="Chop.ChoppedSeat"/>) to the seat that chopped. For a chop paid to its chopper that is its price;
    /// when a chain is paid to its last chopper, the seat chopped hands on everything the chain has taken so far, its own
    /// cards included — so that after every chop each seat is down by its own cards chopped, and the chain's last chopper
    /// holds the rest. Nothing moves before the settlement, which pays the same nets at the end.
    /// </summary>
    /// <param name="chops">The round's chops so far (<see cref="RoundState.Chops"/>).</param>
    /// <param name="index">The chop to move, usually the last one.</param>
    public static int TransferInCards(TienLenRules rules, ImmutableArray<Chop> chops, int index)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, chops.Length);
        var cards = chops[index].PriceInCards;
        for (var link = index; rules.ChainedChops == ChainedChopPayee.LastChopper && chops[link].ChopsAChop; link--)
        {
            if (link == 0)
            {
                throw new ArgumentException("The first chop of a round chopped no chop.", nameof(chops));
            }

            cards += chops[link - 1].PriceInCards;
        }

        return cards;
    }

    /// <summary>⌊<paramref name="collected"/> × <paramref name="basisPoints"/> / 10,000⌋, exact for every JavaScript-safe amount.</summary>
    public static long RakeOf(long collected, int basisPoints) =>
        (long)((Int128)collected * basisPoints / WholeInBasisPoints);

    private static void RequireWinner(RoundOutcome outcome)
    {
        var hands = 0;
        foreach (var (seat, _) in outcome.Hands)
        {
            hands += seat == outcome.WinnerSeat ? 1 : 0;
        }

        if (hands != 1)
        {
            throw new ArgumentException($"The winner, seat {outcome.WinnerSeat}, must have exactly one hand in the outcome.", nameof(outcome));
        }
    }

    // The seat each chop is paid to: its chopper, or under LastChopper the chopper of the last link of its chain - the
    // chops after it that each chopped the one before (Chop.ChopsAChop, checked by RequireChops).
    private static int[] PayeesOf(ImmutableArray<Chop> chops, ChainedChopPayee chainedChops)
    {
        var payees = new int[chops.Length];
        for (var i = chops.Length - 1; i >= 0; i--)
        {
            var chained = chainedChops == ChainedChopPayee.LastChopper && i + 1 < chops.Length && chops[i + 1].ChopsAChop;
            payees[i] = chained ? payees[i + 1] : chops[i].ChopperSeat;
        }

        return payees;
    }

    // The lines, and one more for all the chops the seat suffered (ChopPaid: it owes their prices - its own cards, whoever
    // they are paid to) or is paid (ChopReceived) when there is any.
    private static ImmutableArray<SettlementLine> WithChopLine(
        ImmutableArray<SettlementLine> lines, SettlementReason reason, ImmutableArray<Chop> chops, int[] payees, int seat, long stake)
    {
        var count = 0;
        var cards = 0;
        for (var i = 0; i < chops.Length; i++)
        {
            if ((reason == SettlementReason.ChopPaid ? chops[i].ChoppedSeat : payees[i]) == seat)
            {
                count++;
                cards += chops[i].PriceInCards;
            }
        }

        return count == 0 ? lines : lines.Add(Line(reason, count, cards, stake));
    }

    // A chop the round cannot have made is an error of the caller, never a debt. What every round guarantees, and is
    // asked of the outcome here:
    //   - a round won at the deal has no chop;
    //   - a chop is between two seats of the round, of something that can be chopped, at its own price;
    //   - a chop that chopped a chop (Chop.ChopsAChop) chopped the bomb of the chop just before it: the seat chopped is
    //     the chopper before, and what it chopped chops what was chopped before - the payee of a chain rests on this;
    //   - what was chopped has left every hand, is chopped once, and is no card of the play that ended the round (nothing
    //     was played after that play);
    //   - a seat was dealt thirteen cards: what it holds, what was chopped out of it and - for the winner - the play it
    //     went out with are different cards of those thirteen;
    //   - and so are the bombs it chopped with. The outcome does not say which bombs they were, so each is counted for
    //     the fewest cards it can have had (Combination.FewestCardsOfABombThatChopsIt), and not at all when it may be
    //     cards the outcome already names: the thing chopped out of that seat by the very next chop (a chop that was
    //     chopped in turn - a bomb is chopped at once or never), or the play that ended the round when the chop is the
    //     round's last.
    // A seat that never played holds its thirteen cards: the count leaves it no card for a chop, made or suffered.
    // Nothing here is a threshold on money: the one guard at the hold is where a seat's result is built (SeatSettlement).
    private static void RequireChops(RoundOutcome outcome, CardCountPrices prices)
    {
        if (outcome.Chops.IsDefault)
        {
            throw new ArgumentException("An outcome has a list of chops, empty when the round had none.", nameof(outcome));
        }

        if (outcome.Chops.IsEmpty)
        {
            return;
        }

        if (outcome.InstantWin is not null)
        {
            throw new ArgumentException("A round won at the deal has no chop.", nameof(outcome));
        }

        var gone = CardSet.Empty;
        var index = 0;
        foreach (var chop in outcome.Chops)
        {
            // Two hands: both seats are in the round, and they are not one seat.
            if (outcome.Hands.Count(h => h.Seat == chop.ChopperSeat || h.Seat == chop.ChoppedSeat) != 2)
            {
                throw new ArgumentException($"A chop is between two seats of the round, not seats {chop.ChopperSeat} and {chop.ChoppedSeat}.", nameof(outcome));
            }

            if (chop.PriceInCards != prices.ChopPriceInCards(chop.Chopped))
            {
                throw new ArgumentException($"{chop.Chopped.Cards} chopped costs {prices.ChopPriceInCards(chop.Chopped)} cards, not {chop.PriceInCards}.", nameof(outcome));
            }

            if (chop.ChopsAChop && (index == 0
                || chop.ChoppedSeat != outcome.Chops[index - 1].ChopperSeat
                || !chop.Chopped.IsChopOf(outcome.Chops[index - 1].Chopped)))
            {
                throw new ArgumentException(
                    $"{chop.Chopped.Cards} of seat {chop.ChoppedSeat} is said to be a chop: it would be the bomb of the chop just before, and it is not.", nameof(outcome));
            }

            index++;

            if (chop.Chopped.Cards.Overlaps(gone) || outcome.Hands.Any(h => h.Hand.Overlaps(chop.Chopped.Cards)))
            {
                throw new ArgumentException($"{chop.Chopped.Cards} was chopped: it is in no hand any more, and it is chopped once.", nameof(outcome));
            }

            gone = gone.Union(chop.Chopped.Cards);
        }

        var lastPlay = outcome.FinishingPlay;
        if (lastPlay is not null && lastPlay.Cards.Overlaps(gone))
        {
            throw new ArgumentException($"{lastPlay.Cards} ended the round: nothing was played after it, so no card of it was chopped.", nameof(outcome));
        }

        foreach (var (seat, hand) in outcome.Hands)
        {
            // The cards the outcome names as this seat's own.
            var named = hand.Count + (seat == outcome.WinnerSeat && lastPlay is not null ? lastPlay.Length : 0);
            // The fewest cards the bombs it chopped with can have had, those the outcome may already name left out.
            var bombs = 0;
            for (var i = 0; i < outcome.Chops.Length; i++)
            {
                var chop = outcome.Chops[i];
                if (chop.ChoppedSeat == seat)
                {
                    named += chop.Chopped.Length;
                }

                if (chop.ChopperSeat == seat && !MayBeNamed(outcome, i))
                {
                    bombs += chop.Chopped.FewestCardsOfABombThatChopsIt;
                }
            }

            if (named + bombs > Deal.HandSize)
            {
                throw new ArgumentException(
                    $"Seat {seat} was dealt {Deal.HandSize} cards: it cannot hold {hand.Count} of them, have had {named - hand.Count} more chopped out of its hand "
                    + $"or played to go out, and have chopped with bombs of {bombs} cards or more.",
                    nameof(outcome));
            }
        }
    }

    // Whether the bomb that made this chop may be cards the outcome already names as the chopper's: what the very next
    // chop took out of that same seat, or the play that ended the round when this is the round's last chop.
    private static bool MayBeNamed(RoundOutcome outcome, int index)
    {
        var chop = outcome.Chops[index];
        if (index + 1 < outcome.Chops.Length)
        {
            var next = outcome.Chops[index + 1];
            return next.ChoppedSeat == chop.ChopperSeat && next.Chopped.IsChopOf(chop.Chopped);
        }

        return chop.ChopperSeat == outcome.WinnerSeat && outcome.FinishingPlay is { } lastPlay && lastPlay.IsChopOf(chop.Chopped);
    }

    private static ImmutableArray<SettlementLine> LinesOfPlayedRound(CardSet hand, bool threeOfSpadesFinish, long stake, CardCountPrices prices)
    {
        if (hand.IsEmpty || hand.Count > Deal.HandSize)
        {
            throw new ArgumentException($"A loser holds 1 to {Deal.HandSize} cards, not {hand.Count}.", nameof(hand));
        }

        var lines = ImmutableArray.CreateBuilder<SettlementLine>();
        var countLine = hand.Count == Deal.HandSize
            ? Line(SettlementReason.NeverPlayed, 1, prices.NeverPlayed, stake)
            : Line(SettlementReason.CardsLeft, hand.Count, hand.Count, stake);
        lines.Add(countLine);
        if (threeOfSpadesFinish)
        {
            lines.Add(Line(SettlementReason.ThreeOfSpadesFinish, 1, countLine.Cards, stake));
        }

        var bombs = prices.CostliestBombs(hand);
        var (redTwos, blackTwos) = CardCountPrices.TwosOf(hand);
        AddPenalty(SettlementReason.HeldRedTwo, redTwos, prices.RedTwo);
        AddPenalty(SettlementReason.HeldBlackTwo, blackTwos, prices.BlackTwo);
        AddPenalty(SettlementReason.HeldThreePairStraight, bombs.ThreePairStraights, prices.ThreePairStraight);
        AddPenalty(SettlementReason.HeldFourOfAKind, bombs.FoursOfAKind, prices.FourOfAKind);
        AddPenalty(SettlementReason.HeldFourPairStraight, bombs.FourPairStraights, prices.FourPairStraight);
        return lines.ToImmutable();

        void AddPenalty(SettlementReason reason, int count, int cardsEach)
        {
            if (count > 0)
            {
                lines.Add(Line(reason, count, count * cardsEach, stake));
            }
        }
    }

    private static SettlementLine Line(SettlementReason reason, int count, int cards, long stake) => new(reason, count, cards, cards * stake);

    private static int CardsOf(ImmutableArray<SettlementLine> lines)
    {
        var cards = 0;
        foreach (var line in lines)
        {
            cards += line.Cards;
        }

        return cards;
    }
}

/// <summary>How many bombs of each kind a hand is charged for; what they cost is the prices' (<see cref="CardCountPrices.CardsOf"/>).</summary>
public readonly record struct HeldBombs(int ThreePairStraights, int FoursOfAKind, int FourPairStraights)
{
    internal HeldBombs With(CombinationKind bomb) => bomb switch
    {
        CombinationKind.ThreePairStraight => this with { ThreePairStraights = ThreePairStraights + 1 },
        CombinationKind.FourOfAKind => this with { FoursOfAKind = FoursOfAKind + 1 },
        CombinationKind.FourPairStraight => this with { FourPairStraights = FourPairStraights + 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(bomb), bomb, "Not a bomb."),
    };
}

/// <summary>
/// Every bomb a hand can hold, numbered: the four of a kind of each rank (twos included), then the three pair-straights
/// and the four pair-straights from each lowest rank (never reaching the twos).
/// </summary>
internal static class HeldBombCatalogue
{
    private const int CardsPerPair = 2;
    private const int ThreePairs = 3;
    private const int FourPairs = 4;

    private static readonly (CombinationKind Kind, int LowestRank, int Ranks, int CardsPerRank)[] Bombs =
    [
        .. Enumerable.Range(Card.LowestRank, Card.RankCount).Select(rank => (CombinationKind.FourOfAKind, rank, 1, Card.SuitCount)),
        .. Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank - ThreePairs + 2)
            .Select(rank => (CombinationKind.ThreePairStraight, rank, ThreePairs, CardsPerPair)),
        .. Enumerable.Range(Card.LowestRank, Card.AceRank - Card.LowestRank - FourPairs + 2)
            .Select(rank => (CombinationKind.FourPairStraight, rank, FourPairs, CardsPerPair)),
    ];

    public static int Count => Bombs.Length;

    public static CombinationKind KindOf(int bomb) => Bombs[bomb].Kind;

    /// <summary>Takes the bomb's cards out of the rank counts, or leaves them untouched and answers false when they are not all there.</summary>
    public static bool Take(int bomb, Span<int> counts)
    {
        var (_, lowestRank, ranks, cardsPerRank) = Bombs[bomb];
        var first = lowestRank - Card.LowestRank;
        for (var i = first; i < first + ranks; i++)
        {
            if (counts[i] < cardsPerRank)
            {
                return false;
            }
        }

        for (var i = first; i < first + ranks; i++)
        {
            counts[i] -= cardsPerRank;
        }

        return true;
    }

    public static void PutBack(int bomb, Span<int> counts)
    {
        var (_, lowestRank, ranks, cardsPerRank) = Bombs[bomb];
        var first = lowestRank - Card.LowestRank;
        for (var i = first; i < first + ranks; i++)
        {
            counts[i] += cardsPerRank;
        }
    }
}
