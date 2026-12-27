using Games.Plinko;

namespace Games.Plinko.Tests;

/// <summary>
/// The board and the wheels as tables: what the client's art prints, what the client can draw, and what the rates pay whole.
/// </summary>
public sealed class PlinkoPaytableTests
{
    [Fact]
    public void BoardHasTheFifteenBinsTheArtPrints()
    {
        // subgames/plinko/Spines/PLINKO/PLINKO.json: hs02, hs05, hs2, hs6, hs25, hs150, hs1000, each _left and _right; the
        // middle bin is Spinbonus. Plinko.fire's PlinkoBin components carry idBin 1-14 with those animations.
        Assert.Equal(Board.Steps, Board.Multipliers.Count);
        Assert.Equal<decimal[]>([0m, 0.2m, 0.5m, 2m, 6m, 25m, 150m, 1000m], [.. Board.Multipliers]);
        Assert.Equal(Board.Bins, 1 + (2 * (Board.Steps - 1)));
    }

    [Fact]
    public void BinWeightsAddUpToTheWholeBoard()
    {
        var total = Enumerable.Range(Board.Middle, Board.Steps).Sum(Board.WeightOf);
        Assert.Equal(Board.WeightTotal, total);
    }

    [Fact]
    public void ABinIsNeverLikelierThanTheOneNearerTheMiddle()
    {
        // The board must still look like a Plinko board: one bin's chance never steps up as it goes out.
        for (var step = Board.Middle + 1; step < Board.Steps; step++)
        {
            Assert.True(
                Board.BinWeightOf(step) < Board.BinWeightOf(step - 1),
                $"The bin {step} steps out is likelier than the one {step - 1} steps out.");
        }
    }

    [Fact]
    public void EveryBinPaysEveryBetLevelWhole()
    {
        foreach (var stake in PlinkoGame.BetLevels)
        {
            for (var step = Board.Middle; step < Board.Steps; step++)
            {
                var pay = Board.Pay(step, stake);
                Assert.Equal(pay * PayRates.Scale, stake * Board.PayBpOf(step));
            }
        }
    }

    [Fact]
    public void EveryWheelSliceIsOneTheClientCanStopOn()
    {
        // PlinkoWheel.ts:59-99 and 143-177: a multiplier with no animation leaves the wheel spinning for ever.
        Assert.All(LuckyWheel.MainGame, slice => Assert.True(LuckyWheel.IsDrawable(slice.PayBp, mainGame: true), $"The main wheel has a slice {slice.PayBp} the client cannot stop on."));
        Assert.All(LuckyWheel.MiniGame, slice => Assert.True(LuckyWheel.IsDrawable(slice.PayBp, mainGame: false), $"The mini game wheel has a slice {slice.PayBp} the client cannot stop on."));
    }

    [Fact]
    public void OnlyTheMainWheelOpensTheMiniGame()
    {
        // The mini game's own wheel has no BONUS animation: a zero there would hang the level.
        Assert.Contains(LuckyWheel.MainGame, slice => slice.PayBp == LuckyWheel.BonusBp);
        Assert.DoesNotContain(LuckyWheel.MiniGame, slice => slice.PayBp == LuckyWheel.BonusBp);
        Assert.False(LuckyWheel.IsDrawable(LuckyWheel.BonusBp, mainGame: false));
    }

    [Fact]
    public void EveryWheelSlicePaysEveryBetLevelWhole()
    {
        foreach (var stake in PlinkoGame.BetLevels)
        {
            foreach (var slice in LuckyWheel.MainGame.Concat(LuckyWheel.MiniGame))
            {
                var pay = LuckyWheel.Pay(slice, stake);
                Assert.Equal(pay * PayRates.Scale, stake * (slice.PayBp == LuckyWheel.BonusBp ? 0 : slice.PayBp));
            }
        }
    }

    [Theory]
    [InlineData(10, 5)]
    [InlineData(30, 10)]
    [InlineData(60, 16)]
    public void TheBarsPartsAddUpToExactlyOneBar(int balls, int threshold)
    {
        Assert.Equal(threshold, LuckyWheel.BarThreshold(balls));

        // Every ball of the spin in the middle bin: the first `threshold` of them must fill the bar to the last part in a
        // billion, or the client's bar stops short of its "full" mark (PlinkoCommon.ts:282, >= .9999999).
        var spin = PlinkoRules.Spin(new FixedRandom(0), PlinkoGame.BetLevels[0], balls, new SpinLevers([.. Enumerable.Repeat(Board.Middle, balls)], 0));
        Assert.Equal(1_000_000_000, spin.Falls.Take(threshold).Sum(fall => fall.BarChargePpb));
        Assert.All(spin.Falls.Skip(threshold), fall => Assert.Equal(0, fall.BarChargePpb));
    }

    [Fact]
    public void OnlyAMiddleBallChargesTheBar()
    {
        var spin = PlinkoRules.Spin(new FixedRandom(0), 1_000, 10, new SpinLevers([0, 1, 0, 2, 0, 3, 0, 7, 0, 5], 0));
        Assert.All(spin.Falls, fall => Assert.True(fall.Step == Board.Middle || fall.BarChargePpb == 0, "A ball outside the middle bin charged the Spin Bonus bar."));
    }
}
