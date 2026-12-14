using System.Collections.Immutable;
using Games.Phom.FlatEats;
using Games.Phom.RisingEats;
using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

/// <summary>
/// The hold at the deal (<see cref="PhomRuleSet.MaximumLoss"/>) covers everything a seat can owe. The bounds are argued at
/// <see cref="FlatEatsRules.MostOwedPerOtherSeat"/> (Sunwin) and <see cref="RisingEatsRules.MostOwedPerOtherSeat"/> (Hitclub, Go88);
/// RoundPropertyTests checks them on 10,000 rounds each; here each is reached exactly at two seats, and the guard that stands
/// behind them is seen to fire.
/// </summary>
public sealed class MaximumLossTests
{
    [Theory]
    [InlineData(2, 11)]
    [InlineData(3, 22)]
    [InlineData(4, 33)]
    public void The_hold_is_eleven_stakes_for_every_other_seat(int players, int stakes)
    {
        Assert.Equal(stakes, FlatEatsRules.Rules.MaximumOwedInStakes(players));
        Assert.Equal(stakes * 2_000L, FlatEatsRules.Rules.MaximumLoss(2_000, players));
        Assert.Throws<ArgumentOutOfRangeException>(() => FlatEatsRules.Rules.MaximumLoss(0, players));
        Assert.Throws<ArgumentOutOfRangeException>(() => FlatEatsRules.Rules.MaximumOwedInStakes(players + 3));
    }

    [Theory]
    [InlineData(2, 17)]
    [InlineData(3, 34)]
    [InlineData(4, 51)]
    public void The_hold_of_Hitclub_and_Go88_is_seventeen_stakes_for_every_other_seat(int players, int stakes)
    {
        Assert.Equal(stakes, RisingEatsRules.Rules.MaximumOwedInStakes(players));
        Assert.Equal(stakes * 2_000L, RisingEatsRules.Rules.MaximumLoss(2_000, players));
        Assert.Throws<ArgumentOutOfRangeException>(() => RisingEatsRules.Rules.MaximumLoss(0, players));
    }

    /// <summary>
    /// Seat 0 throws 7♠, 9♣ and, in seat 1's laying turn, K♦; seat 1 eats all three — K♦ as its final card — and holds 5♠ 6♠ 9♥ 9♦
    /// J♦ Q♦ 2♦ 4♠ and <paramref name="spare"/> at the deal. The state is seat 1's, after the final eat.
    /// </summary>
    internal static RoundState ThreeEatsOfSeatZero(PhomRuleSet rules, string spare)
    {
        var deal = DealOf(
            0,
            new Dictionary<int, string>
            {
                [0] = "7s 9c Kd 2h 3c 8h 10c Qs Jh 6d",
                [1] = $"5s 6s 9h 9d Jd Qd {spare} 2d 4s",
            },
            "10h 3d 8c 5c");
        var state = Round.Start(deal, rules).State
            .Do(0, Move.Discard(C("7s")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("2d")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("9c")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("4s")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("10h")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("8c")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("Kd")))
            .Do(1, Move.Eat);
        Assert.True(state.IsLayingTurn && state.Eats[^1].IsFinal);
        return state;
    }

    [Fact]
    public void A_seat_whose_three_cards_were_eaten_by_the_winner_owes_the_whole_hold()
    {
        // Seat 1 eats 7♠ and 9♣ from seat 0, then K♦ as its final card, and wins: seat 0 pays the three eats (1 + 1 + 4)
        // and covers the table (5) — 11 stakes, all the hold of two seats.
        var outcome = ThreeEatsOfSeatZero(FlatEatsRules.Rules, "Ac").Do(1, Move.Declare).Outcome!;
        Assert.Equal((RoundEnding.Win, 1, (int?)0), (outcome.Ending, outcome.WinnerSeat, outcome.CoveringSeat));
        Assert.Equal(ResultPlace.CoveredWin, outcome.SeatOf(1).Place);
        Assert.Equal(ResultPlace.CoversTable, outcome.SeatOf(0).Place);

        var settlement = Settlement.Settle(outcome, 1, 0);
        Assert.Equal(FlatEatsRules.Rules.MaximumOwedInStakes(2), settlement.Seats[0].OwedInStakes);
        Assert.Equal(-FlatEatsRules.Rules.MaximumLoss(1, 2), settlement.Seats[0].Net);
    }

    [Fact]
    public void Under_Hitclub_and_Go88_rules_a_seat_owes_the_whole_hold_to_a_full_win_that_ate_three_of_its_cards()
    {
        // The same round with 8♠ for A♣: seat 1 eats 7♠ (1), 9♣ (2), then K♦ as its final card (4), and every card of its hand is in
        // a meld — a full win, 10. It ate the last final card itself, so nobody covers (F3 iii): seat 0 pays 7 + 10 = 17, all the
        // hold of two seats.
        var won = ThreeEatsOfSeatZero(RisingEatsRules.Rules, "8s");

        // Laying down the whole hand is still refused: a lay leaves a card.
        won.Refuses(1, Move.Lay(won.HandOf(1)), MoveRefusal.CannotLay);
        var outcome = won.Do(1, Move.Declare).Outcome!;
        Assert.Equal((RoundEnding.Win, 1, (int?)null), (outcome.Ending, outcome.WinnerSeat, outcome.CoveringSeat));
        Assert.Equal((ResultPlace.FullWin, ResultPlace.None), (outcome.SeatOf(1).Place, outcome.SeatOf(0).Place));
        Assert.Equal([1, 2, 4], outcome.Eats.Select(eat => eat.PriceInStakes));

        var settlement = Settlement.Settle(outcome, 1, 0);
        Assert.Equal(RisingEatsRules.Rules.MaximumOwedInStakes(2), settlement.Seats[0].OwedInStakes);
        Assert.Equal(-RisingEatsRules.Rules.MaximumLoss(1, 2), settlement.Seats[0].Net);
    }

    [Fact]
    public void Two_cards_eaten_by_the_winner_do_not_make_a_seat_cover()
    {
        // The same round, but seat 1 draws K♦ instead of eating a third card: a plain win, five stakes and the two eats.
        var deal = DealOf(
            0,
            new Dictionary<int, string>
            {
                [0] = "7s 9c 5h 2h 3c 8h 10c Qs Jh 6d",
                [1] = "5s 6s 9h 9d Jd Qd Ac 2d 4s",
            },
            "10h 3d 8c 5c Kd");
        var outcome = Round.Start(deal, FlatEatsRules.Rules).State
            .Do(0, Move.Discard(C("7s")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("2d")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("9c")))
            .Do(1, Move.Eat).Do(1, Move.Discard(C("4s")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("10h")))
            .Do(1, Move.Draw).Do(1, Move.Discard(C("8c")))
            .Do(0, Move.Draw).Do(0, Move.Discard(C("5h")))
            .Do(1, Move.Draw).Do(1, Move.Declare).Outcome!;

        Assert.Equal((RoundEnding.Win, (int?)null, ResultPlace.Win, ResultPlace.None), (outcome.Ending, outcome.CoveringSeat, outcome.SeatOf(1).Place, outcome.SeatOf(0).Place));
        Assert.Equal(5 + 2, Settlement.Settle(outcome, 1, 0).Seats[0].OwedInStakes);
    }

    [Fact]
    public void A_seat_that_would_owe_more_than_the_hold_cannot_be_settled()
    {
        // No round gets here; the guard is for the day a rule changes and the proof is not run again.
        ImmutableArray<SettlementLine> owes = [new(SettlementReason.CoversTable, 1, 5, 5), new(SettlementReason.EatPaid, 4, 7, 7)];
        Assert.Throws<InvalidOperationException>(() => new SeatSettlement(0, owes, [], 0, FlatEatsRules.Rules, players: 2));
        Assert.Equal(1L - 11, new SeatSettlement(0, owes.RemoveAt(1).Add(new(SettlementReason.EatPaid, 3, 6, 6)), [new(SettlementReason.EatReceived, 1, 1, 1)], 0, FlatEatsRules.Rules, 2).Net);
    }
}
