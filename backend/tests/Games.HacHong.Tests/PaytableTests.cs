using System.Numerics;
using Platform.Core.Ledger;

namespace Games.HacHong.Tests;

/// <summary>
/// The table the client prints on its felt (docs/cong/go88/HOP-DONG-HAC-HONG.md §2), pinned to the fraction over all
/// <see cref="Outcome.HandCount"/> hands — swept, not sampled, so a changed rate moves it.
/// </summary>
public sealed class PaytableTests
{
    /// <summary>Every entry's return as the exact fraction it is: wins × rate over hands × 100.</summary>
    public static TheoryData<BetEntry, long, long> ExpectedReturns => new()
    {
        // 11050/22100 hands are black, so black and red are 1/2 × 2 = 1 exactly — the client's own figure.
        { BetEntry.Red, 1, 1 },
        { BetEntry.Black, 1, 1 },
        // 768 straights × 28 / (22100 × 1) = 21504/22100 = 5376/5525.
        { BetEntry.Straight, 5_376, 5_525 },
        // 3796 pairs × 5.5 / 22100 = 20878/22100 = 803/850.
        { BetEntry.Pair, 803, 850 },
        // 1144 flushes × 19 / 22100 = 21736/22100 = 418/425.
        { BetEntry.Flush, 418, 425 },
        // 12961 hands hold a given suit × 1.68 / 22100 = 2177448/2210000 = 20937/21250.
        { BetEntry.Spade, 20_937, 21_250 },
        { BetEntry.Club, 20_937, 21_250 },
        { BetEntry.Diamond, 20_937, 21_250 },
        { BetEntry.Heart, 20_937, 21_250 },
    };

    [Theory]
    [MemberData(nameof(ExpectedReturns))]
    public void An_entry_returns_its_exact_fraction_over_every_hand_in_the_deck(BetEntry entry, long numerator, long denominator)
    {
        long returned = 0;
        long staked = 0;
        foreach (var hand in Outcome.Hands)
        {
            returned += RoundRules.ReturnOf(new PlacedBet(1, entry, BetAdmission.Step), hand);
            staked += BetAdmission.Step;
        }

        Assert.Equal(Outcome.HandCount, staked / BetAdmission.Step);
        AssertFraction(returned, staked, numerator, denominator);
    }

    [Theory]
    [InlineData(BetEntry.Red, 11_050)]
    [InlineData(BetEntry.Black, 11_050)]
    [InlineData(BetEntry.Straight, 768)]
    [InlineData(BetEntry.Pair, 3_796)]
    [InlineData(BetEntry.Flush, 1_144)]
    [InlineData(BetEntry.Spade, 12_961)]
    [InlineData(BetEntry.Club, 12_961)]
    [InlineData(BetEntry.Diamond, 12_961)]
    [InlineData(BetEntry.Heart, 12_961)]
    public void How_many_of_the_22_100_hands_each_entry_wins_on(BetEntry entry, int wins)
    {
        Assert.Equal(wins, Outcome.Hands.Count(hand => hand.Wins(entry)));
    }

    [Theory]
    [InlineData(BetEntry.Red, 200)]
    [InlineData(BetEntry.Black, 200)]
    [InlineData(BetEntry.Straight, 2_800)]
    [InlineData(BetEntry.Pair, 550)]
    [InlineData(BetEntry.Flush, 1_900)]
    [InlineData(BetEntry.Spade, 168)]
    [InlineData(BetEntry.Club, 168)]
    [InlineData(BetEntry.Diamond, 168)]
    [InlineData(BetEntry.Heart, 168)]
    public void The_rate_of_each_entry_is_the_one_printed_on_the_felt(BetEntry entry, int hundredths)
    {
        Assert.Equal(hundredths, Paytable.HundredthsOf(entry));
    }

    [Fact]
    public void Every_stake_a_player_can_hold_on_an_entry_comes_back_whole()
    {
        // Every multiple of the step up to the limit, against every rate: amount × rate / 100 has no remainder, so no coin is
        // rounded away (CLAUDE.md rule 8).
        foreach (var entry in Entries.All)
        {
            var rate = Paytable.HundredthsOf(entry);
            for (var amount = BetAdmission.Step; amount <= BetAdmission.MostPerEntry; amount += BetAdmission.Step)
            {
                Assert.Equal(0, amount * rate % Paytable.Scale);
            }
        }
    }

    [Fact]
    public void A_stake_that_would_leave_a_remainder_is_refused_rather_than_rounded()
    {
        var hand = Outcome.Of([Deck.CardOf(0, Suit.Spade), Deck.CardOf(5, Suit.Spade), Deck.CardOf(9, Suit.Heart)]);

        // 510 × 168 = 85,680 — not a whole number of hundredths; admission never lets it in, and the rules will not floor it.
        Assert.Throws<InvalidOperationException>(() => RoundRules.ReturnOf(new PlacedBet(1, BetEntry.Spade, 510), hand));
        Assert.Equal(BetRefusal.BelowMinimum, BetAdmission.Check([new BetStake(BetEntry.Spade, 510)], new long[Entries.Count]));
    }

    [Fact]
    public void The_most_a_player_gets_back_on_an_entry_stays_safe_for_JavaScript()
    {
        // The straight: 100,000,000 × 2800 / 100 (CLAUDE.md rule 13).
        Assert.Equal(2_800_000_000, RoundRules.MostReturnedOnAnEntry);
        Assert.True(RoundRules.MostReturnedOnAnEntry <= MoneyLimits.MaxAbsoluteAmount);

        // Even all nine entries at the limit on one hand stays inside it.
        var mostInARound = Entries.All.Sum(entry => BetAdmission.MostPerEntry * Paytable.HundredthsOf(entry) / Paytable.Scale);
        Assert.True(mostInARound <= MoneyLimits.MaxAbsoluteAmount);
    }

    [Fact]
    public void An_entry_outside_0_to_8_is_refused()
    {
        var hand = Outcome.Of([0, 1, 2]);

        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.HundredthsOf((BetEntry)9));
        Assert.Throws<ArgumentOutOfRangeException>(() => hand.Wins((BetEntry)(-1)));
    }

    private static void AssertFraction(long numerator, long denominator, long expectedNumerator, long expectedDenominator)
    {
        var divisor = (long)BigInteger.GreatestCommonDivisor(numerator, denominator);
        Assert.Equal((expectedNumerator, expectedDenominator), (numerator / divisor, denominator / divisor));
    }
}
