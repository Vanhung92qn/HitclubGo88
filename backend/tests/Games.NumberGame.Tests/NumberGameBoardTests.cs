using Games.NumberGame;

namespace Games.NumberGame.Tests;

/// <summary>
/// The gates of Number Game 609 against the client's own labels (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §1.2-§1.4, read off
/// PDN:521-759, PDS:678-685, PDM:287-415): which balls each one holds, which version offers it, and which segment.
/// </summary>
public sealed class NumberGameBoardTests
{
    /// <summary>The sets the client prints, gate by gate: the version, the gate and the balls it names.</summary>
    public static TheoryData<NumberGameVariant, NumberGameBetKind, short, int[]> Sets => new()
    {
        // The client prints the whole list for a colK gate, so these are its own numbers (PDN:521-549, PDM:287-315).
        { NumberGameVariant.Normal, NumberGameBetKind.Column, 1, [1, 6, 11, 16, 21, 26, 31, 36, 41, 46, 51, 56, 61, 66, 71] },
        { NumberGameVariant.Normal, NumberGameBetKind.Column, 5, [5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75] },
        { NumberGameVariant.Mini, NumberGameBetKind.Column, 1, [1, 6, 11, 16, 21, 26, 31] },
        { NumberGameVariant.Mini, NumberGameBetKind.Column, 5, [5, 10, 15, 20, 25, 30, 35] },
        { NumberGameVariant.Normal, NumberGameBetKind.Row, 1, [1, 2, 3, 4, 5] },
        { NumberGameVariant.Normal, NumberGameBetKind.Row, 15, [71, 72, 73, 74, 75] },
        { NumberGameVariant.Mini, NumberGameBetKind.Row, 7, [31, 32, 33, 34, 35] },
    };

    [Theory]
    [MemberData(nameof(Sets))]
    public void AGateHoldsTheBallsTheClientNames(NumberGameVariant variant, NumberGameBetKind kind, short index, int[] balls)
    {
        var board = NumberGameBoard.Of(variant);
        var bet = new NumberGameBet(kind, index);

        var held = board.AllBalls.Where(ball => board.Wins(bet, ball, previousBall: 0)).ToArray();

        Assert.Equal(balls, held);
    }

    /// <summary>The gates the client prints as a range, "16~35" and the like: the gate and the first and last ball of it.</summary>
    public static TheoryData<NumberGameVariant, NumberGameBetKind, short, int, int> Ranges => new()
    {
        { NumberGameVariant.Normal, NumberGameBetKind.Group3, 1, 1, 15 },
        { NumberGameVariant.Normal, NumberGameBetKind.Group3, 2, 16, 30 },
        { NumberGameVariant.Normal, NumberGameBetKind.Group3, 5, 61, 75 },
        { NumberGameVariant.Normal, NumberGameBetKind.Group5, 1, 1, 25 },
        { NumberGameVariant.Normal, NumberGameBetKind.Group5, 2, 26, 50 },
        { NumberGameVariant.Normal, NumberGameBetKind.Group5, 3, 51, 75 },
        // A Mini board's last block runs to the end: "16~35" and "26~35" (PDM:359-378).
        { NumberGameVariant.Mini, NumberGameBetKind.Group3, 1, 1, 15 },
        { NumberGameVariant.Mini, NumberGameBetKind.Group3, 2, 16, 35 },
        { NumberGameVariant.Mini, NumberGameBetKind.Group5, 1, 1, 25 },
        { NumberGameVariant.Mini, NumberGameBetKind.Group5, 2, 26, 35 },
    };

    [Theory]
    [MemberData(nameof(Ranges))]
    public void ABlockGateRunsFromOneBallToAnother(NumberGameVariant variant, NumberGameBetKind kind, short index, int from, int to)
    {
        var board = NumberGameBoard.Of(variant);
        var bet = new NumberGameBet(kind, index);

        var held = board.AllBalls.Where(ball => board.Wins(bet, ball, previousBall: 0)).ToArray();

        Assert.Equal(Enumerable.Range(from, to - from + 1), held);
    }

    /// <summary>How many balls win each of the even gates: the counts the rules image prints, and the Mini board's (§1.2, §1.4).</summary>
    public static TheoryData<NumberGameVariant, NumberGameBetKind, int> Counts => new()
    {
        { NumberGameVariant.Normal, NumberGameBetKind.Over, 38 },
        { NumberGameVariant.Normal, NumberGameBetKind.Under, 37 },
        { NumberGameVariant.Normal, NumberGameBetKind.Odd, 38 },
        { NumberGameVariant.Normal, NumberGameBetKind.Even, 37 },
        { NumberGameVariant.Normal, NumberGameBetKind.ComboOverEven, 19 },
        { NumberGameVariant.Normal, NumberGameBetKind.ComboOverOdd, 19 },
        { NumberGameVariant.Normal, NumberGameBetKind.ComboUnderEven, 18 },
        { NumberGameVariant.Normal, NumberGameBetKind.ComboUnderOdd, 19 },
        { NumberGameVariant.Supper, NumberGameBetKind.Blue, 35 },
        { NumberGameVariant.Supper, NumberGameBetKind.Red, 40 },
        { NumberGameVariant.Mini, NumberGameBetKind.Over, 18 },
        { NumberGameVariant.Mini, NumberGameBetKind.Under, 17 },
        { NumberGameVariant.Mini, NumberGameBetKind.Odd, 18 },
        { NumberGameVariant.Mini, NumberGameBetKind.Even, 17 },
    };

    [Theory]
    [MemberData(nameof(Counts))]
    public void AnEvenGateWinsOnAsManyBallsAsTheRulesSay(NumberGameVariant variant, NumberGameBetKind kind, int count)
    {
        var board = NumberGameBoard.Of(variant);
        var bet = new NumberGameBet(kind);

        var held = board.AllBalls.Count(ball => board.Wins(bet, ball, previousBall: 0));

        Assert.Equal(count, held);
    }

    [Theory]
    [InlineData(NumberGameVariant.Normal, 75, 37, "37.5")]
    [InlineData(NumberGameVariant.Supper, 75, 37, "37.5")]
    [InlineData(NumberGameVariant.Mini, 35, 17, "17.5")]
    public void ABoardHasTheBallsAndTheLineTheClientDraws(NumberGameVariant variant, int balls, int highestUnder, string line)
    {
        var board = NumberGameBoard.Of(variant);

        Assert.Equal(balls, board.Balls);
        Assert.Equal(highestUnder, board.HighestUnder);
        Assert.Equal(line, board.OverUnderLine);
    }

    [Fact]
    public void EveryBallOfTheBoardIsHeldByExactlyOneGateOfEachFamily()
    {
        foreach (var variant in Enum.GetValues<NumberGameVariant>())
        {
            var board = NumberGameBoard.Of(variant);
            foreach (var kind in new[]
                     {
                         NumberGameBetKind.OneNumber, NumberGameBetKind.Column, NumberGameBetKind.Row,
                         NumberGameBetKind.Group3, NumberGameBetKind.Group5,
                     })
            {
                foreach (var ball in board.AllBalls)
                {
                    var gates = board.Gates()
                        .Where(gate => gate.Kind == kind && board.Wins(gate, ball, previousBall: 0))
                        .ToArray();
                    Assert.Single(gates);
                }
            }
        }
    }

    /// <summary>Which version offers a kind at which segment (§1.3): the version, the segment, the kind, and whether it is on the table.</summary>
    public static TheoryData<NumberGameVariant, int, NumberGameBetKind, bool> Offered => new()
    {
        { NumberGameVariant.Normal, 1, NumberGameBetKind.Warrior2, true },
        { NumberGameVariant.Normal, 2, NumberGameBetKind.Warrior2, false },
        { NumberGameVariant.Normal, 1, NumberGameBetKind.NextHigh, false },
        { NumberGameVariant.Normal, 2, NumberGameBetKind.NextHigh, true },
        { NumberGameVariant.Normal, 3, NumberGameBetKind.NextLow, true },
        { NumberGameVariant.Normal, 1, NumberGameBetKind.Blue, false },
        { NumberGameVariant.Supper, 1, NumberGameBetKind.Blue, true },
        { NumberGameVariant.Supper, 3, NumberGameBetKind.Red, true },
        { NumberGameVariant.Supper, 1, NumberGameBetKind.Warrior2, false },
        { NumberGameVariant.Supper, 2, NumberGameBetKind.NextHigh, false },
        { NumberGameVariant.Mini, 1, NumberGameBetKind.Warrior3, true },
        { NumberGameVariant.Mini, 2, NumberGameBetKind.Warrior3, false },
        { NumberGameVariant.Mini, 2, NumberGameBetKind.NextHigh, false },
        { NumberGameVariant.Mini, 1, NumberGameBetKind.ComboOverEven, false },
        { NumberGameVariant.Normal, 1, NumberGameBetKind.ComboOverEven, true },
    };

    [Theory]
    [MemberData(nameof(Offered))]
    public void AVersionOffersAKindOnlyWhereTheClientDrawsIt(NumberGameVariant variant, int segment, NumberGameBetKind kind, bool offered)
    {
        Assert.Equal(offered, NumberGameBetTypes.OfferedAt(variant, segment, new NumberGameBet(kind)));
    }

    [Theory]
    [InlineData(NumberGameVariant.Normal, 76)]
    [InlineData(NumberGameVariant.Mini, 36)]
    public void ANumberOffTheBoardIsNoGate(NumberGameVariant variant, short index)
    {
        Assert.False(NumberGameBoard.Of(variant).Offers(new NumberGameBet(NumberGameBetKind.OneNumber, index)));
    }

    [Fact]
    public void AMiniBoardHasSevenRowsAndTwoOfEachBlock()
    {
        var board = NumberGameBoard.Of(NumberGameVariant.Mini);

        Assert.Equal(7, board.Rows);
        Assert.Equal(2, board.Group3Count);
        Assert.Equal(2, board.Group5Count);
        Assert.False(board.HasCombos);
        Assert.False(board.HasNextHighLow);
        Assert.True(board.HasWarrior);
    }

    [Fact]
    public void TheSixTablesCarryTheNamesTheClientLooksThemUpBy()
    {
        var names = NumberGameTable.All.Select(table => table.Name).ToArray();

        Assert.Equal(
            ["Turbo Number Game", "Live Number Game", "Supper Number Game 1", "Supper Number Game 2", "Mini Number Game 1", "Mini Number Game 2"],
            names);
        Assert.Equal(
            ["Turbo Game", "Live Game", "Supper Game 1", "Supper Game 2", "Mini Game 1", "Mini Game 2"],
            NumberGameTable.All.Select(table => table.ClientName).ToArray());
        // Both history popups look this one up at onLoad (PKQ:39, PKC:40).
        Assert.Contains(NumberGameTable.All, table => table.ClientName == "Turbo Game");
        Assert.Equal(NumberGameTable.All.Count, NumberGameTable.All.Select(table => table.TableId).Distinct().Count());
    }
}
