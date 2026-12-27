using System.Numerics;
using Platform.Core.Ledger;

namespace Games.RussianRoulette.Tests;

/// <summary>
/// The odds the table prints — 1:2 on the gunmen, 1:6 on the chambers — with no rake (the lead's, 2026-12-27;
/// docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §2), pinned to the fraction over every outcome and every gate, not sampled: a changed
/// coefficient moves it.
/// </summary>
public sealed class PaytableTests
{
    [Fact]
    public void A_bet_returns_exactly_one_for_one_over_every_outcome_and_every_gate()
    {
        // The twelve outcomes are equally likely; one step on each of the eight gates.
        long returned = 0;
        long staked = 0;
        foreach (var outcome in Outcome.All)
        {
            foreach (var entry in Entries.All)
            {
                returned += Paytable.ReturnOf(entry, BetAdmission.Step, outcome);
                staked += BetAdmission.Step;
            }
        }

        Assert.Equal(96, staked / BetAdmission.Step);
        AssertFraction(returned, staked, 1, 1);
    }

    [Fact]
    public void Each_gate_on_its_own_returns_exactly_one_for_one()
    {
        // A colour wins six outcomes in twelve at 2×; a chamber two in twelve at 6×. Both are the true odds: the house has no edge
        // in the coefficients, which is what the printed table forces.
        foreach (var entry in Entries.All)
        {
            long returned = 0;
            long staked = 0;
            foreach (var outcome in Outcome.All)
            {
                returned += Paytable.ReturnOf(entry, BetAdmission.Step, outcome);
                staked += BetAdmission.Step;
            }

            AssertFraction(returned, staked, 1, 1);
        }
    }

    [Fact]
    public void The_two_coefficients_are_the_table_the_client_prints()
    {
        Assert.Equal(200, Paytable.ColourPercent);
        Assert.Equal(600, Paytable.ChamberPercent);
        Assert.Equal(Paytable.ColourPercent, Paytable.PercentOf(Entries.Green));
        Assert.Equal(Paytable.ColourPercent, Paytable.PercentOf(Entries.Red));
        Assert.All(Entries.Chambers6, chamber => Assert.Equal(Paytable.ChamberPercent, Paytable.PercentOf(chamber)));
    }

    [Theory]
    [InlineData(Entries.Red, Entries.Red, 3, 500, 1_000)]
    [InlineData(3, Entries.Red, 3, 500, 3_000)]
    [InlineData(Entries.Green, Entries.Red, 3, 100_000_000, 0)]
    [InlineData(4, Entries.Red, 3, 100_000_000, 0)]
    [InlineData(6, Entries.Green, 6, 100_000_000, 600_000_000)]
    public void A_winning_gate_pays_its_printed_odds_and_the_others_nothing(int entry, int winner, int chamber, long amount, long expected)
    {
        var outcome = Outcome.Of(chamber % 2 == 0 ? winner : Entries.OtherColour(winner), chamber);
        Assert.Equal(winner, outcome.Winner);

        Assert.Equal(expected, Paytable.ReturnOf(entry, amount, outcome));
        Assert.Equal(expected == 0 ? 0 : Paytable.PercentOf(entry), Paytable.OddsPercentOf(entry, outcome));
    }

    [Fact]
    public void Every_stake_a_player_can_hold_on_a_gate_comes_back_whole()
    {
        // Every multiple of the step up to the limit: amount × 200 / 100 and × 600 / 100 have no remainder, so no coin is rounded
        // away (CLAUDE.md rule 8).
        for (var amount = BetAdmission.Step; amount <= BetAdmission.MostPerGate; amount += BetAdmission.Step)
        {
            Assert.Equal(0, amount * Paytable.ColourPercent % 100);
            Assert.Equal(0, amount * Paytable.ChamberPercent % 100);
        }
    }

    [Fact]
    public void A_stake_that_is_not_a_whole_number_of_steps_is_refused_rather_than_rounded()
    {
        var outcome = Outcome.Of(Entries.Green, 2);

        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(Entries.Green, 1_050, outcome));
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(2, 501, outcome));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(12)]
    public void A_gate_that_is_not_one_of_the_eight_is_refused(int entry)
    {
        var outcome = Outcome.Of(Entries.Red, 5);

        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.PercentOf(entry));
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.ReturnOf(entry, 500, outcome));
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.OddsPercentOf(entry, outcome));
    }

    [Fact]
    public void The_most_a_player_gets_back_in_a_round_stays_safe_for_JavaScript()
    {
        // A colour and a chamber both win: 100,000,000 × (2 + 6) (CLAUDE.md rule 13).
        Assert.Equal(800_000_000, RoundRules.MostReturnedInARound);
        Assert.True(RoundRules.MostReturnedInARound <= MoneyLimits.MaxAbsoluteAmount);
    }

    private static void AssertFraction(long numerator, long denominator, long expectedNumerator, long expectedDenominator)
    {
        var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
        Assert.Equal((expectedNumerator, expectedDenominator), (numerator / divisor, denominator / divisor));
    }
}
