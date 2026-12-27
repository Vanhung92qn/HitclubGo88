namespace Games.DaoVang.Tests;

/// <summary>
/// One session's rules, pure (docs/cong/go88/HOP-DONG-DAO-VANG.md §1): rocks broken one at a time until a bomb, and the bomb is
/// the last rock the client is ever told about (BoardGridMines.ts:107 reads <c>sPos</c>'s last element as the one that blew).
/// </summary>
public sealed class SessionRulesTests
{
    private const int Layout = (1 << 2) | (1 << 5) | (1 << 11);

    private static readonly int[] FirstRock = [0];

    private static readonly int[] ThreeRocks = [4, 0, 9];

    private static readonly int[] UpToTheBomb = [1, 5];

    [Fact]
    public void GoldLeavesTheSessionStanding()
    {
        var breaking = SessionRules.Break(Layout, 3, [], [0]);

        Assert.Equal(FirstRock, breaking.Opened);
        Assert.Equal(1, breaking.Gold);
        Assert.False(breaking.Blown);
        Assert.False(breaking.Cleared);
    }

    [Fact]
    public void ARockAlreadyBrokenComesBackInOrder()
    {
        var breaking = SessionRules.Break(Layout, 3, [4, 0], [9]);

        Assert.Equal(ThreeRocks, breaking.Opened);
        Assert.Equal(3, breaking.Gold);
    }

    /// <summary>An automatic turn stops at its first bomb: the rocks it named after that are never broken, and the bomb is last.</summary>
    [Fact]
    public void AnAutomaticTurnStopsAtTheFirstBomb()
    {
        var breaking = SessionRules.Break(Layout, 3, [], [1, 5, 7, 11]);

        Assert.Equal(UpToTheBomb, breaking.Opened);
        Assert.Equal(1, breaking.Gold);
        Assert.True(breaking.Blown);
        Assert.Equal(0, SessionRules.Held(50_000, 3, breaking.Gold, breaking.Blown));
    }

    [Fact]
    public void ClearingTheBoardPaysTheLastFactorOfTheRow()
    {
        var gold = new List<int>();
        for (var cell = 0; cell < Board.Cells; cell++)
        {
            if (!Board.Holds(Layout, cell))
            {
                gold.Add(cell);
            }
        }

        var breaking = SessionRules.Break(Layout, 3, [], gold);

        Assert.Equal(17, breaking.Gold);
        Assert.True(breaking.Cleared);
        Assert.False(breaking.Blown);
        Assert.Equal(Paytable.Paid(10_000, 3, 17), SessionRules.Held(10_000, 3, breaking.Gold, breaking.Blown));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(-1)]
    public void ARockOffTheBoardIsRefused(int cell) =>
        Assert.Throws<ArgumentException>(() => SessionRules.Break(Layout, 3, [], [cell]));

    [Fact]
    public void ARockNamedTwiceInOneTurnIsRefused() =>
        Assert.Throws<ArgumentException>(() => SessionRules.Break(Layout, 3, [], [7, 7]));

    [Fact]
    public void ARockAlreadyBrokenIsRefused() =>
        Assert.Throws<ArgumentException>(() => SessionRules.Break(Layout, 3, [7], [7]));

    [Fact]
    public void ABoardThatIsNotTheBombCountIsRefused() =>
        Assert.Throws<ArgumentException>(() => SessionRules.Break(Layout, 4, [], [0]));

    /// <summary>What the client's two buttons can reach, and nothing else (BoardMines.ts:27, :31).</summary>
    [Theory]
    [InlineData(1_000, 1, true)]
    [InlineData(999, 1, false)]
    [InlineData(100_000_001, 1, false)]
    [InlineData(10_000, 0, false)]
    [InlineData(10_000, 16, false)]
    public void TheTurnTheClientMaySend(long stake, int mines, bool accepted) =>
        Assert.Equal(accepted, BetAdmission.Check(stake, mines, [0]) == TurnVerdict.Accepted);

    /// <summary>An automatic turn may name every rock of gold on the board, and not one more.</summary>
    [Fact]
    public void AnAutomaticTurnMayNameEveryRockOfGold()
    {
        var all = Enumerable.Range(0, 17).ToArray();

        Assert.Equal(TurnVerdict.Accepted, BetAdmission.Check(10_000, 3, all));
        Assert.Equal(TurnVerdict.BadCells, BetAdmission.Check(10_000, 3, [.. all, 17]));
        Assert.Equal(TurnVerdict.BadCells, BetAdmission.Check(10_000, 3, []));
    }
}
