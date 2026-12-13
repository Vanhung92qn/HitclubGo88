using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>
/// Why a seat owes or receives cards; every line of a settlement carries one, so a screen or an audit can show a seat's sum
/// by its parts. 1 to 8 and 12 are end-of-round bills; 9 and 10 are chop money; 11 is what a seat collects of the bills.
/// </summary>
public enum SettlementReason
{
    /// <summary>"Thắng bình thường: Ăn số lá còn lại": one stake per card a loser still holds.</summary>
    CardsLeft = 1,

    /// <summary>"Cóng: Tính 15 lá": the loser never played a card; this replaces <see cref="CardsLeft"/> (answer S5).</summary>
    NeverPlayed = 2,

    /// <summary>
    /// "Thối 2: Tính 10 lá": for each two a loser still holds, on top of the count (answer S4) — or on top of
    /// <see cref="NeverPlayed"/>, at <see cref="SamLocPrices.CardsPerHeldTwoNeverPlayed"/>.
    /// </summary>
    HeldTwo = 3,

    /// <summary>"Về nhất bằng 2 sẽ bị tính đền 15 lá": the seat that went out on a two pays each other seat (answer S6).</summary>
    WentOutOnTwo = 4,

    /// <summary>"Báo 1 … bị bắt đền 15 lá": the gatekeeper pays fifteen for every loser, the seat that went out takes it all (answer S7).</summary>
    GatekeeperPays = 5,

    /// <summary>A win at the deal: each other seat pays twenty (answer S9).</summary>
    InstantWin = 6,

    /// <summary>"Báo Sâm: Khi bài người chơi không ai bắt được … ăn 20 lá": each other seat pays the declarer twenty (answer S1).</summary>
    SamWon = 7,

    /// <summary>"Khi người chơi báo sâm có người bắt được thua 20 lá": the declarer pays the blocker twenty for each other seat (answer S2).</summary>
    SamCaught = 8,

    /// <summary>"Tứ quý chém 2": the seat's play was chopped, it owes the price of it (<see cref="Chop.PriceInCards"/>). One line for every chop it suffered.</summary>
    ChopPaid = 9,

    /// <summary>The seat is paid for chops: its own, or under <see cref="ChainedChopPayee.LastChopper"/> every link of a chain it ended. One line for all of them.</summary>
    ChopReceived = 10,

    /// <summary>What the end-of-round bills (reasons 1 to 8 and 12) pay this seat — what its rake is taken from.</summary>
    Collected = 11,

    /// <summary>
    /// For each four of a kind a loser still holds, on top of the count or of <see cref="NeverPlayed"/>, where the variant
    /// prices it (<see cref="SamLocPrices.CardsPerHeldFour"/>); never where a four held costs nothing.
    /// </summary>
    HeldFour = 12,
}

/// <summary>
/// What the client writes under a seat when the result is shown: its <c>lt</c> codes (SamFullScreenGameView.ts:1109-1114).
/// The words go with the sign of the seat's net: 5 and 6 are shown only above zero, the others only at zero or below.
/// </summary>
public enum ResultMark : byte
{
    None = 0,

    /// <summary>"Bị Bắt Sâm": the declarer that was blocked.</summary>
    SamCaught = 1,

    /// <summary>"Cóng": a loser that never played.</summary>
    NeverPlayed = 2,

    /// <summary>"Đền": the seat that pays for others — the gatekeeper, or the seat that went out on a two.</summary>
    Compensates = 3,

    /// <summary>"Thối 2": a loser that still holds a two.</summary>
    HeldTwos = 4,

    /// <summary>"Ăn Sâm": the declarer that went out.</summary>
    SamWon = 5,

    /// <summary>"Chặn Sâm": the seat that blocked the declarer.</summary>
    SamBlocked = 6,
}

/// <summary>One line of what a seat owes or of what it receives. Every number of a line is above zero.</summary>
/// <param name="Count">How many of the thing the reason names: cards left, twos, seats paid for, chops, bills collected; 1 for a flat bill.</param>
/// <param name="Cards">What the line is worth, in cards.</param>
/// <param name="Amount"><paramref name="Cards"/> times the stake.</param>
public readonly record struct SettlementLine(SettlementReason Reason, int Count, int Cards, long Amount);

/// <summary>
/// What a finished round does to ONE seat, by its parts. A seat's <see cref="Net"/> may be of either sign whoever it is.
/// <para>
/// THE GUARD AT THE HOLD is here: a seat that owes more than <see cref="SamLocPrices.MaximumBillInCards"/> cards of the
/// round's rules for its number of seats cannot be built, as a round that does not balance cannot (<see cref="RoundSettlement"/>). What
/// the server held at the deal would not cover it, so it stops here, before any money moves. It cannot fire while that
/// maximum is the maximum (MaximumLossTests): it is there for the day a rule changes and the proof was not run again.
/// </para>
/// </summary>
public sealed record SeatSettlement
{
    /// <param name="owes">What the seat pays other seats: its end-of-round bills, then its chop debts.</param>
    /// <param name="receives">What other seats pay it: what it collects of the bills, then the chop money owed to it.</param>
    /// <param name="rakePaid">The house's part of what the seat collects of the bills.</param>
    /// <param name="prices">The prices of the round's rules: what the hold was taken by.</param>
    /// <param name="players">The round's number of seats: what the hold was taken for.</param>
    public SeatSettlement(int seat, ImmutableArray<SettlementLine> owes, ImmutableArray<SettlementLine> receives, long rakePaid, ResultMark mark, SamLocPrices prices, int players)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rakePaid);
        ArgumentNullException.ThrowIfNull(prices);
        Seat = seat;
        Owes = owes;
        Receives = receives;
        RakePaid = rakePaid;
        Mark = mark;
        var maximum = prices.MaximumBillInCards(players);
        if (OwedInCards > maximum)
        {
            throw new InvalidOperationException($"Seat {seat} owes {OwedInCards} cards: above the maximum loss of {maximum} cards for {players} seats.");
        }

        Net = checked(AmountOf(receives) - AmountOf(owes) - rakePaid);
    }

    public int Seat { get; }

    public ImmutableArray<SettlementLine> Owes { get; }

    public ImmutableArray<SettlementLine> Receives { get; }

    public long RakePaid { get; }

    /// <summary>The words the client shows under the seat.</summary>
    public ResultMark Mark { get; }

    /// <summary>What the seat's balance changes by: everything it receives, less everything it owes, less the rake it paid.</summary>
    public long Net { get; }

    /// <summary>Everything the seat owes, in cards: what the hold taken at the deal has to cover.</summary>
    public int OwedInCards => Owes.Sum(line => line.Cards);

    /// <summary>What the seat collects of the end-of-round bills: the base of its rake.</summary>
    public long Collected => Receives.Where(line => line.Reason == SettlementReason.Collected).Sum(line => line.Amount);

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
    /// <param name="collected">What the end-of-round bills add up to: the base of the rake. Chop money is no part of it.</param>
    /// <param name="rake">What the seats paid of rake, each on what it collected, rounded down.</param>
    public RoundSettlement(long stake, int rakeBasisPoints, ImmutableArray<SeatSettlement> seats, ImmutableArray<Chop> chops, long collected, long rake)
    {
        long nets = 0;
        long rakePaid = 0;
        long collectedBySeats = 0;
        foreach (var seat in seats)
        {
            nets = checked(nets + seat.Net);
            rakePaid = checked(rakePaid + seat.RakePaid);
            collectedBySeats = checked(collectedBySeats + seat.Collected);
        }

        if (nets + rake != 0 || rakePaid != rake || collectedBySeats != collected || rake > Settlement.RakeOf(collected, rakeBasisPoints))
        {
            throw new InvalidOperationException(
                $"The round does not balance: its seats' nets add up to {nets}, they paid {rakePaid} of rake on {collectedBySeats} collected, "
                + $"and the rake is {rake} on {collected}.");
        }

        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
        Seats = seats;
        Chops = chops;
        Collected = collected;
        Rake = rake;
    }

    public long Stake { get; }

    public int RakeBasisPoints { get; }

    public ImmutableArray<SeatSettlement> Seats { get; }

    public ImmutableArray<Chop> Chops { get; }

    public long Collected { get; }

    public long Rake { get; }
}

/// <summary>
/// The rule sheet's "CÁCH TÍNH ĐIỂM TRONG LUẬT CHƠI SÂM LỐC" (lc_sam.png), in cards ("Mỗi lá bài được tính bằng 1 lần tiền
/// cược"), as the owner answered S1–S13 on 2026-10-26, with the numbers of the round's rules (<see cref="SamLocPrices"/>,
/// <see cref="RoundOutcome.Rules"/>). At the end of a round the seats pay, by how it ended:
/// <list type="bullet">
/// <item>a seat went out — every other seat pays it its cards left, or <see cref="SamLocPrices.NeverPlayedCards"/> when it
///   never played, and more for every two and every four of a kind it still holds (<see cref="SamLocPrices.HeldExtraInCards"/>:
///   a held four costs nothing where its price is zero);</item>
/// <item>it went out on a two — it pays every other seat <see cref="SamLocPrices.WentOutOnTwoCards"/>, and nobody pays it;</item>
/// <item>it went out right after its gatekeeper let it — the gatekeeper pays it <see cref="SamLocPrices.GatekeeperCards"/> for
///   every loser, and nobody else pays;</item>
/// <item>a declarer went out — every other seat pays it <see cref="SamLocPrices.SamCards"/>; a seat blocked the declarer —
///   the declarer pays the blocker <see cref="SamLocPrices.SamCards"/> for every other seat;</item>
/// <item>a seat won at the deal — every other seat pays it <see cref="SamLocPrices.InstantWinCards"/>.</item>
/// </list>
/// Chop money comes on top, seat to seat, whoever wins: for every chop the chopped seat owes <see cref="Chop.PriceInCards"/>
/// stakes to the chopper — or, where the rules pay a chain of chops to its last chopper (<see cref="ChainedChopPayee.LastChopper"/>),
/// to the chopper of the chain's last link. A chop that costs nothing, and a debt a seat would owe itself (it chopped back
/// the seat that chopped it, and ended the chain), make no line. A seat that collects pays the rake on what it collects of
/// the end-of-round bills, rounded down — never on chop money.
/// </summary>
public static class Settlement
{
    /// <summary>Ratios are integers in basis points (CLAUDE.md rule 8).</summary>
    public const int WholeInBasisPoints = 10_000;

    /// <param name="stake">The table's stake: the price of one card.</param>
    /// <param name="rakeBasisPoints">The house's part of what a seat collects, in basis points.</param>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var players = outcome.Hands.Length;
        var prices = outcome.Rules.Prices;
        prices.RequireStake(stake, players);
        if (rakeBasisPoints is < 0 or > WholeInBasisPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points.");
        }

        RequireOutcome(outcome);
        var bills = BillsOf(outcome, prices);
        var payees = PayeesOf(outcome.Chops, outcome.Rules.ChainedChops);

        var seats = ImmutableArray.CreateBuilder<SeatSettlement>(players);
        long collected = 0;
        long rake = 0;
        foreach (var (seat, _) in outcome.Hands)
        {
            // What the seat owes: its bills by reason, then one line for the chops it suffered.
            var owes = ImmutableArray.CreateBuilder<SettlementLine>();
            foreach (var reason in bills.Where(bill => bill.Payer == seat).Select(bill => bill.Reason).Distinct())
            {
                var mine = bills.Where(bill => bill.Payer == seat && bill.Reason == reason).ToArray();
                owes.Add(Line(reason, mine.Sum(bill => bill.Count), mine.Sum(bill => bill.Cards), stake));
            }

            // What it collects of the bills — its rake is taken from that and from nothing else —, then its chop money.
            var paidTo = bills.Where(bill => bill.Payee == seat).ToArray();
            ImmutableArray<SettlementLine> collects = paidTo.Length == 0 ? [] : [Line(SettlementReason.Collected, paidTo.Length, paidTo.Sum(bill => bill.Cards), stake)];
            var seatRake = collects.IsEmpty ? 0 : RakeOf(collects[0].Amount, rakeBasisPoints);
            collected = checked(collected + (collects.IsEmpty ? 0 : collects[0].Amount));
            rake = checked(rake + seatRake);

            // Building the seat is where the hold is guarded (SeatSettlement).
            seats.Add(new SeatSettlement(
                seat,
                WithChopLine(owes.ToImmutable(), SettlementReason.ChopPaid, outcome.Chops, payees, seat, stake),
                WithChopLine(collects, SettlementReason.ChopReceived, outcome.Chops, payees, seat, stake),
                seatRake,
                MarkOf(outcome, seat),
                prices,
                players));
        }

        return new RoundSettlement(stake, rakeBasisPoints, seats.MoveToImmutable(), outcome.Chops, collected, rake);
    }

    /// <summary>⌊<paramref name="collected"/> × <paramref name="basisPoints"/> / 10,000⌋, exact for every JavaScript-safe amount.</summary>
    public static long RakeOf(long collected, int basisPoints) =>
        (long)((Int128)collected * basisPoints / WholeInBasisPoints);

    // Every end-of-round bill: who pays whom, why, and how many cards.
    private static List<Bill> BillsOf(RoundOutcome outcome, SamLocPrices prices)
    {
        var players = outcome.Hands.Length;
        var bills = new List<Bill>();
        var finisher = outcome.FinisherSeat;
        switch (outcome.Ending)
        {
            case RoundEnding.InstantWin:
                var instant = outcome.InstantWin!.Value.Seat;
                bills.AddRange(Others(outcome, instant).Select(seat => new Bill(seat, instant, SettlementReason.InstantWin, 1, prices.InstantWinCards)));
                break;
            case RoundEnding.WentOut:
                foreach (var (seat, hand) in outcome.Hands.Where(h => h.Seat != finisher))
                {
                    var neverPlayed = hand.Count == Deal.HandSize;
                    bills.Add(neverPlayed
                        ? new Bill(seat, finisher!.Value, SettlementReason.NeverPlayed, 1, prices.NeverPlayedCards)
                        : new Bill(seat, finisher!.Value, SettlementReason.CardsLeft, hand.Count, hand.Count));
                    var twos = hand.CountOfRank(Card.TwoRank);
                    if (twos > 0)
                    {
                        bills.Add(new Bill(seat, finisher.Value, SettlementReason.HeldTwo, twos, twos * (neverPlayed ? prices.CardsPerHeldTwoNeverPlayed : prices.CardsPerHeldTwo)));
                    }

                    var perFour = neverPlayed ? prices.CardsPerHeldFourNeverPlayed : prices.CardsPerHeldFour;
                    var fours = SamLocPrices.FoursOfAKindIn(hand);
                    if (perFour > 0 && fours > 0)
                    {
                        bills.Add(new Bill(seat, finisher.Value, SettlementReason.HeldFour, fours, fours * perFour));
                    }
                }

                break;
            case RoundEnding.WentOutOnTwo:
                bills.AddRange(Others(outcome, finisher!.Value).Select(seat => new Bill(finisher.Value, seat, SettlementReason.WentOutOnTwo, 1, prices.WentOutOnTwoCards)));
                break;
            case RoundEnding.GatekeeperPays:
                bills.Add(new Bill(outcome.GatekeeperSeat!.Value, finisher!.Value, SettlementReason.GatekeeperPays, players - 1, prices.GatekeeperCards * (players - 1)));
                break;
            case RoundEnding.SamWon:
                bills.AddRange(Others(outcome, finisher!.Value).Select(seat => new Bill(seat, finisher.Value, SettlementReason.SamWon, 1, prices.SamCards)));
                break;
            case RoundEnding.SamBlocked:
                bills.Add(new Bill(outcome.DeclarerSeat!.Value, finisher!.Value, SettlementReason.SamCaught, players - 1, prices.SamCards * (players - 1)));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(outcome), outcome.Ending, "Unknown ending.");
        }

        return bills;
    }

    private static IEnumerable<int> Others(RoundOutcome outcome, int seat) => outcome.Hands.Select(h => h.Seat).Where(other => other != seat);

    private static ResultMark MarkOf(RoundOutcome outcome, int seat) => outcome.Ending switch
    {
        RoundEnding.WentOut when seat != outcome.FinisherSeat && outcome.Hands.Single(h => h.Seat == seat).Hand is var hand =>
            hand.Count == Deal.HandSize ? ResultMark.NeverPlayed : hand.CountOfRank(Card.TwoRank) > 0 ? ResultMark.HeldTwos : ResultMark.None,
        RoundEnding.WentOutOnTwo when seat == outcome.FinisherSeat => ResultMark.Compensates,
        RoundEnding.GatekeeperPays when seat == outcome.GatekeeperSeat => ResultMark.Compensates,
        RoundEnding.SamWon when seat == outcome.FinisherSeat => ResultMark.SamWon,
        RoundEnding.SamBlocked when seat == outcome.DeclarerSeat => ResultMark.SamCaught,
        RoundEnding.SamBlocked when seat == outcome.FinisherSeat => ResultMark.SamBlocked,
        _ => ResultMark.None,
    };

    // The seat each chop is paid to: its chopper, or under LastChopper the chopper of the last link of its chain — the chops
    // after it that each chopped the one before (Chop.ChopsAChop, checked by RequireOutcome).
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

    // The lines, and one more for all the chops the seat owes (ChopPaid: the prices of its own plays chopped) or is paid
    // (ChopReceived) when there is any. A chop that costs nothing moves nothing, and a seat that ended the chain its own play
    // was chopped in owes that price to nobody: neither makes a line, so every line is above zero and the hold counts no debt
    // a seat owes itself.
    private static ImmutableArray<SettlementLine> WithChopLine(
        ImmutableArray<SettlementLine> lines, SettlementReason reason, ImmutableArray<Chop> chops, int[] payees, int seat, long stake)
    {
        var count = 0;
        var cards = 0;
        for (var i = 0; i < chops.Length; i++)
        {
            if (chops[i].PriceInCards > 0 && chops[i].ChoppedSeat != payees[i]
                && (reason == SettlementReason.ChopPaid ? chops[i].ChoppedSeat : payees[i]) == seat)
            {
                count++;
                cards += chops[i].PriceInCards;
            }
        }

        return count == 0 ? lines : lines.Add(Line(reason, count, cards, stake));
    }

    // An outcome no round can end in is an error of the caller, never a debt. What every round guarantees, asked here:
    // the seats are each once, the ending has the seats it names, the seat that went out holds nothing and the others hold
    // something, a declared round has no chop, and every chop is between two seats of the round, of a play the rules price
    // at its own price, of cards that left every hand and are chopped once. A chop that chopped a chop (Chop.ChopsAChop)
    // chopped the play of the chop just before it: the seat chopped is the chopper before, and what it chopped is a chop of
    // what was chopped before — who a chain pays rests on this.
    private static void RequireOutcome(RoundOutcome outcome)
    {
        var seats = outcome.Hands.Select(h => h.Seat).ToArray();
        if (seats.Distinct().Count() != seats.Length || outcome.Chops.IsDefault)
        {
            throw new ArgumentException("An outcome has each seat once and a list of chops.", nameof(outcome));
        }

        bool Has(int? seat) => seat is { } s && seats.Contains(s);

        var finisherHand = outcome.FinisherSeat is { } f && Has(f) ? outcome.Hands.Single(h => h.Seat == f).Hand : CardSet.Empty;
        var shaped = outcome.Ending switch
        {
            RoundEnding.InstantWin => outcome.InstantWin is { } win && Has(win.Seat) && outcome.FinisherSeat is null && outcome.Chops.IsEmpty
                && outcome.Hands.All(h => h.Hand.Count == Deal.HandSize),
            RoundEnding.SamBlocked => Has(outcome.FinisherSeat) && Has(outcome.DeclarerSeat) && outcome.FinisherSeat != outcome.DeclarerSeat
                && outcome.FinishingPlay is not null && outcome.Chops.IsEmpty,
            _ => Has(outcome.FinisherSeat) && outcome.FinishingPlay is not null && finisherHand.IsEmpty
                && outcome.Hands.All(h => h.Seat == outcome.FinisherSeat || !h.Hand.IsEmpty)
                && outcome.Ending switch
                {
                    RoundEnding.SamWon => outcome.DeclarerSeat == outcome.FinisherSeat && outcome.Chops.IsEmpty,
                    RoundEnding.WentOutOnTwo => outcome.DeclarerSeat is null && outcome.FinishingPlay.Cards.CountOfRank(Card.TwoRank) > 0,
                    RoundEnding.GatekeeperPays => outcome.DeclarerSeat is null && Has(outcome.GatekeeperSeat) && outcome.GatekeeperSeat != outcome.FinisherSeat,
                    RoundEnding.WentOut => outcome.DeclarerSeat is null,
                    _ => false,
                },
        };
        if (!shaped)
        {
            throw new ArgumentException($"An outcome of {outcome.Ending} that no round ends in.", nameof(outcome));
        }

        var gone = CardSet.Empty;
        for (var index = 0; index < outcome.Chops.Length; index++)
        {
            var chop = outcome.Chops[index];
            if (chop.ChopperSeat == chop.ChoppedSeat || !Has(chop.ChopperSeat) || !Has(chop.ChoppedSeat))
            {
                throw new ArgumentException($"A chop is between two seats of the round, not seats {chop.ChopperSeat} and {chop.ChoppedSeat}.", nameof(outcome));
            }

            if (outcome.Rules.ChopPriceInCards(chop.Chopped) is not { } price || chop.PriceInCards != price)
            {
                throw new ArgumentException(
                    $"{chop.Chopped.Cards} chopped costs {outcome.Rules.ChopPriceInCards(chop.Chopped)} cards (none: nothing chops it), not {chop.PriceInCards}.", nameof(outcome));
            }

            if (chop.ChopsAChop && (index == 0
                || chop.ChoppedSeat != outcome.Chops[index - 1].ChopperSeat
                || !outcome.Rules.IsChopOf(chop.Chopped, outcome.Chops[index - 1].Chopped)))
            {
                throw new ArgumentException(
                    $"{chop.Chopped.Cards} of seat {chop.ChoppedSeat} is said to be a chop: it would be the play of the chop just before, and it is not.", nameof(outcome));
            }

            if (chop.Chopped.Cards.Overlaps(gone) || outcome.Hands.Any(h => h.Hand.Overlaps(chop.Chopped.Cards)))
            {
                throw new ArgumentException($"{chop.Chopped.Cards} was chopped: it is in no hand any more, and it is chopped once.", nameof(outcome));
            }

            gone = gone.Union(chop.Chopped.Cards);
        }
    }

    private static SettlementLine Line(SettlementReason reason, int count, int cards, long stake) => new(reason, count, cards, checked(cards * stake));

    /// <summary>One end-of-round bill.</summary>
    private readonly record struct Bill(int Payer, int Payee, SettlementReason Reason, int Count, int Cards);
}
