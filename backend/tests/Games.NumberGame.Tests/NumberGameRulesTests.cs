using Games.NumberGame;

namespace Games.NumberGame.Tests;

/// <summary>
/// The draw, the settlement and the admin's lever of Number Game 609: three balls a round, one at the close of each segment, and nothing
/// of a ball readable before it is out (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §3.2, §3.4).
/// </summary>
public sealed class NumberGameRulesTests
{
    private static readonly NumberGameBoard Normal = NumberGameBoard.Of(NumberGameVariant.Normal);

    [Fact]
    public void ARoundDrawsThreeDifferentBallsOfTheBoard()
    {
        var random = new NumberGameSeededRandomSource(1227);

        for (var round = 0; round < 500; round++)
        {
            var draw = NumberGameDraw.Random(Normal, random);

            Assert.Equal(NumberGameGame.Segments, draw.Balls.Count);
            Assert.Equal(draw.Balls.Count, draw.Balls.Distinct().Count());
            Assert.All(draw.Balls, ball => Assert.True(Normal.IsBall(ball)));
        }
    }

    [Fact]
    public void EachSegmentTakesItsBallOutOfWhatIsLeft()
    {
        // The source picks how far down the remaining balls to reach: the top of the drum three times running.
        var draw = NumberGameDraw.Random(Normal, new NumberGameScriptedRandomSource(0, 0, 0));

        Assert.Equal([1, 2, 3], draw.Balls);
        Assert.Equal(0, draw.PreviousBall(1));
        Assert.Equal(2, draw.PreviousBall(3));
    }

    [Fact]
    public void ABallAlreadyOutCannotBeDrawnAgain()
    {
        var pool = NumberGamePool.Opening(Normal).Draw(40);

        Assert.Throws<ArgumentOutOfRangeException>(() => pool.Draw(40));
        Assert.DoesNotContain(40, pool.RemainingBalls);
        Assert.Equal(74, pool.Remaining);
    }

    [Fact]
    public void ARoundStopsAtThreeBalls()
    {
        var pool = NumberGamePool.Opening(Normal).Draw(1).Draw(2).Draw(3);

        Assert.False(pool.HasSegment);
        Assert.Throws<InvalidOperationException>(() => pool.Draw(4));
        Assert.Throws<InvalidOperationException>(() => NumberGameOdds.Row(pool));
    }

    [Fact]
    public void NothingCanBeSettledOnABallThatIsStillInTheDrum()
    {
        // 🔴 §3.4: the result of a segment goes nowhere until that segment's ball is out.
        var afterFirst = NumberGamePool.Opening(Normal).Draw(40);

        Assert.True(afterFirst.Wins(new NumberGameBet(NumberGameBetKind.Over), 1));
        Assert.Throws<InvalidOperationException>(() => afterFirst.Wins(new NumberGameBet(NumberGameBetKind.Over), 2));
        Assert.Throws<InvalidOperationException>(() => afterFirst.Wins(new NumberGameBet(NumberGameBetKind.Warrior2), 1));
    }

    [Theory]
    [InlineData(45, 60, false, true)]
    [InlineData(60, 45, true, false)]
    public void WarriorAsksWhichOfTheSecondAndThirdBallsIsLarger(int second, int third, bool secondWins, bool thirdWins)
    {
        // The rules image's own example: the second ball 45 and the third 60, so whoever took the third ball wins.
        var draw = NumberGameDraw.FromOrder(Normal, [10, second, third]);

        Assert.Equal(secondWins, draw.Wins(new NumberGameBet(NumberGameBetKind.Warrior2), 1));
        Assert.Equal(thirdWins, draw.Wins(new NumberGameBet(NumberGameBetKind.Warrior3), 1));
    }

    [Fact]
    public void WarriorNeverTies()
    {
        var random = new NumberGameSeededRandomSource(609);

        for (var round = 0; round < 2_000; round++)
        {
            var draw = NumberGameDraw.Random(Normal, random);

            Assert.True(
                draw.Wins(new NumberGameBet(NumberGameBetKind.Warrior2), 1)
                != draw.Wins(new NumberGameBet(NumberGameBetKind.Warrior3), 1));
        }
    }

    [Fact]
    public void NextHighAndLowAreMeasuredAgainstTheBallBefore()
    {
        var draw = NumberGameDraw.FromOrder(Normal, [30, 50, 20]);

        Assert.True(draw.Wins(new NumberGameBet(NumberGameBetKind.NextHigh), 2));
        Assert.False(draw.Wins(new NumberGameBet(NumberGameBetKind.NextLow), 2));
        Assert.True(draw.Wins(new NumberGameBet(NumberGameBetKind.NextLow), 3));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5_000, true)]
    [InlineData(5_001, false)]
    public void ABetIsAWholeNumberOfThousandsInRange(long units, bool allowed)
    {
        Assert.Equal(allowed, NumberGameRules.IsStakeUnits(units));
        Assert.Equal(allowed, NumberGameRules.IsStakeCoins(units * NumberGameRules.CoinsPerUnit));
        if (!allowed)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => NumberGameRules.CoinsOf(units));
        }
    }

    [Fact]
    public void HalfAThousandIsNoStake()
    {
        Assert.False(NumberGameRules.IsStakeCoins(1_500));
    }

    [Fact]
    public void AWinningBetComesBackAsItsStakeTimesItsRate()
    {
        // The first ball is a 30, which is Xỉu: 1~37 (§1.2).
        var settled = NumberGamePool.After(Normal, [30, 50, 60]);
        var won = new NumberGamePlacedBet(7, new NumberGameBet(NumberGameBetKind.Under), 1, 3_000, 196);
        var lost = new NumberGamePlacedBet(7, new NumberGameBet(NumberGameBetKind.Over), 1, 3_000, 191);

        Assert.Equal(5_880, NumberGameRules.ReturnOf(won, settled));
        Assert.Equal(0, NumberGameRules.ReturnOf(lost, settled));
    }

    [Fact]
    public void ASegmentSettlesItsOwnBetsAndLeavesWarriorToTheThird()
    {
        var bets = new List<NumberGamePlacedBet>
        {
            new(1, new NumberGameBet(NumberGameBetKind.Under), 1, 1_000, 196),
            new(1, new NumberGameBet(NumberGameBetKind.Warrior2), 1, 1_000, 194),
            new(2, new NumberGameBet(NumberGameBetKind.Over), 2, 1_000, 191),
        };

        var first = NumberGameRules.SettleSegment(NumberGamePool.After(Normal, [10]), 1, bets);
        Assert.Equal(1_000, first.Staked);
        Assert.Equal(1_960, first.Paid);
        Assert.Equal(-960, first.HouseNet);

        var second = NumberGameRules.SettleSegment(NumberGamePool.After(Normal, [10, 20]), 2, bets);
        Assert.Equal(1_000, second.Staked);
        Assert.Equal(0, second.Paid);

        // The second ball, 20, is under the third, 70, so Warrior 2 loses and the whole round has gone through the books once.
        var third = NumberGameRules.SettleSegment(NumberGamePool.After(Normal, [10, 20, 70]), 3, bets);
        Assert.Equal(1_000, third.Staked);
        Assert.Equal(0, third.Paid);
        Assert.Equal(3_000, first.Staked + second.Staked + third.Staked);
    }

    [Fact]
    public void ASegmentWillNotSettleOnTheWrongNumberOfBalls()
    {
        Assert.Throws<ArgumentException>(() => NumberGameRules.SettleSegment(NumberGamePool.After(Normal, [10]), 2, []));
    }

    [Fact]
    public void ABetAtARateThatReturnsNoMoreThanItsStakeIsNoBet()
    {
        var settled = NumberGamePool.After(Normal, [40, 50, 60]);
        var bet = new NumberGamePlacedBet(7, new NumberGameBet(NumberGameBetKind.Under), 1, 1_000, 100);

        Assert.Throws<ArgumentOutOfRangeException>(() => NumberGameRules.ReturnOf(bet, settled));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(-5, 0, false)]
    [InlineData(30, 29, true)]
    [InlineData(30, 30, false)]
    [InlineData(100, 99, true)]
    public void TheAutoLoseLeverStrikesAsOftenAsItIsSet(int percent, int roll, bool strikes)
    {
        Assert.Equal(strikes, NumberGameAutoLose.Strikes(percent, roll));
    }

    [Fact]
    public void TheAutoLoseLeverTakesABallThatLeavesTheHouseMost()
    {
        var pool = NumberGamePool.Opening(Normal);
        var bets = new List<NumberGamePlacedBet>
        {
            new(1, new NumberGameBet(NumberGameBetKind.Over), 1, 1_000, 191),
        };

        var ball = NumberGameAutoLose.Worst(pool, 1, bets, new NumberGameScriptedRandomSource(0));

        Assert.InRange(ball, 1, Normal.HighestUnder);
        Assert.Equal(1_000, NumberGameRules.SettleSegment(pool.Draw(ball), 1, bets).HouseNet);
        foreach (var other in pool.RemainingBalls)
        {
            Assert.True(NumberGameRules.SettleSegment(pool.Draw(other), 1, bets).HouseNet <= 1_000);
        }
    }

    [Fact]
    public void TheAutoLoseLeverSpreadsWhenEveryBallIsAsGoodAsTheNext()
    {
        // A segment nobody bet on ties on all seventy-five, and always taking the first would have the table draw a 1 all evening.
        var pool = NumberGamePool.Opening(Normal);

        Assert.Equal(1, NumberGameAutoLose.Worst(pool, 1, [], new NumberGameScriptedRandomSource(0)));
        Assert.Equal(41, NumberGameAutoLose.Worst(pool, 1, [], new NumberGameScriptedRandomSource(40)));
        Assert.Equal(75, NumberGameAutoLose.Worst(pool, 1, [], new NumberGameScriptedRandomSource(74)));
    }

    [Fact]
    public void TheAutoLoseLeverWeighsWarriorWhenItDrawsTheThirdBall()
    {
        // Warrior 2 is on the books from segment 1; the third ball settles it, so the lever has to keep it in view (§3.2).
        var pool = NumberGamePool.After(Normal, [10, 70]);
        var bets = new List<NumberGamePlacedBet>
        {
            new(1, new NumberGameBet(NumberGameBetKind.Warrior2), 1, 1_000, 194),
        };

        var ball = NumberGameAutoLose.Worst(pool, 3, bets, new NumberGameScriptedRandomSource(0));

        // The second ball is 70, so Warrior 2 only loses on a third ball above it.
        Assert.InRange(ball, 71, 75);
    }

    [Fact]
    public void ARoundsRhythmIsTheTablesOwn()
    {
        var turbo = NumberGameTable.ById(1);

        Assert.Equal(TimeSpan.FromSeconds(20), turbo.Schedule.Segment);
        Assert.Equal(TimeSpan.FromSeconds(20), turbo.Schedule.Closes(1));
        Assert.Equal(TimeSpan.FromSeconds(60), turbo.Schedule.Closes(3));
        Assert.Equal(TimeSpan.FromSeconds(60), turbo.Schedule.Round);
        Assert.Equal(TimeSpan.FromSeconds(75), turbo.Schedule.Cycle);
    }

    [Fact]
    public void NoTableRunsWithoutAGapBetweenRounds()
    {
        // 🔴 §3.3: a gap of nothing would have the client call loadGame on a zero-second timer.
        Assert.All(NumberGameTable.All, table => Assert.True(table.Schedule.Gap > TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new NumberGameSchedule(TimeSpan.FromSeconds(20), TimeSpan.Zero));
    }
}
