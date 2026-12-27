using Platform.Core.Ledger;
using static Games.Baccarat.Tests.Deals;

namespace Games.Baccarat.Tests;

/// <summary>Settling a round against the house, to the coin.</summary>
public sealed class RoundRulesTests
{
    private const int Player = (int)Gate.Player;
    private const int Banker = (int)Gate.Banker;
    private const int Tie = (int)Gate.Tie;
    private const int PlayerPair = (int)Gate.PlayerPair;
    private const int BankerPair = (int)Gate.BankerPair;

    /// <summary>Kim Tai's shoe and rates: every case here was written against them.</summary>
    private const int Decks = Deals.Decks;

    private static readonly Paytable Pays = Paytable.KimTai;

    private static PlacedBet Bet(long id, long player, int gate, long amount) => new(id, player, gate, amount);

    [Fact]
    public void A_player_win_pays_the_player_twice_and_the_banker_nothing()
    {
        var coup = Coup([9, 13], [3, 4]);
        var outcome = RoundRules.Settle([Bet(1, 7, Player, 10_000), Bet(2, 7, Banker, 10_000), Bet(3, 8, Tie, 1_000)], coup, Pays);

        Assert.Equal([20_000L, 0, 0], outcome.Bets.Select(b => b.Returned));
        Assert.Equal([Player], outcome.WinningGates);
        Assert.Equal(21_000, outcome.TotalStake);
        Assert.Equal(20_000, outcome.TotalReturned);
        Assert.Equal(1_000, outcome.HouseNet);
    }

    [Fact]
    public void A_banker_win_pays_1_95_times_the_stake()
    {
        var coup = Coup([2, 3, 13], [1, 2, 6]);
        var outcome = RoundRules.Settle([Bet(1, 7, Banker, 1_000), Bet(2, 7, Banker, 50_000_000), Bet(3, 8, Player, 3_000)], coup, Pays);

        Assert.Equal([1_950L, 97_500_000, 0], outcome.Bets.Select(b => b.Returned));
        Assert.Equal([Banker], outcome.WinningGates);
    }

    [Fact]
    public void A_tie_pays_the_tie_nine_times_and_gives_player_and_banker_their_stakes_back()
    {
        var coup = Coup([6, 1], [3, 4]);
        var outcome = RoundRules.Settle(
            [Bet(1, 7, Player, 10_000), Bet(2, 7, Banker, 20_000), Bet(3, 7, Tie, 5_000), Bet(4, 8, PlayerPair, 1_000)],
            coup, Pays);

        Assert.Equal([10_000L, 20_000, 45_000, 0], outcome.Bets.Select(b => b.Returned));
        // A tie lists only the tie: Player and Banker came back, they did not win.
        Assert.Equal([Tie], outcome.WinningGates);
        Assert.Equal([new PlayerOutcome(7, 35_000, 75_000), new PlayerOutcome(8, 1_000, 0)], outcome.Players);
    }

    [Fact]
    public void Each_pair_pays_twelve_times_whoever_wins()
    {
        var coup = new Coup([C(7, Suit.Heart), C(7, Suit.Spade), C(2)], [C(13, Suit.Club), C(13, Suit.Diamond), C(2)]);
        var outcome = RoundRules.Settle([Bet(1, 7, PlayerPair, 2_000), Bet(2, 7, BankerPair, 3_000), Bet(3, 7, Player, 1_000)], coup, Pays);

        Assert.Equal(Winner.Player, coup.Winner);
        Assert.Equal([24_000L, 36_000, 2_000], outcome.Bets.Select(b => b.Returned));
        Assert.Equal([Player, PlayerPair, BankerPair], outcome.WinningGates);
        Assert.Equal(-56_000, outcome.HouseNet);
    }

    [Fact]
    public void What_a_round_pays_depends_on_its_class_alone()
    {
        PlacedBet[] bets = [Bet(1, 7, Player, 4_000), Bet(2, 8, Banker, 6_000), Bet(3, 9, Tie, 1_000), Bet(4, 9, BankerPair, 1_000)];
        var a = RoundRules.Settle(bets, Coup([2, 3, 13], [1, 2, 6]), Pays);
        var b = RoundRules.Settle(bets, Coup([10, 13, 5], [1, 13, 8]), Pays);

        Assert.Equal(OutcomeClass.Of(Coup([2, 3, 13], [1, 2, 6])), OutcomeClass.Of(Coup([10, 13, 5], [1, 13, 8])));
        Assert.Equal(a.Bets, b.Bets);
        Assert.Equal(a.HouseNet, b.HouseNet);
    }

    [Fact]
    public void Every_round_balances_to_the_coin()
    {
        var random = new SeededSource(20261028);
        for (var round = 0; round < 2_000; round++)
        {
            var coup = Shoe.Deal(random, Decks);
            var bets = Enumerable.Range(1, 1 + random.NextBelow(30))
                .Select(id => Bet(id, 1 + random.NextBelow(5), 1 + random.NextBelow(Gates.Count), RoundRules.StakeUnit * (1 + random.NextBelow(10_000))))
                .ToList();
            var outcome = RoundRules.Settle(bets, coup, Pays);

            Assert.Equal(outcome.TotalStake, outcome.Bets.Sum(b => b.Amount));
            Assert.Equal(outcome.TotalReturned, outcome.Bets.Sum(b => b.Returned));
            Assert.Equal(outcome.TotalStake, outcome.Players.Sum(p => p.Stake));
            Assert.Equal(outcome.TotalReturned, outcome.Players.Sum(p => p.Returned));
            Assert.Equal(outcome.TotalStake, outcome.TotalReturned + outcome.HouseNet);
            Assert.All(outcome.Bets, b => Assert.Equal(b.Amount * Pays.ReturnOf(Gates.Of(b.GateId), OutcomeClass.Of(coup)), b.Returned * Paytable.Unit));
        }
    }

    [Fact]
    public void A_stake_that_is_not_whole_chips_is_refused_never_rounded()
    {
        var coup = Coup([2, 3, 13], [1, 2, 6]);
        // 1.95 × 1,010 is 1,969.5: a half coin with nowhere to go (CLAUDE.md rule 8).
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(1, 7, Banker, 1_010)], coup, Pays));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(1, 7, Player, 999)], coup, Pays));
    }

    [Fact]
    public void Bets_out_of_order_or_out_of_range_are_a_bug()
    {
        var coup = Coup([9, 13], [3, 4]);
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(2, 7, Player, 1_000), Bet(1, 7, Player, 1_000)], coup, Pays));
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(1, 7, Player, 0)], coup, Pays));
        Assert.Throws<ArgumentOutOfRangeException>(() => RoundRules.Settle([Bet(1, 7, 6, 1_000)], coup, Pays));
        // A winning pair 12 times a stake near the JavaScript-safe top would go past it.
        var pairs = new Coup([C(7, Suit.Heart), C(7, Suit.Spade), C(2)], [C(13, Suit.Club), C(13, Suit.Diamond), C(2)]);
        Assert.Throws<ArgumentException>(() => RoundRules.Settle([Bet(1, 7, PlayerPair, MoneyLimits.MaxAbsoluteAmount / 1_000 * 1_000)], pairs, Pays));
    }

    [Fact]
    public void The_most_a_gate_returns_is_its_listed_rate()
    {
        Assert.Equal(2_000, RoundRules.MostReturned(Player, 1_000, Pays));
        Assert.Equal(1_950, RoundRules.MostReturned(Banker, 1_000, Pays));
        Assert.Equal(9_000, RoundRules.MostReturned(Tie, 1_000, Pays));
        Assert.Equal(12_000, RoundRules.MostReturned(PlayerPair, 1_000, Pays));
        Assert.Equal(12_000, RoundRules.MostReturned(BankerPair, 1_000, Pays));
    }
}
