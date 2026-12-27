using Games.NumberGame;

namespace Games.NumberGame.Tests;

/// <summary>
/// The rates of a segment, against the table written into the contract (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.5). They are worked out
/// from the pool still in the drum, so they change from segment to segment — which is the point of pinning segment 1 here and then walking
/// a ball out of the drum.
/// </summary>
public sealed class NumberGameOddsTests
{
    /// <summary>Segment 1 on a Turbo or Live table, cell by cell.</summary>
    private static readonly Dictionary<string, int> NormalFirstSegment = new(StringComparer.Ordinal)
    {
        ["single_default"] = 7275,
        ["col1"] = 485, ["col2"] = 485, ["col3"] = 485, ["col4"] = 485, ["col5"] = 485,
        ["row1"] = 1455, ["row8"] = 1455, ["row15"] = 1455,
        ["group3_1"] = 485, ["group3_5"] = 485,
        ["group5_1"] = 291, ["group5_3"] = 291,
        ["over"] = 191, ["under"] = 196, ["odd"] = 191, ["even"] = 196,
        ["next_combo_oe"] = 382, ["next_combo_oo"] = 382, ["next_combo_ue"] = 404, ["next_combo_uo"] = 382,
        // Warrior, both ways: one of two outcomes, so exactly 97 % back.
        ["next_h"] = 194, ["next_l"] = 194,
    };

    /// <summary>Segment 1 on a Supper table: the same but for Blue and Red in place of Warrior.</summary>
    private static readonly Dictionary<string, int> SupperFirstSegment = new(StringComparer.Ordinal)
    {
        ["single_default"] = 7275,
        ["over"] = 191, ["under"] = 196, ["odd"] = 191, ["even"] = 196,
        ["next_h"] = 207, ["next_l"] = 181,
    };

    /// <summary>Segment 1 on a Mini table: 35 balls.</summary>
    private static readonly Dictionary<string, int> MiniFirstSegment = new(StringComparer.Ordinal)
    {
        ["single_default"] = 3395,
        ["col1"] = 485, ["col5"] = 485,
        ["row1"] = 679, ["row7"] = 679,
        ["group3_1"] = 226, ["group3_2"] = 169,
        ["group5_1"] = 135, ["group5_2"] = 339,
        ["over"] = 188, ["under"] = 199, ["odd"] = 188, ["even"] = 199,
        ["next_h"] = 194, ["next_l"] = 194,
    };

    public static TheoryData<NumberGameVariant> Variants => new(Enum.GetValues<NumberGameVariant>());

    [Theory]
    [MemberData(nameof(Variants))]
    public void TheFirstSegmentPaysWhatTheContractSays(NumberGameVariant variant)
    {
        var expected = variant switch
        {
            NumberGameVariant.Normal => NormalFirstSegment,
            NumberGameVariant.Supper => SupperFirstSegment,
            _ => MiniFirstSegment,
        };

        var row = NumberGameOdds.Row(NumberGamePool.Opening(NumberGameBoard.Of(variant)));

        foreach (var (key, rate) in expected)
        {
            Assert.Equal(rate, Assert.Contains(key, row));
        }
    }

    [Theory]
    [MemberData(nameof(Variants))]
    public void AMiniTableHasNoComboCellsAndTheOthersDo(NumberGameVariant variant)
    {
        var row = NumberGameOdds.Row(NumberGamePool.Opening(NumberGameBoard.Of(variant)));

        if (variant == NumberGameVariant.Mini)
        {
            Assert.DoesNotContain("next_combo_oe", row.Keys);
            Assert.DoesNotContain("row8", row.Keys);
            Assert.DoesNotContain("group3_3", row.Keys);
        }
        else
        {
            Assert.Contains("next_combo_oe", row.Keys);
            Assert.Contains("row15", row.Keys);
        }
    }

    [Fact]
    public void TheDrumShrinksAndTheRatesGrowWithIt()
    {
        var board = NumberGameBoard.Of(NumberGameVariant.Normal);
        var opening = NumberGamePool.Opening(board);

        // 75 balls, then 74 once the 40 is out: 9700 × 74 / 100 = 7178.
        Assert.Equal(7275, NumberGameOdds.Row(opening)["single_default"]);
        var second = NumberGameOdds.Row(opening.Draw(40));
        Assert.Equal(7178, second["single_default"]);

        // col5 is 5, 10 … 75 — fifteen balls, fourteen of them left once the 40 is out: 9700 × 74 / (100 × 14).
        Assert.Equal(512, second["col5"]);

        // Next High over a 40: the 35 balls above it, of the 74 left. Next Low: the 39 below it.
        Assert.Equal(205, second["next_h"]);
        Assert.Equal(184, second["next_l"]);
    }

    [Theory]
    [InlineData(75)]
    [InlineData(1)]
    public void BothNextCellsGoDarkWhenOneOfThemCanNoLongerBeWon(int ball)
    {
        // The client only draws the pair when both are above zero (TNU:397), so one unwinnable side takes the other with it.
        var opening = NumberGamePool.Opening(NumberGameBoard.Of(NumberGameVariant.Normal));

        var row = NumberGameOdds.Row(opening.Draw(ball));

        Assert.Equal(0, row["next_h"]);
        Assert.Equal(0, row["next_l"]);
    }

    [Fact]
    public void ASupperTableKeepsItsColoursWhateverHasBeenDrawn()
    {
        var opening = NumberGamePool.Opening(NumberGameBoard.Of(NumberGameVariant.Supper));

        var row = NumberGameOdds.Row(opening.Draw(75).Draw(1));

        // 35 blue of the 73 left, since 75 and 1 are both red: 9700 × 73 / (100 × 35) and the 38 red that are left.
        Assert.Equal(202, row["next_h"]);
        Assert.Equal(186, row["next_l"]);
    }

    [Fact]
    public void EveryRateOnOfferReturnsMoreThanTheStake()
    {
        foreach (var variant in Enum.GetValues<NumberGameVariant>())
        {
            var board = NumberGameBoard.Of(variant);
            var seen = 0;
            foreach (var first in board.AllBalls)
            {
                foreach (var pool in new[] { NumberGamePool.Opening(board), NumberGamePool.Opening(board).Draw(first) })
                {
                    foreach (var (key, rate) in NumberGameOdds.Row(pool))
                    {
                        seen++;
                        Assert.True(rate == 0 || rate > NumberGameOdds.RateScale, $"{variant} {key} pays {rate}");
                    }
                }
            }

            Assert.True(seen > board.Balls, $"{variant}: only {seen} rates were looked at");
        }
    }

    [Fact]
    public void AGateNoBallCanWinPaysNothing()
    {
        Assert.Equal(0, NumberGameOdds.RateHundredths(new NumberGameChance(0, 75)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ANextGateTooSureToPayItsStakeBackIsShut(int ball)
    {
        // 73 of the 74 balls left are above a 2, and 97 % of that is 0.98 — a winning bet would come back with less than it went in
        // with, so the gate is shut, not opened at a loss. A 4 leaves 71 of 74 above it, which clears the stake, so it stays open.
        var row = NumberGameOdds.Row(NumberGamePool.Opening(NumberGameBoard.Of(NumberGameVariant.Normal)).Draw(ball));

        if (ball < 4)
        {
            Assert.Equal(0, row["next_h"]);
            Assert.Equal(0, row["next_l"]);
        }
        else
        {
            Assert.Equal(101, row["next_h"]);
            Assert.True(row["next_l"] > NumberGameOdds.RateScale);
        }
    }
}
