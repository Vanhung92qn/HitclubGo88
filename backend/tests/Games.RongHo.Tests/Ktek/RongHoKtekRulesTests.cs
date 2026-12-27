using Games.RongHo.Ktek;
using Platform.Core.Ledger;

namespace Games.RongHo.Tests.Ktek;

/// <summary>
/// Settling a round of the Ktek bundle: what each bet gets back, what each player gets back, and that the round balances —
/// the house keeps exactly what the players do not.
/// </summary>
public sealed class RongHoKtekRulesTests
{
    private static readonly Coup DragonWins = new(new Card(13, Suit.Hearts), new Card(3, Suit.Clubs));

    [Fact]
    public void A_round_balances_to_the_coin()
    {
        PlacedBet[] bets =
        [
            new(1, 10, (int)RongHoKtekGate.Dragon, 100_000),
            new(2, 10, (int)RongHoKtekGate.DragonRed, 50_000),
            new(3, 11, (int)RongHoKtekGate.Tiger, 70_000),
            new(4, 11, (int)RongHoKtekGate.TigerClub, 30_000),
            new(5, 12, (int)RongHoKtekGate.Tie, 10_000),
        ];

        var outcome = RongHoKtekRules.Settle(bets, DragonWins);

        Assert.Equal(260_000, outcome.TotalStake);
        Assert.Equal(200_000 + 97_500 + 0 + 117_000 + 0, outcome.TotalReturned);
        Assert.Equal(outcome.TotalStake - outcome.TotalReturned, outcome.HouseNet);
        Assert.Equal(outcome.Bets.Sum(bet => bet.Amount), outcome.TotalStake);
        Assert.Equal(outcome.Bets.Sum(bet => bet.Returned), outcome.TotalReturned);
        Assert.Equal(outcome.Players.Sum(player => player.Stake), outcome.TotalStake);
        Assert.Equal(outcome.Players.Sum(player => player.Returned), outcome.TotalReturned);

        Assert.Equal([10L, 11, 12], [.. outcome.Players.Select(player => player.PlayerId)]);
        Assert.Equal(297_500, outcome.Players[0].Returned);
        Assert.Equal(117_000, outcome.Players[1].Returned);
        Assert.Equal(0, outcome.Players[2].Returned);
        Assert.Equal(17_000, outcome.Players[1].Net);
    }

    /// <summary>A side gate stands on its own card whether that side wins or loses: the Tiger lost, its club still paid.</summary>
    [Fact]
    public void A_side_gate_pays_on_a_losing_side()
    {
        var outcome = RongHoKtekRules.Settle([new(1, 10, (int)RongHoKtekGate.TigerClub, 1_000)], DragonWins);
        Assert.Equal(3_900, outcome.Bets[0].Returned);
        Assert.Contains((int)RongHoKtekGate.TigerClub, outcome.WinningGates);
    }

    /// <summary>A rate with a fraction rounds DOWN, and the dropped coins stay with the house — none goes missing.</summary>
    [Fact]
    public void A_fractional_rate_rounds_down_and_the_house_keeps_the_coins()
    {
        var outcome = RongHoKtekRules.Settle([new(1, 10, (int)RongHoKtekGate.DragonRed, 1_001)], DragonWins);

        // 1,001 × 1.95 = 1,951.95
        Assert.Equal(1_951, outcome.Bets[0].Returned);
        Assert.Equal(1_001, outcome.TotalStake);
        Assert.Equal(1_951, outcome.TotalReturned);
        Assert.Equal(-950, outcome.HouseNet);
    }

    [Fact]
    public void A_tie_gives_half_of_a_main_stake_back_rounded_down()
    {
        var tie = new Coup(new Card(5, Suit.Spades), new Card(5, Suit.Hearts));
        var outcome = RongHoKtekRules.Settle(
            [new(1, 10, (int)RongHoKtekGate.Dragon, 1_001), new(2, 10, (int)RongHoKtekGate.Tiger, 2_000)], tie);
        Assert.Equal(500, outcome.Bets[0].Returned);
        Assert.Equal(1_000, outcome.Bets[1].Returned);
        Assert.Equal(1_500, outcome.TotalReturned);
    }

    [Fact]
    public void A_round_with_no_bet_settles_to_nothing()
    {
        var outcome = RongHoKtekRules.Settle([], DragonWins);
        Assert.Empty(outcome.Bets);
        Assert.Empty(outcome.Players);
        Assert.Equal(0, outcome.TotalStake);
        Assert.Equal(0, outcome.TotalReturned);
        Assert.Equal(RongHoKtekGates.Winning(DragonWins), outcome.WinningGates);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public void A_gate_the_version_does_not_have_is_refused(int gateId)
    {
        Assert.Throws<ArgumentException>(() => RongHoKtekRules.Settle([new(1, 10, gateId, 1_000)], DragonWins));
    }

    [Fact]
    public void Bets_out_of_order_or_out_of_range_are_refused()
    {
        Assert.Throws<ArgumentException>(() => RongHoKtekRules.Settle(
            [new(2, 10, (int)RongHoKtekGate.Dragon, 1_000), new(1, 10, (int)RongHoKtekGate.Tiger, 1_000)], DragonWins));
        Assert.Throws<ArgumentException>(() => RongHoKtekRules.Settle([new(1, 10, (int)RongHoKtekGate.Dragon, 0)], DragonWins));
        Assert.Throws<ArgumentException>(() => RongHoKtekRules.Settle(
            [new(1, 10, (int)RongHoKtekGate.Dragon, MoneyLimits.MaxAbsoluteAmount)], DragonWins));
    }

    /// <summary>Every gate limit the version ships with leaves even the tie gate's return inside the JavaScript-safe range.</summary>
    [Fact]
    public void Every_gate_limit_keeps_its_return_safe()
    {
        for (var gateId = 1; gateId <= RongHoKtekGates.Count; gateId++)
        {
            Assert.Equal(100_000_000, RongHoKtekVariant.Limits.Of(gateId));
            Assert.True(RongHoKtekRules.MostReturned(gateId, RongHoKtekVariant.Limits.Of(gateId)) <= MoneyLimits.MaxAbsoluteAmount);
        }

        Assert.Equal(RongHoKtekGates.Count, RongHoKtekVariant.Limits.Board.GateCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoKtekVariant.Limits.Of(20));
    }
}
