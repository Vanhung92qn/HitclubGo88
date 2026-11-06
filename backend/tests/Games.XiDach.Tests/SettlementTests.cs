using static Games.XiDach.Tests.Cards;

namespace Games.XiDach.Tests;

/// <summary>The round's money by the rules (docs/THIET-KE-XI-HOANG-GIA.md §6 M7): the paytable, the extra of a double loss, the pairs.</summary>
public sealed class SettlementTests
{
    private static readonly HandKey Ann = new(1, 0);
    private static readonly HandKey Bob = new(2, 0);

    [Theory]
    [InlineData(HandResult.WinDouble, 3000, 0)]
    [InlineData(HandResult.Win, 2000, 0)]
    [InlineData(HandResult.Tie, 1000, 0)]
    [InlineData(HandResult.Lose, 0, 0)]
    [InlineData(HandResult.LoseDouble, 0, 1000)]
    public void A_main_stake_brings_back_by_its_result_and_a_double_loss_asks_the_stake_again(HandResult result, long returned, long extra)
    {
        Assert.Equal(returned, Paytable.MainReturned(1000, result));
        Assert.Equal(extra, Paytable.MainExtra(1000, result));
    }

    [Fact]
    public void A_pair_brings_back_sixteen_times_its_stake()
    {
        Assert.Equal(16_000, Paytable.PairReturned(1000, true));
        Assert.Equal(0, Paytable.PairReturned(1000, false));
    }

    [Fact]
    public void A_round_pays_each_hand_against_the_dealer_cards_it_was_checked_against()
    {
        // The dealer: 9 + 6 = 15, checks Bob's three cards, draws 2 (17), then everything else at once.
        var dealer = H("9C", "6C", "2C");
        var settled = Settlement.Settle(
            dealer,
            [
                new HandBets(Ann, H("KB", "7B"), 3, 10_000, 0), // 17 against 17: a tie
                new HandBets(Bob, H("5B", "5R", "6B"), 2, 20_000, 0), // 16 against 15: a win, checked before the dealer drew
            ],
            [],
            []);

        Assert.Equal(HandResult.Tie, settled.Results[Ann]);
        Assert.Equal(HandResult.Win, settled.Results[Bob]);
        Assert.Equal(
            [new PlayerSettlement(1, 10_000, 10_000, 0), new PlayerSettlement(2, 20_000, 40_000, 0)],
            settled.Players);
        Assert.Equal(-20_000, settled.HouseNet);
    }

    [Fact]
    public void A_dealer_xi_bang_takes_every_other_hand_twice_and_pays_the_pairs()
    {
        var settled = Settlement.Settle(
            H("AC", "AH"),
            [
                new HandBets(Ann, H("KB", "KR"), 2, 10_000, 1_000), // loses twice; its own pair wins
                new HandBets(Bob, H("AB", "AR"), 2, 5_000, 0), // a Xì Bàng ties
            ],
            [new DealerPairBet(1, 2_000)],
            [new CrossBet(2, 1, 3_000)]);

        Assert.Equal(HandResult.LoseDouble, settled.Results[Ann]);
        Assert.Equal(HandResult.Tie, settled.Results[Bob]);
        Assert.True(settled.DealerPair);
        Assert.Equal(new PlayerSettlement(1, 13_000, 16_000 + 32_000, 10_000), settled.Players[0]);
        Assert.Equal(new PlayerSettlement(2, 8_000, 5_000 + 48_000, 0), settled.Players[1]);
        Assert.Equal(13_000 + 10_000 + 8_000 - 48_000 - 53_000, settled.HouseNet);
    }

    [Fact]
    public void A_solo_player_has_three_hands_and_the_dealer_pair_rides_on_the_middle_one()
    {
        // The dealer: a pair of kings, 20. Middle 19 loses; left a Xì Dách wins; right 6 + 6 + 9 = 21 wins, its own pair too.
        var settled = Settlement.Settle(
            H("KC", "KH"),
            [
                new HandBets(new HandKey(7, 0), H("KB", "9B"), 2, 1_000, 0),
                new HandBets(new HandKey(7, 1), H("AB", "MR"), 2, 1_000, 0),
                new HandBets(new HandKey(7, 2), H("6B", "6R", "9R"), 2, 1_000, 1_000),
            ],
            [new DealerPairBet(7, 1_000)],
            []);

        Assert.Equal(HandResult.Lose, settled.Results[new HandKey(7, 0)]);
        Assert.Equal(HandResult.Win, settled.Results[new HandKey(7, 1)]);
        Assert.Equal(HandResult.Win, settled.Results[new HandKey(7, 2)]);
        Assert.Equal([new PlayerSettlement(7, 5_000, 4_000 + 16_000 + 16_000, 0)], settled.Players);
    }

    [Fact]
    public void A_settlement_refuses_cards_and_bets_the_rules_cannot_have_made()
    {
        // A card twice.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KC", "9B"), 2, 1_000, 0)], [], []));

        // A natural fixed after the deal; a check against more cards than the dealer holds; a dealer natural that drew.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C", "2C"), [new HandBets(Ann, H("AB", "KB"), 3, 1_000, 0)], [], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KB", "9B"), 3, 1_000, 0)], [], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("AC", "KC", "2C"), [new HandBets(Ann, H("KB", "9B"), 2, 1_000, 0)], [], []));

        // A hand twice; a main stake of nothing; a dealer pair or a cross bet on no hand 0; a cross bet on oneself.
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KB", "9B"), 2, 1_000, 0), new HandBets(Ann, H("KR", "9R"), 2, 1_000, 0)], [], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KB", "9B"), 2, 0, 0)], [], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KB", "9B"), 2, 1_000, 0)], [new DealerPairBet(2, 1_000)], []));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KB", "9B"), 2, 1_000, 0)], [], [new CrossBet(1, 3, 1_000)]));
        Assert.Throws<ArgumentException>(() => Settlement.Settle(H("KC", "7C"), [new HandBets(Ann, H("KB", "9B"), 2, 1_000, 0)], [], [new CrossBet(1, 1, 1_000)]));
    }
}
