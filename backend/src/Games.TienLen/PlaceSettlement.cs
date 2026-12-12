using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>
/// The places paid in multiples of the stake ("tiền theo hạng"): the settlement of a variant whose round is played until
/// every place is taken (<see cref="RoundEnding.AllPlaced"/>), at its numbers (<see cref="PlacePrices"/>; a unit is half a
/// stake). The owner's table (2026-12-12, confirmed 2026-12-13; docs/cong/SO-LUAT-NHOM-A.md §11.2):
/// <list type="number">
/// <item>last place pays first place <see cref="PlacePrices.LastPlace"/> ("bét"), and its thối — the twos and bombs it still
///   holds, at the prices of a chop — to the place just above it;</item>
/// <item>a seat knocked out for never playing a card ("cóng") pays first place <see cref="PlacePrices.NeverPlayed"/> and the
///   thối of its thirteen cards, instead of what its place would pay. Such seats are below every place, so a table that has
///   one has no other last place, and nobody else pays thối ("D bét, C ba");</item>
/// <item>at a table of four, third place pays second place <see cref="PlacePrices.ThirdPlace"/> ("ba"), unless it is a seat
///   knocked out; at a table of three, second place neither pays nor is paid for its place;</item>
/// <item>when first place went out on the 3♠ alone ("đút 3 bích"), what a seat pays FIRST PLACE for its place is paid once
///   more — last place's and a knocked-out seat's; thối is not, and third place's is not;</item>
/// <item>a seat that wins at the deal ("tới trắng") is paid <see cref="PlacePrices.InstantWin"/> and the thối of their
///   thirteen cards by every other seat.</item>
/// </list>
/// Chop money comes on top, seat to seat, as in every variant: the seat chopped owes the price of its own cards
/// (<see cref="TienLenPrices.ChopPriceInUnits"/>) to its chopper — for a chain, to the chain's last chopper
/// (<see cref="TienLenRules.ChainedChops"/>). A seat that went out may still be chopped on its last play, and pays. Chop
/// money is not doubled and not raked. The rake is taken from each seat that is paid at the end, on what it is paid at the
/// end, rounded down seat by seat. No bill is capped: the server holds <see cref="TienLenPrices.MaximumLoss"/> at the deal.
/// </summary>
public static class PlaceSettlement
{
    /// <param name="stake">The table's stake: two units, so an even number.</param>
    /// <param name="rakeBasisPoints">The house's part of what each seat is paid at the end, in basis points.</param>
    public static RoundSettlement Settle(RoundOutcome outcome, long stake, int rakeBasisPoints)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var prices = outcome.Rules.Prices as PlacePrices
            ?? throw new ArgumentException("The round was played under rules that do not pay places.", nameof(outcome));
        prices.RequireStake(stake, outcome.Hands.Length);
        TienLenSettlement.RequireRake(rakeBasisPoints);
        TienLenSettlement.RequireWinner(outcome);
        TienLenSettlement.RequireChops(outcome, prices);
        RequirePlaces(outcome);

        var bills = BillsOf(outcome, prices, stake);
        var payees = TienLenSettlement.PayeesOf(outcome.Chops, outcome.Rules.ChainedChops);
        var seats = ImmutableArray.CreateBuilder<SeatSettlement>(outcome.Hands.Length);
        long collected = 0;
        long rake = 0;
        foreach (var (seat, _) in outcome.Hands)
        {
            var owes = ImmutableArray.CreateBuilder<SettlementLine>();
            var payers = new HashSet<int>();
            var paidUnits = 0;
            foreach (var bill in bills)
            {
                if (bill.Payer == seat)
                {
                    owes.AddRange(bill.Lines);
                }

                if (bill.Payee == seat)
                {
                    payers.Add(bill.Payer);
                    paidUnits += TienLenSettlement.UnitsOf(bill.Lines);
                }
            }

            // The rake of this seat, from what it is paid at the end and from nothing else: no chop money is in it.
            var paid = prices.AmountOf(paidUnits, stake);
            var seatRake = TienLenSettlement.RakeOf(paid, rakeBasisPoints);
            collected = checked(collected + paid);
            rake = checked(rake + seatRake);

            ImmutableArray<SettlementLine> collects = paidUnits > 0
                ? [TienLenSettlement.Line(SettlementReason.Collected, payers.Count, paidUnits, prices, stake)]
                : [];
            var receives = TienLenSettlement.WithChopLine(collects, SettlementReason.ChopReceived, outcome.Chops, payees, seat, prices, stake);
            var owed = TienLenSettlement.WithChopLine(owes.ToImmutable(), SettlementReason.ChopPaid, outcome.Chops, payees, seat, prices, stake);

            // Building the seat is where the hold is guarded (SeatSettlement): StakeMultiplesMaximumLossTests proves that no
            // seat owes more than MaximumBillInUnits, and a change of the prices must prove it again.
            seats.Add(new SeatSettlement(seat, owed, receives, seatRake, prices.MaximumBillInUnits));
        }

        return new RoundSettlement(outcome.WinnerSeat, stake, rakeBasisPoints, seats.MoveToImmutable(), outcome.Chops, collected, rake);
    }

    /// <summary>What one seat pays another at the end of the round.</summary>
    private readonly record struct Bill(int Payer, int Payee, ImmutableArray<SettlementLine> Lines);

    private static List<Bill> BillsOf(RoundOutcome outcome, PlacePrices prices, long stake)
    {
        var bills = new List<Bill>();
        if (outcome.InstantWin is not null)
        {
            foreach (var (seat, hand) in outcome.Hands)
            {
                if (seat != outcome.WinnerSeat)
                {
                    bills.Add(new Bill(seat, outcome.WinnerSeat, WithThoi([Line(SettlementReason.InstantWin, prices.InstantWin)], hand)));
                }
            }

            return bills;
        }

        var first = outcome.WinnerSeat;
        var places = outcome.Places;
        foreach (var seat in outcome.NeverPlayed)
        {
            bills.Add(new Bill(seat, first, WithThoi(ToFirstPlace(SettlementReason.NeverPlayed, prices.NeverPlayed), HandOf(outcome, seat))));
        }

        // Last place is a seat that played only when no seat was knocked out: the knocked-out seats are below every place.
        if (outcome.NeverPlayed.IsEmpty)
        {
            var last = places[^1];
            bills.Add(new Bill(last, first, ToFirstPlace(SettlementReason.LastPlace, prices.LastPlace)));
            var thoi = WithThoi([], HandOf(outcome, last));
            if (!thoi.IsEmpty)
            {
                bills.Add(new Bill(last, places[^2], thoi));
            }
        }

        // Third place is a seat that played when three seats did.
        if (outcome.Hands.Length == Deal.MaximumPlayers && places.Length >= 3)
        {
            bills.Add(new Bill(places[2], places[1], [Line(SettlementReason.ThirdPlace, prices.ThirdPlace)]));
        }

        return bills;

        SettlementLine Line(SettlementReason reason, int units) => TienLenSettlement.Line(reason, 1, units, prices, stake);

        ImmutableArray<SettlementLine> ToFirstPlace(SettlementReason reason, int units) => outcome.ThreeOfSpadesFinish
            ? [Line(reason, units), Line(SettlementReason.ThreeOfSpadesFinish, units)]
            : [Line(reason, units)];

        ImmutableArray<SettlementLine> WithThoi(ImmutableArray<SettlementLine> lines, CardSet hand)
        {
            var builder = lines.ToBuilder();
            TienLenSettlement.AddPenaltyLines(builder, hand, prices, stake);
            return builder.ToImmutable();
        }
    }

    // What every round played until every place is taken guarantees, and is asked of the outcome here:
    //   - a round won at the deal has no places, and every hand is as dealt;
    //   - a round that was played names first place's last play, and first place is its winner;
    //   - every seat has one place, or was knocked out, never both;
    //   - every place but the last went out; the last holds 1 to 12 cards - unless it is first place alone, every other
    //     seat knocked out;
    //   - a seat knocked out holds its thirteen cards, and no chop names it: it never played.
    private static void RequirePlaces(RoundOutcome outcome)
    {
        if (outcome.Places.IsDefault || outcome.NeverPlayed.IsDefault)
        {
            throw new ArgumentException("An outcome has a list of places and of seats knocked out, empty when there is none.", nameof(outcome));
        }

        if (outcome.InstantWin is not null)
        {
            if (!outcome.Places.IsEmpty || !outcome.NeverPlayed.IsEmpty || outcome.Hands.Any(h => h.Hand.Count != Deal.HandSize))
            {
                throw new ArgumentException("A round won at the deal has no places, and ends with every hand as dealt.", nameof(outcome));
            }

            return;
        }

        var places = outcome.Places;
        if (outcome.FinishingPlay is null || places.IsEmpty || places[0] != outcome.WinnerSeat)
        {
            throw new ArgumentException("A round that was played has first place, its winner, and first place's last play.", nameof(outcome));
        }

        if (places.Length + outcome.NeverPlayed.Length != outcome.Hands.Length
            || outcome.Hands.Any(h => places.Count(seat => seat == h.Seat) + outcome.NeverPlayed.Count(seat => seat == h.Seat) != 1))
        {
            throw new ArgumentException("Every seat of the round has one place, or was knocked out.", nameof(outcome));
        }

        for (var i = 0; i < places.Length; i++)
        {
            var held = HandOf(outcome, places[i]).Count;
            var wentOut = i < places.Length - 1 || places.Length == 1;
            if (wentOut ? held != 0 : held is < 1 or >= Deal.HandSize)
            {
                throw new ArgumentException(
                    $"Seat {places[i]} has place {i + 1} of {places.Length} and holds {held} cards: every place but the last went out, and the last has played.",
                    nameof(outcome));
            }
        }

        foreach (var seat in outcome.NeverPlayed)
        {
            if (HandOf(outcome, seat).Count != Deal.HandSize || outcome.Chops.Any(chop => chop.ChopperSeat == seat || chop.ChoppedSeat == seat))
            {
                throw new ArgumentException($"Seat {seat} was knocked out for never playing a card: it holds thirteen, and chopped nothing and was not chopped.", nameof(outcome));
            }
        }
    }

    private static CardSet HandOf(RoundOutcome outcome, int seat)
    {
        foreach (var (each, hand) in outcome.Hands)
        {
            if (each == seat)
            {
                return hand;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the round.", nameof(outcome));
    }
}
