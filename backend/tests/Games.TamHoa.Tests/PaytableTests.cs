using System.Numerics;
using Platform.Core.Ledger;

namespace Games.TamHoa.Tests;

/// <summary>
/// The odds the lead chose (2.94, 2026-12-17; docs/cong/go88/HOP-DONG-TAM-HOA.md §2), pinned to the fraction over every result and every
/// gate — not sampled, so a changed constant moves it.
/// </summary>
public sealed class PaytableTests
{
    [Fact]
    public void A_bet_returns_exactly_49_in_50_over_every_result_and_every_gate()
    {
        // Three results, each equally likely; one step on each gate.
        long returned = 0;
        long staked = 0;
        foreach (var result in Wheel.All)
        {
            foreach (var gate in Wheel.All)
            {
                returned += Paytable.ReturnOf(gate, BetAdmission.Step, result);
                staked += BetAdmission.Step;
            }
        }

        Assert.Equal(9, staked / BetAdmission.Step);
        AssertFraction(returned, staked, 49, 50);
    }

    [Theory]
    [InlineData(1, 1, 1_000, 2_940)]
    [InlineData(2, 2, 10_000, 29_400)]
    [InlineData(3, 3, 100_000_000, 294_000_000)]
    [InlineData(1, 2, 100_000_000, 0)]
    [InlineData(3, 1, 5_000, 0)]
    public void The_winning_gate_pays_2_94_times_the_stake_and_the_others_nothing(int gate, int result, long amount, long expected)
    {
        Assert.Equal(expected, Paytable.ReturnOf(gate, amount, result));
        Assert.Equal(gate == result ? 294 : 0, Paytable.OddsPercentOf(gate, result));
    }

    [Fact]
    public void Every_stake_a_player_can_hold_on_a_gate_comes_back_whole()
    {
        // Every multiple of the step up to the limit: amount × 294 / 100 has no remainder, so no coin is rounded away (CLAUDE.md rule 8).
        for (var amount = BetAdmission.Step; amount <= BetAdmission.MostPerGate; amount += BetAdmission.Step)
        {
            Assert.Equal(0, amount * Paytable.WinPercent % 100);
        }
    }

    [Fact]
    public void A_stake_that_is_not_a_whole_number_of_steps_is_refused_rather_than_rounded()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(1, 1_050, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(1, 1_001, 2));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(4, 1)]
    [InlineData(1, 0)]
    [InlineData(1, 4)]
    public void A_gate_or_a_result_out_of_1_to_3_is_refused(int gate, int result)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(gate, 1_000, result));
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.OddsPercentOf(gate, result));
    }

    [Fact]
    public void The_most_a_player_gets_back_in_a_round_stays_safe_for_JavaScript()
    {
        // One gate wins: 100,000,000 × 294 / 100 (CLAUDE.md rule 13).
        Assert.Equal(294_000_000, RoundRules.MostReturnedInARound);
        Assert.True(RoundRules.MostReturnedInARound <= MoneyLimits.MaxAbsoluteAmount);
    }

    private static void AssertFraction(long numerator, long denominator, long expectedNumerator, long expectedDenominator)
    {
        var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
        Assert.Equal((expectedNumerator, expectedDenominator), (numerator / divisor, denominator / divisor));
    }
}
