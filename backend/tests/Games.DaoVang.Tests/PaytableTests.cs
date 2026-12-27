using System.Numerics;

namespace Games.DaoVang.Tests;

/// <summary>
/// The one table the player reads and the money is paid from (docs/cong/go88/HOP-DONG-DAO-VANG.md §2). What is checked here is
/// the number the player is PAID, not a formula written twice: the expectation of every stopping point is worked out from the
/// published factors and the real chance of reaching them.
/// </summary>
public sealed class PaytableTests
{
    /// <summary>
    /// Breaking <c>k</c> rocks of gold on a board of <c>m</c> bombs and stopping there returns the house edge, whichever
    /// stopping point is chosen: that is what makes the table honest at every row. The chance of getting there is
    /// C(20−m, k) / C(20, k); the factor is 0.97 over it, floored to the hundredth — so the return is 97 % less the flooring,
    /// which can never cost a whole hundredth of the stake.
    /// </summary>
    [Fact]
    public void EveryStoppingPointReturnsTheHouseEdge()
    {
        for (var mines = Board.LeastMines; mines <= Board.MostMines; mines++)
        {
            for (var gold = 1; gold <= Board.GoldOf(mines); gold++)
            {
                var reached = Chance(mines, gold);
                var factor = new BigInteger(Paytable.FactorOf(mines, gold));

                // return = factor/100 × C(20−m,k)/C(20,k), in hundred-thousandths so nothing is rounded away here.
                var returned = factor * reached.Good * 1_000 / reached.All;
                Assert.True(
                    returned <= 97_000 && returned >= 96_000,
                    $"{mines} bombs, {gold} gold: the factor {factor} returns {returned} parts in 100,000, not ~97,000.");
            }
        }
    }

    /// <summary>The table the subscribe frame sends is the table the money comes from: one row per bomb count, one factor per gold.</summary>
    [Fact]
    public void TheTableCoversEveryBoardTheClientCanAskFor()
    {
        for (var mines = Board.LeastMines; mines <= Board.MostMines; mines++)
        {
            var row = Paytable.RowOf(mines);
            Assert.Equal(Board.GoldOf(mines), row.Count);
            Assert.True(row[0] > 100, $"{mines} bombs: the first rock of gold must pay more than the stake.");
            for (var at = 1; at < row.Count; at++)
            {
                Assert.True(row[at] > row[at - 1], $"{mines} bombs: the factors must climb, {row[at]} follows {row[at - 1]}.");
            }

            Assert.Equal(row[0], Paytable.FactorOf(mines, 1));
            Assert.Equal(row[^1], Paytable.FactorOf(mines, Board.GoldOf(mines)));
        }
    }

    /// <summary>The numbers the owner will read on the client, pinned: one bomb's first and last, and the largest factor of all.</summary>
    [Fact]
    public void TheCornersOfTheTableArePinned()
    {
        Assert.Equal(102, Paytable.FactorOf(1, 1));
        Assert.Equal(1_940, Paytable.FactorOf(1, 19));
        Assert.Equal(17_921_332, Paytable.FactorOf(10, 10));
        Assert.Equal(388, Paytable.FactorOf(15, 1));
    }

    /// <summary>Money is whole coins, floored, and nothing is paid before the first rock of gold.</summary>
    [Fact]
    public void WhatIsPaidIsTheStakeAtTheFactor()
    {
        Assert.Equal(0, Paytable.Paid(100_000, 3, 0));
        Assert.Equal(100_000 * Paytable.FactorOf(3, 4) / 100, Paytable.Paid(100_000, 3, 4));

        // 1,001 at 1.02 is 1,021.02: the coin under it.
        Assert.Equal(1_021, Paytable.Paid(1_001, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Paytable.Paid(1_000, 1, 20));
    }

    /// <summary>
    /// The return measured over many sessions, not worked out: a hundred thousand boards drawn and three rocks broken on each,
    /// stopping there. The drawing is what is under test — a board that favoured any cell would show here.
    /// </summary>
    [Fact]
    public void AHundredThousandSessionsReturnWhatTheTableSays()
    {
        const int mines = 3;
        const long stake = 10_000;
        const int sessions = 100_000;
        var source = new CountingSource(20_261_227);
        long staked = 0;
        long paid = 0;
        var brokenAt = new int[Board.Cells];

        for (var session = 0; session < sessions; session++)
        {
            var layout = Board.Draw(mines, source);
            foreach (var cell in Board.CellsOf(layout))
            {
                brokenAt[cell]++;
            }

            // The same three rocks every time: a cell the draw favoured would pay this strategy too much or too little.
            var breaking = SessionRules.Break(layout, mines, [], [0, 7, 13]);
            staked += stake;
            paid += SessionRules.Held(stake, mines, breaking.Gold, breaking.Blown);
        }

        var returned = paid * 1_000 / staked;
        Assert.True(returned is > 940 and < 1_000, $"{sessions} sessions returned {returned} parts in 1,000, not ~970.");

        // Every cell is as likely a bomb as any other: 3 of 20 over 100,000 boards is 15,000 each.
        foreach (var count in brokenAt)
        {
            Assert.True(count is > 14_000 and < 16_000, $"a cell was a bomb {count} times in {sessions} boards, not about 15,000.");
        }
    }

    private static (BigInteger Good, BigInteger All) Chance(int mines, int gold)
    {
        BigInteger good = 1;
        BigInteger all = 1;
        for (var at = 0; at < gold; at++)
        {
            good *= Board.Cells - mines - at;
            all *= Board.Cells - at;
        }

        return (good, all);
    }

    /// <summary>A repeatable stand-in for the cryptographic source: the rules take whatever they are given (CLAUDE.md §8).</summary>
    private sealed class CountingSource(int seed) : IRandomSource
    {
        private readonly Random _random = new(seed);

        public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
    }
}
