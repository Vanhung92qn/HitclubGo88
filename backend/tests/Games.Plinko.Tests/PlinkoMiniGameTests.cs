using Games.Plinko;

namespace Games.Plinko.Tests;

/// <summary>
/// The mini game as the client can play it. 🔴 Everything here guards one failure the player cannot get out of: a level the
/// client has no free-ball animation for leaves its wheel without a stopping animation, so the complete listener never fires and
/// the mini game stands still for ever (PlinkoWheel.ts:101-141, PlinkoMiniGameController.ts:314-338).
/// </summary>
public sealed class PlinkoMiniGameTests
{
    [Fact]
    public void Every_round_the_rules_can_draw_is_one_the_client_can_play()
    {
        var random = new SeededSource(20261227);
        var seen = new HashSet<(int Level, int Balls)>();
        for (var round = 0; round < 200_000; round++)
        {
            var visit = MiniGameRules.Draw(random, PlinkoGame.BetLevels[0]);
            foreach (var game in new[] { visit.First, visit.Second })
            {
                if (game is null)
                {
                    continue;
                }

                Assert.InRange(game.Levels.Count, 1, 2);
                for (var index = 0; index < game.Levels.Count; index++)
                {
                    var level = game.Levels[index];
                    Assert.Equal(index, level.Level);
                    Assert.Equal(level.Balls, level.Falls.Count);
                    Assert.True(
                        MiniGameRules.IsDrawableBallCount(level.Level, level.Balls),
                        $"A level {level.Level} of {level.Balls} balls has no free-ball animation: {level.Balls} / {1 << level.Level} is not a slice of the wheel.");
                    Assert.True(level.Wheel is null || LuckyWheel.IsDrawable(level.Wheel.Value.PayBp, mainGame: false));

                    // Only the last level may pop, and a pop ends the round.
                    Assert.True(!level.Jackpot || index == game.Levels.Count - 1);
                    seen.Add((level.Level, level.Balls));
                }
            }
        }

        // Every count the rules can draw was drawn, so the check above saw them all: nine at level 0, four at level 1.
        Assert.Equal(13, seen.Count);
        Assert.All(seen, pair => Assert.Contains(pair.Balls / (1 << pair.Level), MiniGameRules.WheelBallCounts));
    }

    [Fact]
    public void A_count_the_wheel_cannot_stop_on_is_refused()
    {
        // The rule itself, shown on the counts that matter: level 1 doubles, so 20 balls at level 1 would spin the wheel to 10.
        Assert.True(MiniGameRules.IsDrawableBallCount(0, 20));
        Assert.True(MiniGameRules.IsDrawableBallCount(0, 100));
        Assert.False(MiniGameRules.IsDrawableBallCount(0, 10));
        Assert.False(MiniGameRules.IsDrawableBallCount(0, 25));
        Assert.False(MiniGameRules.IsDrawableBallCount(0, 110));
        Assert.False(MiniGameRules.IsDrawableBallCount(1, 20));
        Assert.True(MiniGameRules.IsDrawableBallCount(1, 40));
        Assert.False(MiniGameRules.IsDrawableBallCount(1, 50));
        Assert.True(MiniGameRules.IsDrawableBallCount(2, 80));
    }

    [Fact]
    public void A_levels_ring_fills_on_its_own_balls()
    {
        // The client counts p against the level's tP (PlinkoMiniGameController.ts:303-309): a tP the balls cannot reach leaves
        // the ring short, and one they pass fills it early.
        var random = new SeededSource(7);
        for (var round = 0; round < 2_000; round++)
        {
            foreach (var level in MiniGameRules.Draw(random, 1_000).First.Levels)
            {
                Assert.Equal(level.MeterTotal, level.Falls.Sum(fall => fall.MeterPoints));
                Assert.True(level.MeterTotal >= 1);
            }
        }
    }

    [Fact]
    public void A_level_with_a_wheel_fills_the_bar_to_the_last_part()
    {
        var random = new SeededSource(11);
        var withWheel = 0;
        var without = 0;
        for (var round = 0; round < 2_000 && (withWheel < 20 || without < 20); round++)
        {
            foreach (var level in MiniGameRules.Draw(random, 1_000).First.Levels)
            {
                var charged = level.Falls.Sum(fall => (long)fall.BarChargePpb);
                if (level.Wheel is null)
                {
                    without++;
                    Assert.Equal(0, charged);
                }
                else
                {
                    withWheel++;
                    Assert.Equal(1_000_000_000L, charged);
                }
            }
        }

        Assert.True(withWheel >= 20 && without >= 20, "The run saw too few levels to tell the two apart.");
    }
}
