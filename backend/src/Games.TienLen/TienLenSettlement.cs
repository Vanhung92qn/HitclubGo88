using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// The one door to the money of a round, for every variant: the round's own rules (<see cref="RoundOutcome.Rules"/>) say
/// what the server holds at the deal (<see cref="TienLenRules.MaximumLoss"/>) and how the outcome is settled — by counting
/// cards (<see cref="CardCountSettlement"/>) or by places (<see cref="PlaceSettlement"/>). What the algorithms share is here:
/// chop money, the rake, and what a chop moves on the table.
/// </summary>
public static class TienLenSettlement
{
    /// <summary>Ratios are integers in basis points (CLAUDE.md rule 8).</summary>
    public const int WholeInBasisPoints = 10_000;

    /// <summary>
    /// The round settled by its own rules, for the server that took the hold: <paramref name="heldPerSeat"/> is what it held
    /// of each seat at the deal. That must be what the round's rules hold (<see cref="TienLenRules.MaximumLoss"/>): a hold
    /// worked out from another variant's numbers is refused in EVERY round, not only in the rare one that would owe past it.
    /// </summary>
    /// <param name="stake">The table's stake.</param>
    /// <param name="rakeBasisPoints">The house's part of what a seat collects at the end of the round, in basis points.</param>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints, long heldPerSeat)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var hold = outcome.Rules.MaximumLoss(stake, outcome.Hands.Length);
        if (heldPerSeat != hold)
        {
            throw new ArgumentException(
                $"The server held {heldPerSeat} of each seat, and the round's rules hold {hold} at a stake of {stake}: the hold and the round are of two variants.",
                nameof(heldPerSeat));
        }

        return outcome.Rules.Prices.Settle(outcome, stake, rakeBasisPoints);
    }

    /// <summary>
    /// What a chop moves the moment it is made, in units, for a table that shows each chop as it happens: from the seat
    /// chopped (<see cref="Chop.ChoppedSeat"/>) to the seat that chopped. For a chop paid to its chopper that is its price;
    /// when a chain is paid to its last chopper, the seat chopped hands on everything the chain has taken so far, its own
    /// cards included — so that after every chop each seat is down by its own cards chopped, and the chain's last chopper
    /// holds the rest. Nothing moves before the settlement, which pays the same nets at the end. In money:
    /// <see cref="TienLenRules.AmountOf"/>.
    /// </summary>
    /// <param name="chops">The round's chops so far (<see cref="RoundState.Chops"/>).</param>
    /// <param name="index">The chop to move, usually the last one.</param>
    public static int TransferInUnits(TienLenRules rules, ImmutableArray<Chop> chops, int index)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, chops.Length);
        var units = chops[index].PriceInUnits;
        for (var link = index; rules.ChainedChops == ChainedChopPayee.LastChopper && chops[link].ChopsAChop; link--)
        {
            if (link == 0)
            {
                throw new ArgumentException("The first chop of a round chopped no chop.", nameof(chops));
            }

            units += chops[link - 1].PriceInUnits;
        }

        return units;
    }

    /// <summary>⌊<paramref name="collected"/> × <paramref name="basisPoints"/> / 10,000⌋, exact for every JavaScript-safe amount.</summary>
    public static long RakeOf(long collected, int basisPoints) =>
        (long)((Int128)collected * basisPoints / WholeInBasisPoints);

    internal static void RequireRake(int rakeBasisPoints)
    {
        if (rakeBasisPoints is < 0 or > WholeInBasisPoints)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "The rake is 0 to 10,000 basis points.");
        }
    }

    /// <summary>A line of a settlement: its units, and their money at this stake.</summary>
    internal static SettlementLine Line(SettlementReason reason, int count, int units, TienLenPrices prices, long stake) =>
        new(reason, count, units, prices.AmountOf(units, stake));

    internal static int UnitsOf(ImmutableArray<SettlementLine> lines)
    {
        var units = 0;
        foreach (var line in lines)
        {
            units += line.Units;
        }

        return units;
    }

    /// <summary>
    /// What a hand still held costs: a line for its red twos, its black twos, and each kind of bomb it is charged for — its
    /// cards split into bombs the way that costs it most, a card in one bomb at most ("thối").
    /// </summary>
    internal static void AddPenaltyLines(ImmutableArray<SettlementLine>.Builder lines, CardSet hand, TienLenPrices prices, long stake)
    {
        var bombs = prices.CostliestBombs(hand);
        var (redTwos, blackTwos) = TienLenPrices.TwosOf(hand);
        AddPenalty(SettlementReason.HeldRedTwo, redTwos, prices.RedTwo);
        AddPenalty(SettlementReason.HeldBlackTwo, blackTwos, prices.BlackTwo);
        AddPenalty(SettlementReason.HeldThreePairStraight, bombs.ThreePairStraights, prices.ThreePairStraight);
        AddPenalty(SettlementReason.HeldFourOfAKind, bombs.FoursOfAKind, prices.FourOfAKind);
        AddPenalty(SettlementReason.HeldFourPairStraight, bombs.FourPairStraights, prices.FourPairStraight);

        void AddPenalty(SettlementReason reason, int count, int unitsEach)
        {
            if (count > 0)
            {
                lines.Add(Line(reason, count, count * unitsEach, prices, stake));
            }
        }
    }

    // The seat each chop is paid to: its chopper, or under LastChopper the chopper of the last link of its chain - the
    // chops after it that each chopped the one before (Chop.ChopsAChop, checked by RequireChops).
    internal static int[] PayeesOf(ImmutableArray<Chop> chops, ChainedChopPayee chainedChops)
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
    internal static ImmutableArray<SettlementLine> WithChopLine(
        ImmutableArray<SettlementLine> lines, SettlementReason reason, ImmutableArray<Chop> chops, int[] payees, int seat, TienLenPrices prices, long stake)
    {
        var count = 0;
        var units = 0;
        for (var i = 0; i < chops.Length; i++)
        {
            if ((reason == SettlementReason.ChopPaid ? chops[i].ChoppedSeat : payees[i]) == seat)
            {
                count++;
                units += chops[i].PriceInUnits;
            }
        }

        return count == 0 ? lines : lines.Add(Line(reason, count, units, prices, stake));
    }

    // The winner: exactly one hand of the outcome is its.
    internal static void RequireWinner(RoundOutcome outcome)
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

    // A chop the round cannot have made is an error of the caller, never a debt. What every round guarantees, and is
    // asked of the outcome here:
    //   - a round won at the deal has no chop;
    //   - a chop is between two seats of the round, of something that can be chopped, at its own price;
    //   - a chop that chopped a chop (Chop.ChopsAChop) chopped the bomb of the chop just before it: the seat chopped is
    //     the chopper before, and what it chopped chops what was chopped before - the payee of a chain rests on this;
    //   - what was chopped has left every hand, and is chopped once.
    // Nothing here is a threshold on money: the one guard at the hold is where a seat's result is built (SeatSettlement).
    internal static void RequireChops(RoundOutcome outcome, TienLenPrices prices)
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

            if (chop.PriceInUnits != prices.ChopPriceInUnits(chop.Chopped))
            {
                throw new ArgumentException($"{chop.Chopped.Cards} chopped costs {prices.ChopPriceInUnits(chop.Chopped)} units, not {chop.PriceInUnits}.", nameof(outcome));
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
    }
}
