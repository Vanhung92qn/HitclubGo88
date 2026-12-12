using Games.TienLen.HeavyBombs;
using Games.TienLen.StakeMultiples;
using Platform.Core.Ledger;
using static Games.TienLen.Tests.CardCountWalk;
using static Games.TienLen.Tests.TestCards;
using static Games.TienLen.Tests.TestRounds;

namespace Games.TienLen.Tests;

/// <summary>
/// The most a player can lose in one round of StakeMultiples (Hitclub/Go88 Miền Nam) — what the server holds at the deal:
/// <see cref="StakeMultiplesRules.MaximumBillInUnits"/>, 32 half stakes, and the same at two, three and four players.
/// <para>
/// The argument, by what a seat can owe (<see cref="PlaceSettlement"/>), where T is the most thối a hand of thirteen can
/// cost, and what a hand still holds and what was chopped out of it never cost more than the hand did (both on the walk):
/// <list type="bullet">
/// <item>a seat knocked out ("cóng") never played, so it was never chopped: 4, 4 more on the 3♠, and the thối of its
///   thirteen cards — 8 + T;</item>
/// <item>last place that played: 2, 2 more on the 3♠, its thối and its chop debts — 4 + T at most;</item>
/// <item>third place at four: 2 and its chop debts; any other seat: its chop debts — T at most, and 2 more;</item>
/// <item>a loser of an instant win: 4 and the thối of its thirteen cards, never chopped — 4 + T.</item>
/// </list>
/// So 8 + T, and T is 24 (the four twos — two red, two black, a four of a kind — and two more fours of a kind). The walk
/// prices thối by the card-count algorithm, so it runs on a TWIN of the place prices: a card-count table with the same
/// twos and bombs (<see cref="ThoiTwin"/>); what it finds about thối and chops does not depend on anything else.
/// </para>
/// </summary>
public sealed class StakeMultiplesMaximumLossTests
{
    private const long Stake = 1_000;

    /// <summary>T: no hand's twos and bombs cost more, in half stakes.</summary>
    private const int MostThoiOfAHand = 24;

    /// <summary>
    /// The place prices' twos and bombs as a card-count table, for the walk: the twos and the bombs in half stakes, as
    /// <see cref="StakeMultiplesRules.Prices"/> has them; the rest is the walk's own business (its bills are not places').
    /// </summary>
    internal static readonly CardCountPrices ThoiTwin = new(
        StakeMultiplesRules.UnitsPerHeldRedTwo,
        StakeMultiplesRules.UnitsPerHeldBlackTwo,
        StakeMultiplesRules.UnitsPerHeldThreePairStraight,
        StakeMultiplesRules.UnitsPerHeldFourOfAKind,
        StakeMultiplesRules.UnitsPerHeldFourPairStraight,
        neverPlayed: 26,
        instantWin: 26,
        maximumBillInCards: 1_000);

    private static readonly CardCountWalk Walk =
        new(new TienLenRules(StakeMultiplesRules.Rules.InstantWins, ThoiTwin, ChainedChopPayee.LastChopper), HeavyBombsMaximumLossTests.IsAnInstantWinByItsRanks);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_most_a_player_can_lose_is_16_stakes_whatever_the_number_of_players(int players)
    {
        Assert.Equal(32, StakeMultiplesRules.MaximumBillInUnits);
        Assert.Equal(16_000, StakeMultiplesRules.Rules.MaximumLoss(1_000, players));
        Assert.Equal(32, StakeMultiplesRules.Prices.MaximumLoss(2, players));
    }

    /// <summary>
    /// The twin prices what the place prices price, the same: every two and bomb, held or chopped
    /// (<see cref="CardCountWalk.AssertEverythingChoppableCostsItsShape"/> on the twin).
    /// </summary>
    [Fact]
    public void The_walks_twin_prices_thoi_and_chops_as_the_places_do()
    {
        Assert.Equal(
            (StakeMultiplesRules.Prices.RedTwo, StakeMultiplesRules.Prices.BlackTwo, StakeMultiplesRules.Prices.ThreePairStraight, StakeMultiplesRules.Prices.FourOfAKind, StakeMultiplesRules.Prices.FourPairStraight),
            (ThoiTwin.RedTwo, ThoiTwin.BlackTwo, ThoiTwin.ThreePairStraight, ThoiTwin.FourOfAKind, ThoiTwin.FourPairStraight));
        Walk.AssertEverythingChoppableCostsItsShape();
    }

    /// <summary>
    /// THE inequality, on the walk at the place prices: (A) thối(what is left of H) + Σ price(chopped out of H) ≤ thối(H)
    /// for every family of things chopped out of every shape H; (M) one card fewer never costs more; and thối(H) ≤ 24 =
    /// T, reached by the four twos and two more fours of a kind. So <see cref="StakeMultiplesRules.MaximumBillInUnits"/> =
    /// 4 + 4 + T.
    /// </summary>
    [Fact]
    public void What_is_left_of_a_hand_and_what_was_chopped_out_of_it_never_cost_more_than_24_half_stakes()
    {
        var chops = Walk.EveryShapeBilled.Chops;

        Assert.Null(chops.Counterexample);
        Assert.Equal(FamiliesInEveryShape, chops.Families);
        Assert.Equal(CardsTakenOutOfEveryShape, chops.Removals);

        Assert.Equal(MostThoiOfAHand, chops.MostPenalties);
        Assert.Equal(4, chops.CostliestToHold.CountOfRank(Card.TwoRank));
        Assert.Equal(new HeldBombs(ThreePairStraights: 0, FoursOfAKind: 3, FourPairStraights: 0), StakeMultiplesRules.Prices.CostliestBombs(chops.CostliestToHold));
        Assert.Equal(StakeMultiplesRules.NeverPlayedUnits + StakeMultiplesRules.NeverPlayedUnits + MostThoiOfAHand, StakeMultiplesRules.MaximumBillInUnits);
    }

    /// <summary>
    /// The maximum is reached, with no instant win in force: seat 1 holds the four twos, four kings and four aces and never
    /// plays; seat 0 goes out on the 3♠ alone. Seat 1 is knocked out and pays 4 + 4 + 24. Under
    /// <see cref="StakeMultiplesRules.Rules"/> the same deal is won at the deal.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_round_played_from_a_deal_bills_a_seat_knocked_out_exactly_the_maximum(int players)
    {
        string[] named = ["3s 4d 5s 6d 7s 8d 9s 10d Js Qd 4s 6s 8s", "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9d", string.Empty, string.Empty];
        var deal = DealWith(firstSeat: 0, named[..players]);
        var state = Round.Start(deal, StakeMultiplesTests.PlacesAlone).State;
        while (!state.IsFinished)
        {
            var seat = state.TurnSeat!.Value;
            var result = seat == 0 ? Round.Apply(state, seat, Move.Play(CardSet.Of(state.HandOf(seat).Highest))) : Round.Pass(state, seat);
            Assert.True(result.Accepted, $"seat {seat}: {result.Refusal}");
            state = result.State;
        }

        var outcome = state.Outcome!;
        Assert.True(outcome.WinnerSeat == 0 && outcome.ThreeOfSpadesFinish);
        Assert.Equal(players - 1, outcome.NeverPlayed.Length);

        var settlement = TienLenSettlement.Settle(outcome, Stake, StakeMultiplesRules.DefaultRakeBasisPoints, StakeMultiplesRules.Rules.MaximumLoss(Stake, players));
        var seat1 = settlement.Seats.Single(s => s.Seat == 1);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.NeverPlayed, 1, 4, 2_000),
                new SettlementLine(SettlementReason.ThreeOfSpadesFinish, 1, 4, 2_000),
                new SettlementLine(SettlementReason.HeldRedTwo, 2, 4, 2_000),
                new SettlementLine(SettlementReason.HeldBlackTwo, 2, 2, 1_000),
                new SettlementLine(SettlementReason.HeldFourOfAKind, 3, 18, 9_000),
            ],
            seat1.Owes);
        Assert.Equal(StakeMultiplesRules.MaximumBillInUnits, seat1.OwedInUnits);
        Assert.Equal(-StakeMultiplesRules.Rules.MaximumLoss(Stake, players), seat1.Net);

        Assert.True(Round.Start(deal, StakeMultiplesRules.Rules).State.IsFinished);
    }

    /// <summary>
    /// A fact for the owner, not a second maximum: with the eleven instant wins in force a round that is played bills a
    /// seat 8 + T' at most, T' = 11 the most thối of a hand that is no instant win — a red two, three pair-straights and a
    /// four of a kind: five pairs, one short of "6 đôi" — and a round bills it (19). The costliest bill is then a loser's of
    /// an instant win, which may hold anything: 4 + 24 = 28 half stakes — seat 1 holds the four twos, four kings and four
    /// aces (an instant win itself), and seat 0's three pair-straights with the 3♠ rank higher. The hold stays 32: it does
    /// not rest on the list.
    /// </summary>
    [Fact]
    public void With_the_eleven_instant_wins_in_force_the_costliest_bill_is_14_stakes()
    {
        // The walk's bill of a hand of thirteen after the 3♠ is twice its NeverPlayed and the hand's thối.
        var mostThoiWithoutAnInstantWin = Walk.EveryShapeBilled.MostWithoutAnInstantWin - ThoiTwin.NeverPlayed - ThoiTwin.NeverPlayed;
        Assert.Equal(11, mostThoiWithoutAnInstantWin);

        const string Example = "2h 5c 5h 6c 6h 7c 7h Ks Kc Kd Kh 9c Ad";
        Assert.Null(InstantWins.Find(Cards(Example), StakeMultiplesRules.Rules.InstantWins));
        var played = Round.Start(DealOf(firstSeat: 0, "3s 4d 5s 6d 7s 8d 9s 10d Js Qd 4s 6s 8s", Example), StakeMultiplesRules.Rules).State;
        while (!played.IsFinished)
        {
            var seat = played.TurnSeat!.Value;
            played = (seat == 0 ? Round.Apply(played, seat, Move.Play(CardSet.Of(played.HandOf(seat).Highest))) : Round.Pass(played, seat)).State;
        }

        var knockedOut = PlaceSettlement.Settle(played.Outcome!, Stake, 0).Seats[1];
        Assert.Equal(StakeMultiplesRules.NeverPlayedUnits + StakeMultiplesRules.NeverPlayedUnits + mostThoiWithoutAnInstantWin, knockedOut.OwedInUnits);

        var start = Round.Start(
            DealOf(firstSeat: 0, "3s 3c 4s 4c 5s 5c 6d 7h 8d 9h 10d Jh Qd", "2s 2c 2d 2h Ks Kc Kd Kh As Ac Ad Ah 9c"),
            StakeMultiplesRules.Rules);
        var outcome = Assert.IsType<RoundFinished>(Assert.Single(start.Events)).Outcome;
        Assert.Equal(0, outcome.WinnerSeat);
        Assert.Equal(InstantWinKind.ThreePairStraightWithThreeOfSpades, outcome.InstantWin);

        var loser = TienLenSettlement.Settle(outcome, Stake, StakeMultiplesRules.DefaultRakeBasisPoints, StakeMultiplesRules.Rules.MaximumLoss(Stake, 2)).Seats[1];
        Assert.Equal(28, loser.OwedInUnits);
        Assert.True(loser.OwedInUnits < StakeMultiplesRules.MaximumBillInUnits);
    }

    [Fact]
    public void The_stake_must_be_even_and_leave_every_bill_of_the_table_javascript_safe()
    {
        // stake × 32 / 2 × 3 ≤ 2^53 − 1 at four players: the stake is at most (2^53 − 1) / 48, and even.
        const long LargestForFour = MoneyLimits.MaxAbsoluteAmount / 48 / 2 * 2;
        Assert.Equal(16 * LargestForFour, StakeMultiplesRules.Rules.MaximumLoss(LargestForFour, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => StakeMultiplesRules.Rules.MaximumLoss(LargestForFour + 2, 4));
        Assert.Equal(16 * (LargestForFour + 2), StakeMultiplesRules.Rules.MaximumLoss(LargestForFour + 2, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => StakeMultiplesRules.Rules.MaximumLoss(LargestForFour + 1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => StakeMultiplesRules.Rules.MaximumLoss(0, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => StakeMultiplesRules.Rules.MaximumLoss(1_000, 5));

        // The settlement asks the same of the stake: a two-seat round too large for JavaScript is refused before anything
        // is billed, and so is an odd stake.
        const long LargestForTwo = MoneyLimits.MaxAbsoluteAmount / 16 / 2 * 2;
        var outcome = Round.Start(DealOf(firstSeat: 0, StakeMultiplesTests.Suit('s'), StakeMultiplesTests.Suit('c')), StakeMultiplesTests.PlacesAlone).State
            .After((0, "3s"), (1, "3c"), (0, "2s"), (1, Pass), (0, StakeMultiplesTests.Straight('s'))).Outcome!;
        Assert.Throws<ArgumentOutOfRangeException>(() => PlaceSettlement.Settle(outcome, LargestForTwo + 2, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlaceSettlement.Settle(outcome, LargestForTwo - 1, 0));
        Assert.Equal(-3 * (LargestForTwo / 2), PlaceSettlement.Settle(outcome, LargestForTwo, 0).Seats[1].Net);
    }
}
