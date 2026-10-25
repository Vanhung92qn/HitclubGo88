using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.TienLen;

/// <summary>
/// Why a seat owes or receives cards; every line of a settlement carries one, so a screen or an audit can show a seat's sum
/// by its parts. 1 to 9 are what a loser owes the winner at the end of the round; 10 and 11 are chop money, owed whoever
/// wins; 12 is what the winner collects.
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

    /// <summary>The seat chopped: it is owed the price of what it chopped. One line for every chop the seat made.</summary>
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
/// THE GUARD AT THE HOLD is here: a seat that owes more than <see cref="Settlement.MaximumBillInCards"/> cards — its
/// end-of-round bill and its chop debts together, every line of <see cref="Owes"/> — cannot be built, as a round that
/// does not balance cannot (<see cref="RoundSettlement"/>). What the server held at the deal would not cover it, so it
/// stops here, before any money moves. It cannot fire while that maximum is the maximum, which MaximumLossTests proves
/// for every hand and every chop: it is there for the day a rule changes and the proof was not run again.
/// </para>
/// </summary>
public sealed record SeatSettlement
{
    /// <param name="owes">What the seat pays other seats: a loser's end-of-round lines, then its chop debts.</param>
    /// <param name="receives">What other seats pay it: for the winner what it collects, then the chop money owed to it.</param>
    /// <param name="rakePaid">The house's part of what the seat collects: the round's rake for the winner, 0 for any other seat.</param>
    public SeatSettlement(int seat, ImmutableArray<SettlementLine> owes, ImmutableArray<SettlementLine> receives, long rakePaid)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rakePaid);
        Seat = seat;
        Owes = owes;
        Receives = receives;
        RakePaid = rakePaid;
        if (OwedInCards > Settlement.MaximumBillInCards)
        {
            throw new InvalidOperationException(
                $"Seat {seat} owes {OwedInCards} cards, its end-of-round bill and its chop debts together: above the maximum loss of {Settlement.MaximumBillInCards} cards.");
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
/// The rule sheet's "LUẬT TÍNH TIỀN", in cards ("Mỗi lá bài là 1 lần tiền cược"), as decided by the owner on 2026-10-09.
/// A loser of a round that was played pays:
/// <list type="number">
/// <item>its cards left, one stake each — or <see cref="NeverPlayedCards"/> instead when it never played a card
///   ("cóng": it still holds all thirteen);</item>
/// <item>that same count once more when the winner went out on the 3♠ alone ("đút 3 bích" doubles the count, not the
///   penalties);</item>
/// <item>a penalty for each two it holds — which is also counted as a card in (1);</item>
/// <item>a penalty for each bomb it holds ("hàng": three pair-straights, four of a kind, four pair-straights), its cards
///   being split into bombs the way that costs it most, a card in one bomb at most. Four twos are a four of a kind and
///   four twos at once.</item>
/// </list>
/// A loser of an instant win pays <see cref="InstantWinCards"/> and nothing else. The rake is taken once, from everything
/// the winner collects, rounded down; no bill is capped — the server holds <see cref="MaximumLoss"/> at the deal.
/// <para>
/// Chop money (owner decision 2026-10-10, "chặt nào tính chặt đó"; docs/soat/p6/tien-chat.md §4.1) comes on top, seat to
/// seat: for every chop of the round the chopped seat owes the chopper <see cref="ChopPriceInCards"/> stakes, whoever wins.
/// Every chop is its own bill — a chop that is chopped in turn is still owed — and nothing is cancelled or refunded. It is
/// not doubled by "đút 3 bích", what was chopped is no longer held and so is not charged again as "thối", and NO rake is
/// taken from it: the rake stays on what the winner collects at the end.
/// </para>
/// <para>
/// Where the sheet says nothing these are defaults put to the owner, each pinned by its own test (docs/NHAT-KY.md, P6.1):
/// a two held is a card as well; the doubling leaves the penalties alone and doubles the 26 of a loser that never played;
/// those 26 stand in place of the thirteen cards; the costliest split into bombs; four twos charged twice over; nothing
/// but 26 after an instant win; no cap.
/// </para>
/// </summary>
public static class Settlement
{
    // What a two or a bomb costs the seat that HOLDS it at the end of a round - and, since the owner's decision of
    // 2026-10-10, the seat it is CHOPPED out of (ChopPriceInCards): "giá chặt = giá thối của đúng những lá đó". One list
    // for both, on purpose: that nobody owes more than MaximumBillInCards is proved on a thing chopped costing exactly
    // what the same cards cost held (MaximumLossTests). A price of its own for a chop, or a change here, must be proved
    // again.
    public const int CardsPerHeldRedTwo = 6;

    public const int CardsPerHeldBlackTwo = 3;

    public const int CardsPerHeldThreePairStraight = 6;

    public const int CardsPerHeldFourOfAKind = 10;

    public const int CardsPerHeldFourPairStraight = 10;

    /// <summary>"Thua Cóng: phạt 26 lá."</summary>
    public const int NeverPlayedCards = 26;

    /// <summary>"Ăn trắng: … mỗi người bị phạt 26 lá."</summary>
    public const int InstantWinCards = 26;

    /// <summary>The rake the owner decided on 2026-10-09: 2% of what the winner collects.</summary>
    public const int DefaultRakeBasisPoints = 200;

    /// <summary>Ratios are integers in basis points (CLAUDE.md rule 8).</summary>
    public const int WholeInBasisPoints = 10_000;

    private static readonly CardSet RedTwos = CardSet.Of(Card.Of(Card.TwoRank, Suit.Diamonds), Card.Of(Card.TwoRank, Suit.Hearts));

    private static readonly CardSet BlackTwos = CardSet.Of(Card.Of(Card.TwoRank, Suit.Spades), Card.Of(Card.TwoRank, Suit.Clubs));

    /// <summary>
    /// The most a seat can OWE in a round, in cards — its end-of-round bill and its chop debts together — whatever is
    /// dealt and however the round is played: it never played (26), the winner went out on the 3♠ alone (26 more), and it
    /// holds the four twos — two red, two black, a four of a kind — and two more fours of a kind. That seat was never
    /// chopped: a seat that was chopped has played, and owes 66 cards at most (the winner, which owes its chops alone,
    /// 48 at most). MaximumLossTests proves it: no hand there is costs more, whatever was chopped out of it, and each of
    /// the three numbers is what a round played from a deal costs a seat, exactly.
    /// </summary>
    public const int MaximumBillInCards =
        NeverPlayedCards + NeverPlayedCards
        + (TwosOfAColor * CardsPerHeldRedTwo) + (TwosOfAColor * CardsPerHeldBlackTwo)
        + (FoursOfAKindInAHand * CardsPerHeldFourOfAKind);

    private const int TwosOfAColor = 2;

    /// <summary>Thirteen cards hold three fours of a kind at most.</summary>
    private const int FoursOfAKindInAHand = 3;

    /// <param name="stake">The table's stake: the price of one card.</param>
    /// <param name="rakeBasisPoints">The house's part of what the winner collects, in basis points.</param>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        RequireStake(stake, outcome.Hands.Length);
        if (rakeBasisPoints is < 0 or > WholeInBasisPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points.");
        }

        RequireWinner(outcome);
        RequireChops(outcome);

        // The end of the round: what each loser owes the winner for what it still holds, and what that adds up to.
        var endLines = new ImmutableArray<SettlementLine>[outcome.Hands.Length];
        var collectedCards = 0;
        for (var i = 0; i < endLines.Length; i++)
        {
            var (seat, hand) = outcome.Hands[i];
            endLines[i] = seat == outcome.WinnerSeat ? []
                : outcome.InstantWin is null ? LinesOfPlayedRound(hand, outcome.ThreeOfSpadesFinish, stake)
                : [Line(SettlementReason.InstantWin, 1, InstantWinCards, stake)];
            collectedCards += CardsOf(endLines[i]);
        }

        // The rake is taken from this and from nothing else: no chop money is in it.
        var collected = checked(collectedCards * stake);
        var rake = RakeOf(collected, rakeBasisPoints);

        var seats = ImmutableArray.CreateBuilder<SeatSettlement>(outcome.Hands.Length);
        for (var i = 0; i < endLines.Length; i++)
        {
            var seat = outcome.Hands[i].Seat;
            var isWinner = seat == outcome.WinnerSeat;

            // Chop money, seat to seat: owed by the seat that was chopped to the seat that chopped, whoever won.
            var owes = WithChopLine(endLines[i], SettlementReason.ChopPaid, outcome.Chops, seat, stake);
            ImmutableArray<SettlementLine> collects = isWinner ? [Line(SettlementReason.Collected, outcome.Hands.Length - 1, collectedCards, stake)] : [];
            var receives = WithChopLine(collects, SettlementReason.ChopReceived, outcome.Chops, seat, stake);

            // Building the seat is where the hold is guarded: one that owes more than MaximumBillInCards cannot be built
            // (SeatSettlement). It cannot happen while MaximumBillInCards is the maximum - which MaximumLossTests proves,
            // and which a change of the rules above must prove again.
            seats.Add(new SeatSettlement(seat, owes, receives, isWinner ? rake : 0));
        }

        return new RoundSettlement(outcome.WinnerSeat, stake, rakeBasisPoints, seats.MoveToImmutable(), outcome.Chops, collected, rake);
    }

    /// <summary>
    /// The most a player can lose in one round at this stake — what the server holds at the deal so that everything a seat
    /// owes is paid. It is <see cref="MaximumBillInCards"/> stakes and the same for two, three and four players: what a
    /// seat owes depends on its own cards, on how the winner went out and on the chops it suffered, never on how many
    /// seats there are. What a seat RECEIVES (chop money) is not counted against it: the hold covers the worst case.
    /// </summary>
    public static long MaximumLoss(long stake, int players)
    {
        RequireStake(stake, players);
        return MaximumBillInCards * stake;
    }

    /// <summary>
    /// What the seat whose cards are chopped owes the chopper, in cards (owner decision 2026-10-10). One principle, no
    /// exception: "giá chặt = giá thối của đúng những lá đó" — the price of what is chopped is the penalty the same cards
    /// would cost if they were still held at the end. A black two 3, a red two 6, a pair of twos its two twos added, three
    /// pair-straights 6, a four of a kind 10, four pair-straights 10; four twos are a four of a kind AND four twos, 28.
    /// <para>
    /// ONE price list, not two: the twos by their colour and the bombs the cards are charged for, with the constants and
    /// the split of a held hand. The proof that a seat never owes more than <see cref="MaximumBillInCards"/> rests on it
    /// (MaximumLossTests, which also checks the equality on every combination that can be chopped): a price of its own
    /// for a chop would have to be proved again.
    /// </para>
    /// </summary>
    public static int ChopPriceInCards(Combination chopped)
    {
        ArgumentNullException.ThrowIfNull(chopped);
        if (!chopped.CanBeChopped)
        {
            throw new ArgumentException($"Only a two, a pair of twos or a bomb can be chopped, not {chopped.Cards}.", nameof(chopped));
        }

        // Each two by its colour ("đôi heo tính từng con"), and the bomb the cards make when they make one.
        return (chopped.Cards.Intersect(RedTwos).Count * CardsPerHeldRedTwo)
            + (chopped.Cards.Intersect(BlackTwos).Count * CardsPerHeldBlackTwo)
            + CostliestBombs(chopped.Cards).Cards;
    }

    /// <summary>⌊<paramref name="collected"/> × <paramref name="basisPoints"/> / 10,000⌋, exact for every JavaScript-safe amount.</summary>
    public static long RakeOf(long collected, int basisPoints) =>
        (long)((Int128)collected * basisPoints / WholeInBasisPoints);

    /// <summary>
    /// The bombs a loser is charged for: the split of its cards into three pair-straights, fours of a kind and four
    /// pair-straights — a card in one bomb at most — that costs the most. Equal costs: the split with more fours of a
    /// kind, then with more four pair-straights.
    /// </summary>
    public static HeldBombs CostliestBombs(CardSet hand)
    {
        Span<int> counts = stackalloc int[Card.RankCount];
        for (var rank = Card.LowestRank; rank <= Card.TwoRank; rank++)
        {
            counts[rank - Card.LowestRank] = hand.CountOfRank(rank);
        }

        return CostliestBombs(counts, firstBomb: 0);
    }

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

    // The lines, and one more for all the chops the seat suffered (ChopPaid: it owes their prices) or made (ChopReceived:
    // it is owed them) when there is any.
    private static ImmutableArray<SettlementLine> WithChopLine(
        ImmutableArray<SettlementLine> lines, SettlementReason reason, ImmutableArray<Chop> chops, int seat, long stake)
    {
        var count = 0;
        var cards = 0;
        foreach (var chop in chops)
        {
            if ((reason == SettlementReason.ChopPaid ? chop.ChoppedSeat : chop.ChopperSeat) == seat)
            {
                count++;
                cards += chop.PriceInCards;
            }
        }

        return count == 0 ? lines : lines.Add(Line(reason, count, cards, stake));
    }

    // A chop the round cannot have made is an error of the caller, never a debt. What every round guarantees, and is
    // asked of the outcome here:
    //   - a round won at the deal has no chop;
    //   - a chop is between two seats of the round, of something that can be chopped, at its own price;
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
    private static void RequireChops(RoundOutcome outcome)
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
        foreach (var chop in outcome.Chops)
        {
            // Two hands: both seats are in the round, and they are not one seat.
            if (outcome.Hands.Count(h => h.Seat == chop.ChopperSeat || h.Seat == chop.ChoppedSeat) != 2)
            {
                throw new ArgumentException($"A chop is between two seats of the round, not seats {chop.ChopperSeat} and {chop.ChoppedSeat}.", nameof(outcome));
            }

            if (chop.PriceInCards != ChopPriceInCards(chop.Chopped))
            {
                throw new ArgumentException($"{chop.Chopped.Cards} chopped costs {ChopPriceInCards(chop.Chopped)} cards, not {chop.PriceInCards}.", nameof(outcome));
            }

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

    // A stake so large that the bills of a table could not be paid in JavaScript-safe amounts is a configuration error.
    private static void RequireStake(long stake, int players)
    {
        if (players is < Deal.MinimumPlayers or > Deal.MaximumPlayers)
        {
            throw new ArgumentOutOfRangeException(nameof(players), players, $"A round has {Deal.MinimumPlayers} to {Deal.MaximumPlayers} players.");
        }

        if (stake < 1 || stake > MoneyLimits.MaxAbsoluteAmount / (MaximumBillInCards * (players - 1)))
        {
            throw new ArgumentOutOfRangeException(
                nameof(stake), stake, $"The stake is at least 1 and small enough for {players - 1} bills of {MaximumBillInCards} cards to stay JavaScript-safe.");
        }
    }

    private static ImmutableArray<SettlementLine> LinesOfPlayedRound(CardSet hand, bool threeOfSpadesFinish, long stake)
    {
        if (hand.IsEmpty || hand.Count > Deal.HandSize)
        {
            throw new ArgumentException($"A loser holds 1 to {Deal.HandSize} cards, not {hand.Count}.", nameof(hand));
        }

        var lines = ImmutableArray.CreateBuilder<SettlementLine>();
        var countLine = hand.Count == Deal.HandSize
            ? Line(SettlementReason.NeverPlayed, 1, NeverPlayedCards, stake)
            : Line(SettlementReason.CardsLeft, hand.Count, hand.Count, stake);
        lines.Add(countLine);
        if (threeOfSpadesFinish)
        {
            lines.Add(Line(SettlementReason.ThreeOfSpadesFinish, 1, countLine.Cards, stake));
        }

        var bombs = CostliestBombs(hand);
        AddPenalty(SettlementReason.HeldRedTwo, hand.Intersect(RedTwos).Count, CardsPerHeldRedTwo);
        AddPenalty(SettlementReason.HeldBlackTwo, hand.Intersect(BlackTwos).Count, CardsPerHeldBlackTwo);
        AddPenalty(SettlementReason.HeldThreePairStraight, bombs.ThreePairStraights, CardsPerHeldThreePairStraight);
        AddPenalty(SettlementReason.HeldFourOfAKind, bombs.FoursOfAKind, CardsPerHeldFourOfAKind);
        AddPenalty(SettlementReason.HeldFourPairStraight, bombs.FourPairStraights, CardsPerHeldFourPairStraight);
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

    // Tries every bomb that the cards left can still make, never going back to an earlier one, so each split is seen once.
    private static HeldBombs CostliestBombs(Span<int> counts, int firstBomb)
    {
        var best = default(HeldBombs);
        for (var bomb = firstBomb; bomb < HeldBombCatalogue.Count; bomb++)
        {
            if (!HeldBombCatalogue.Take(bomb, counts))
            {
                continue;
            }

            var candidate = CostliestBombs(counts, bomb).With(HeldBombCatalogue.KindOf(bomb));
            HeldBombCatalogue.PutBack(bomb, counts);
            if (candidate.IsCostlierThan(best))
            {
                best = candidate;
            }
        }

        return best;
    }
}

/// <summary>How many bombs of each kind a hand is charged for.</summary>
public readonly record struct HeldBombs(int ThreePairStraights, int FoursOfAKind, int FourPairStraights)
{
    /// <summary>What they cost together, in cards.</summary>
    public int Cards =>
        (ThreePairStraights * Settlement.CardsPerHeldThreePairStraight)
        + (FoursOfAKind * Settlement.CardsPerHeldFourOfAKind)
        + (FourPairStraights * Settlement.CardsPerHeldFourPairStraight);

    internal HeldBombs With(CombinationKind bomb) => bomb switch
    {
        CombinationKind.ThreePairStraight => this with { ThreePairStraights = ThreePairStraights + 1 },
        CombinationKind.FourOfAKind => this with { FoursOfAKind = FoursOfAKind + 1 },
        CombinationKind.FourPairStraight => this with { FourPairStraights = FourPairStraights + 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(bomb), bomb, "Not a bomb."),
    };

    internal bool IsCostlierThan(HeldBombs other) =>
        (Cards, FoursOfAKind, FourPairStraights).CompareTo((other.Cards, other.FoursOfAKind, other.FourPairStraights)) > 0;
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
