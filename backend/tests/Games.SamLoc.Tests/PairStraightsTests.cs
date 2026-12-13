using System.Collections.Immutable;
using Games.SamLoc.FoursOnly;
using Games.SamLoc.PairStraights;
using static Games.SamLoc.Tests.TestCards;
using static Games.SamLoc.Tests.TestRounds;

namespace Games.SamLoc.Tests;

/// <summary>
/// The gen-B clients' Sâm (<see cref="PairStraightsRules"/>): its shapes and table of plays where the client reads them, and its
/// money as the owner answered A6–A10 and A24 (docs/cong/SO-LUAT-NHOM-A.md §12.5) — each answer a round or an outcome settled.
/// </summary>
public sealed class PairStraightsTests
{
    private static readonly PairStraightsRules Rules = PairStraightsRules.Rules;

    [Theory]
    [InlineData("3s 3c 4d 4h 5s 5d", CombinationKind.ThreePairStraight, 3)]
    [InlineData("Ks Kc As Ad 2s 2h", CombinationKind.ThreePairStraight, 13)]
    [InlineData("Qs Qc Ks Kd As Ah 2c 2d", CombinationKind.FourPairStraight, 12)]
    [InlineData("8s 8c 9d 9h 10s 10d Jc Jh", CombinationKind.FourPairStraight, 8)]
    [InlineData("As", CombinationKind.SingleCard, 14)]
    [InlineData("As 2c 3d", CombinationKind.Straight, 1)]
    [InlineData("7s 7c 7d 7h", CombinationKind.FourOfAKind, 7)]
    public void A_shape_of_the_variant(string cards, CombinationKind kind, int low)
    {
        var play = Rules.Classify(Cards(cards));
        Assert.NotNull(play);
        Assert.Equal(kind, play.Kind);
        Assert.Equal(low, play.LowValue);
    }

    [Theory]
    [InlineData("As Ac 2s 2c 3d 3h")] // no pair-straight goes round from the two to the three (answer A10)
    [InlineData("3s 3c 4d 4h 5s 6d")]
    [InlineData("3s 3c 3d 4h 4s 5d")]
    [InlineData("3s 3c 4d 4h 6s 6d")]
    [InlineData("3s 3c 4d 4h 5s 5d 6s 6c 7d 7h")] // five pairs in a row: no shape of the client
    [InlineData("5s 5c 5d 5h 6s 6c 6d 6h")] // two fours of a kind: no shape of the client (RecommendCardsHelper.ts:63-65)
    public void Not_a_shape_of_the_variant(string cards) => Assert.Null(Rules.Classify(Cards(cards)));

    [Fact]
    public void Sunwins_family_reads_no_pair_straight() => Assert.Null(FoursOnlyRules.Rules.Classify(Cards("3s 3c 4d 4h 5s 5d")));

    [Theory]
    [InlineData("4s", "3c", true)]
    [InlineData("2s", "Ac", true)]
    [InlineData("3s 3c 3d 3h", "2c", true)] // a four chops a single two
    [InlineData("3s 3c 4d 4h 5s 5d", "2c", false)] // pairs in a row do not
    [InlineData("3s 3c 3d 3h", "2c 2d", false)] // nothing beats a pair of twos
    [InlineData("3s 3c 4d 4h 5s 5d 6s 6c", "2c 2d", false)]
    [InlineData("4s 4c 4d 4h", "3c 3s 3d 3h", true)] // a higher four
    [InlineData("3s 3c 4d 4h 5s 5d 6s 6c", "Ks Kc Kd Kh", true)] // ANY four pairs in a row chop a four (RecommendCardsHelper.ts:57-62)
    [InlineData("3s 3c 4d 4h 5s 5d", "7s 7c 7d 7h", false)]
    [InlineData("4s 4c 5d 5h 6s 6d", "3s 3c 4d 4h 5c 5h", true)]
    [InlineData("3s 3c 3d 3h", "Js Jc Qd Qh Ks Kd", true)] // any four chops three pairs in a row
    [InlineData("3s 3c 4d 4h 5s 5d 6s 6c", "Js Jc Qd Qh Ks Kd", true)]
    [InlineData("Ks Kc As Ad 2s 2h", "3s 3c 4d 4h 5c 5h", false)] // three pairs with twos on top beat nothing (GetCardsHeigherHelper.ts:169)
    [InlineData("Qs Qc Ks Kd As Ah 2c 2d", "8s 8c 9d 9h 10s 10d Jc Jh", true)] // four pairs with twos beat as any (:192-219)
    [InlineData("8s 8c 9d 9h 10s 10d Jc Jh", "9s 9c 10c 10h Js Jd Qc Qh", false)]
    [InlineData("4s 5c 6d", "3s 4c 5d 6h", false)]
    [InlineData("2s 3c 4d", "As 2c 3d", true)]
    public void What_beats_what(string play, string onTable, bool beats) =>
        Assert.Equal(beats, Rules.Beats(Rules.Classify(Cards(play))!, Rules.Classify(Cards(onTable))!));

    // Four pairs in a row the client never lets a player pick on three pairs in a row (go88-recommend corpus; SO-LUAT §12): the
    // two highest, from Q, on three pairs from below Q; and those from the table's own lowest rank, below Q.
    [Theory]
    [InlineData("Qs Qc Ks Kc As Ac 2s 2c", "3d 3h 4d 4h 5d 5h", MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs)]
    [InlineData("Qs Qc Ks Kc As Ac 2s 2c", "Jd Jh Qd Qh Kd Kh", MoveRefusal.FourPairStraightWithTwosOnLowerThreePairs)]
    [InlineData("Qs Qc Ks Kc As Ac 2s 2c", "Qd Qh Kd Kh Ad Ah", null)]
    [InlineData("Qs Qc Ks Kc As Ac 2s 2c", "Kd Kh Ad Ah 2d 2h", null)]
    [InlineData("10s 10c Js Jc Qs Qc Ks Kc", "10d 10h Jd Jh Qd Qh", MoveRefusal.FourPairStraightFromTheTablesLowestPair)]
    [InlineData("Js Jc Qs Qc Ks Kc As Ac", "Jd Jh Qd Qh Kd Kh", MoveRefusal.FourPairStraightFromTheTablesLowestPair)]
    [InlineData("3s 3c 4s 4c 5s 5c 6s 6c", "3d 3h 4d 4h 5d 5h", MoveRefusal.FourPairStraightFromTheTablesLowestPair)]
    [InlineData("9s 9c 10s 10c Js Jc Qs Qc", "10d 10h Jd Jh Qd Qh", null)]
    [InlineData("Js Jc Qs Qc Ks Kc As Ac", "10d 10h Jd Jh Qd Qh", null)]
    public void Four_pairs_in_a_row_on_three_pairs_in_a_row(string play, string onTable, MoveRefusal? refusal) =>
        Assert.Equal(refusal, Round.CheckPlay(Rules, Rules.Classify(Cards(onTable)), Cards(play)));

    [Fact]
    public void Four_pairs_in_a_row_hidden_by_the_client_are_refused_by_name_in_a_round()
    {
        var state = Playing(DealWith(0, "10d 10h Jd Jh Qd Qh", "10s 10c Js Jc Qs Qc Ks Kc"), Rules).After((0, "10d 10h Jd Jh Qd Qh"));
        Assert.Equal(MoveRefusal.FourPairStraightFromTheTablesLowestPair, state.Move(1, "10s 10c Js Jc Qs Qc Ks Kc").Refusal);
        Assert.True(state.Move(1, "Js Jc Qs Qc Ks Kc").Accepted);
    }

    [Fact]
    public void Three_pairs_with_twos_on_top_are_refused_by_name_on_lower_three_pairs_and_lead()
    {
        var state = Playing(DealWith(0, "3s 3c 4d 4h 5c 5h", "Ks Kc As Ad 2s 2h"), Rules).After((0, "3s 3c 4d 4h 5c 5h"));
        Assert.Equal(MoveRefusal.ThreePairStraightWithTwos, state.Move(1, "Ks Kc As Ad 2s 2h").Refusal);

        var leads = Playing(DealWith(1, "3s 3c 4d 4h 5c 5h", "Ks Kc As Ad 2s 2h"), Rules);
        Assert.True(leads.Move(1, "Ks Kc As Ad 2s 2h").Accepted);
    }

    [Theory]
    [InlineData("2s", 10)]
    [InlineData("7s 7c 7d 7h", 10)]
    [InlineData("3s 3c 4d 4h 5s 5d", 0)]
    [InlineData("3s 3c 4d 4h 5s 5d 6s 6c", 0)]
    [InlineData("2s 2c", null)]
    [InlineData("As", null)]
    public void What_a_play_chopped_costs(string play, int? cards) => Assert.Equal(cards, Rules.ChopPriceInCards(Combo(play)));

    [Fact]
    public void A6_a_loser_pays_ten_for_a_two_in_place_of_the_card()
    {
        // Nine cards left with one two, at 100: (8 + 10) × 100 = 1,800 — the old capture of Go88 (§12.2).
        var seat = Loser("3s 4c 6d 8h 10s Jc Qd Kh 2s", stake: 100);
        Assert.Equal([new SettlementLine(SettlementReason.CardsLeft, 9, 9, 900), new SettlementLine(SettlementReason.HeldTwo, 1, 9, 900)], seat.Owes);
        Assert.Equal(-1_800, seat.Net);
    }

    [Fact]
    public void A7_a_loser_pays_ten_for_a_four_of_a_kind_in_place_of_its_four_cards()
    {
        var seat = Loser("3s 3c 3d 3h 6d 8h 10s Jc Qd", stake: 100);
        Assert.Equal([new SettlementLine(SettlementReason.CardsLeft, 9, 9, 900), new SettlementLine(SettlementReason.HeldFour, 1, 6, 600)], seat.Owes);
        Assert.Equal(15, seat.OwedInCards);
    }

    [Fact]
    public void A24_a_loser_that_never_played_pays_fifteen_and_ten_for_each_two_and_each_four()
    {
        var seat = Loser("3s 3c 3d 3h 6d 8h 10s Jc Qd 2s", stake: 100);
        Assert.Equal(
            [
                new SettlementLine(SettlementReason.NeverPlayed, 1, 15, 1_500),
                new SettlementLine(SettlementReason.HeldTwo, 1, 10, 1_000),
                new SettlementLine(SettlementReason.HeldFour, 1, 10, 1_000),
            ],
            seat.Owes);
        Assert.Equal(35, seat.OwedInCards);
    }

    [Fact]
    public void A8_a_chain_of_chops_is_paid_to_its_last_chopper()
    {
        // §12.5, at 1,000: A plays the two of hearts, B chops it with a four of a kind, C chops B with four pairs in a row. A pays
        // C 10,000 for its two, B pays C 10,000 for its four; B receives nothing from A. C goes out later.
        var deal = DealOf(
            0,
            "2h 3s 5c 6d 7h 9d Jh Qs Kd Ah",
            "4s 4c 4d 4h 3c 5d 6h 7c 9h Ks",
            "8s 8c 9s 9c 10s 10c Js Jc 3d Qh");
        var state = Playing(deal, Rules).After(
            (0, "2h"), (1, "4s 4c 4d 4h"), (2, "8s 8c 9s 9c 10s 10c Js Jc"), (0, Pass), (1, Pass),
            (2, "3d"), (0, "5c"), (1, "6h"), (2, "Qh"));

        var outcome = state.Outcome!;
        Assert.Equal(RoundEnding.WentOut, outcome.Ending);
        Assert.Equal([new Chop(1, 0, Combo("2h"), 10), new Chop(2, 1, Combo("4s 4c 4d 4h"), 10) { ChopsAChop = true }], outcome.Chops);
        var settled = Settlement.Settle(outcome, 1_000, PairStraightsRules.DefaultRakeBasisPoints);
        Assert.Equal(new SettlementLine(SettlementReason.ChopPaid, 1, 10, 10_000), settled.Seats[0].Owes.Single(line => line.Reason == SettlementReason.ChopPaid));
        Assert.Equal(new SettlementLine(SettlementReason.ChopPaid, 1, 10, 10_000), settled.Seats[1].Owes.Single(line => line.Reason == SettlementReason.ChopPaid));
        Assert.DoesNotContain(settled.Seats[1].Receives, line => line.Reason == SettlementReason.ChopReceived);
        Assert.Equal(new SettlementLine(SettlementReason.ChopReceived, 2, 20, 20_000), settled.Seats[2].Receives.Single(line => line.Reason == SettlementReason.ChopReceived));
    }

    [Fact]
    public void A_seat_that_chops_back_the_seat_that_chopped_it_owes_its_own_chop_to_nobody()
    {
        // A's two is chopped by B's four; A chops the four with four pairs in a row and ends the chain: A would owe itself.
        var deal = DealOf(
            0,
            "2h 8s 8c 9s 9c 10s 10c Js Jc 3s",
            "4s 4c 4d 4h 3c 5d 6h 7c 9h Ks",
            "3d 5c 6d 7h 9d Jh Qs Kd Ah Qh");
        var state = Playing(deal, Rules).After((0, "2h"), (1, "4s 4c 4d 4h"), (2, Pass), (0, "8s 8c 9s 9c 10s 10c Js Jc"), (1, Pass), (0, "3s"));

        var settled = Settlement.Settle(state.Outcome!, 1_000, PairStraightsRules.DefaultRakeBasisPoints);
        Assert.DoesNotContain(settled.Seats[0].Owes, line => line.Reason == SettlementReason.ChopPaid);
        Assert.Equal(new SettlementLine(SettlementReason.ChopReceived, 1, 10, 10_000), settled.Seats[0].Receives.Single(line => line.Reason == SettlementReason.ChopReceived));
        Assert.Equal(new SettlementLine(SettlementReason.ChopPaid, 1, 10, 10_000), settled.Seats[1].Owes.Single(line => line.Reason == SettlementReason.ChopPaid));
    }

    [Fact]
    public void Pairs_in_a_row_chopped_cost_nothing_and_make_no_line()
    {
        // A four of a kind on three pairs in a row chops them, for nothing: the chop is kept, it moves no money.
        var deal = DealOf(
            0,
            "3s 3c 4s 4c 5s 5c 7s Kh As 2c",
            "9s 9c 9d 9h 6d 7d 8d 10h Jh Qh",
            "3d 4d 5d 6s 8s 10s Js Qs Kd Ad");
        var state = Playing(deal, Rules).After(
            (0, "3s 3c 4s 4c 5s 5c"), (1, "9s 9c 9d 9h"), (2, Pass), (0, Pass),
            (1, "6d 7d 8d"), (2, Pass), (0, Pass), (1, "10h Jh Qh"));

        var outcome = state.Outcome!;
        Assert.Equal([new Chop(1, 0, Combo("3s 3c 4s 4c 5s 5c"), 0)], outcome.Chops);
        var settled = Settlement.Settle(outcome, 1_000, PairStraightsRules.DefaultRakeBasisPoints);
        Assert.All(settled.Seats, seat => Assert.DoesNotContain([.. seat.Owes, .. seat.Receives], line => line.Reason is SettlementReason.ChopPaid or SettlementReason.ChopReceived));
    }

    [Fact]
    public void A9_the_gatekeeper_pays_fifteen_for_every_loser_as_Sunwins_S7()
    {
        // X (seat 1) leads its last but one card; its gatekeeper (seat 0) passes on it holding a higher card; X goes out.
        var deal = DealOf(
            1,
            "3s 5s 5c 7s 9h Jh Qd Ks Ah 2c",
            "6c 7d 8h 9s 10c Jd Qh Kc 3h 4d",
            "3c 4s 6d 8s 10d Js Qs Kh Ad 2d");
        var state = Playing(deal, Rules).After(
            (1, "6c 7d 8h 9s 10c Jd Qh Kc"), (2, Pass), (0, Pass),
            (1, "4d"), (2, Pass), (0, Pass),
            (1, "3h"));

        var outcome = state.Outcome!;
        Assert.Equal(RoundEnding.GatekeeperPays, outcome.Ending);
        var settled = Settlement.Settle(outcome, 1_000, PairStraightsRules.DefaultRakeBasisPoints);
        Assert.Equal([new SettlementLine(SettlementReason.GatekeeperPays, 2, 30, 30_000)], settled.Seats[0].Owes);
        Assert.Empty(settled.Seats[2].Owes);
    }

    // Seat 0 went out on the king of hearts; seat 1 is the loser asked about, seat 2 holds one card.
    // The rules' own reading: the family's Combination.Classify knows no pairs in a row.
    private static Combination Combo(string text) =>
        Rules.Classify(Cards(text)) ?? throw new Xunit.Sdk.XunitException($"'{text}' is not a combination of the PairStraights rules.");

    private static SeatSettlement Loser(string hand, long stake)
    {
        ImmutableArray<SeatHand> hands = [new SeatHand(0, CardSet.Empty), new SeatHand(1, Cards(hand)), new SeatHand(2, Cards("9c"))];
        var outcome = new RoundOutcome(RoundEnding.WentOut, 0, Combo("Kh"), null, null, null, hands, Rules);
        return Settlement.Settle(outcome, stake, PairStraightsRules.DefaultRakeBasisPoints).Seats[1];
    }
}
