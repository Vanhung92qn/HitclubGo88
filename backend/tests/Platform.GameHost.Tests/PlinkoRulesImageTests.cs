using System.Text.Json;
using Games.Plinko;

namespace Platform.GameHost.Tests;

/// <summary>
/// Plinko 608's remote FAQ page (docs/cong/go88/HOP-DONG-PLINKO.md §16): its text and numbers live in tools/faq-images/plinko.json,
/// tools/faq-images/render.mjs draws it. Here: every number in it is what the code does — the bet levels, the ball counts, the board's
/// multipliers, the Spin Bonus bar's thresholds, the wheel's slices, the mini game's ball counts, the jackpot's seed and share, and the
/// Thử Vận May meter — and the multipliers the page lists are, in that order, the board's bins and the wheel's paying slices. Every
/// line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class PlinkoRulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("plinko");

    /// <summary>The example the page works through: one spin of the smallest ball count at a middle bet level.</summary>
    private const long ExampleStake = 1_000;

    [Fact]
    public void Every_number_in_the_image_is_what_the_code_does()
    {
        var levels = PlinkoGame.BetLevels;
        var balls = PlinkoGame.BallCounts;
        var paying = PayingSlices();

        var pinned = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["betLeast"] = levels[0],
            ["betMost"] = levels[^1],
            ["ballsLeast"] = balls[0],
            ["ballsMid"] = balls[1],
            ["ballsMost"] = balls[2],
            ["bins"] = Board.Bins,
            ["pay1"] = Board.PayBpOf(1),
            ["pay2"] = Board.PayBpOf(2),
            ["pay3"] = Board.PayBpOf(3),
            ["pay4"] = Board.PayBpOf(4),
            ["pay5"] = Board.PayBpOf(5),
            ["pay6"] = Board.PayBpOf(6),
            ["pay7"] = Board.PayBpOf(7),
            ["bar10"] = LuckyWheel.BarThreshold(balls[0]),
            ["bar30"] = LuckyWheel.BarThreshold(balls[1]),
            ["bar60"] = LuckyWheel.BarThreshold(balls[2]),
            ["wheel1"] = paying[0],
            ["wheel2"] = paying[1],
            ["wheel3"] = paying[2],
            ["wheel4"] = paying[3],
            ["wheel5"] = paying[4],
            ["wheel6"] = paying[5],
            ["wheel7"] = paying[6],
            ["miniLeast"] = MiniGameRules.WheelBallCounts[0],
            ["miniMost"] = MiniGameRules.WheelBallCounts[^1],
            ["jackpotSeed"] = PlinkoGame.JackpotSeedStakes,
            ["jackpotBp"] = PlinkoGame.JackpotContributionBp,
            ["meterTotal"] = Meter.Total,
            ["meterLeast"] = LeastMeterPercent(),
            ["exampleStake"] = ExampleStake,
            ["exampleBalls"] = balls[0],
            ["exampleTotalBet"] = PlinkoGame.TotalBet(ExampleStake, balls[0]),
            ["examplePay"] = Board.Pay(6, ExampleStake),
        };

        // Every number of the image, and only those: one added to it without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));

        // The example is a spin a player can make, and the bet level the page names is one of the game's.
        Assert.True(PlinkoGame.IsBetLevel(ExampleStake));
        Assert.True(PlinkoGame.IsBallCount(balls[0]));

        // The button the page describes turns on at that percentage of the meter and not a point before it.
        Assert.True(Meter.CanTry((int)(Meter.Total * pinned["meterLeast"] / 100)));
        Assert.False(Meter.CanTry((int)(Meter.Total * pinned["meterLeast"] / 100) - 1));

        // Seen: the board and the wheel were read whole (an empty one would pin nothing).
        Assert.Equal(8, Board.Steps);
        Assert.Equal(8, LuckyWheel.MainGame.Count);
    }

    [Fact]
    public void The_multipliers_the_page_lists_are_the_board_s_bins_and_the_wheel_s_slices()
    {
        var bins = Listed("table", "Từ giữa ra hai bên:");
        var wheel = Listed("wheel", "Ô vòng quay:");

        Assert.Equal([.. Enumerable.Range(1, Board.Steps - 1).Select(step => (long)Board.PayBpOf(step))], bins);
        Assert.Equal(PayingSlices(), wheel);
    }

    /// <summary>What the main wheel's paying slices pay, smallest first: BONUS pays nothing and is not one of them.</summary>
    private static List<long> PayingSlices() =>
        [.. LuckyWheel.MainGame.Where(slice => slice.PayBp != LuckyWheel.BonusBp).Select(slice => (long)slice.PayBp).Order()];

    /// <summary>The percentage of the meter from which the Thử Vận May button turns on.</summary>
    private static long LeastMeterPercent() => Enumerable.Range(0, 101).First(percent => Meter.CanTry(Meter.Total * percent / 100));

    /// <summary>The numbers a line of the page lists, in the order it lists them: the marks it fills, as the manifest holds them.</summary>
    private static List<long> Listed(string section, string starts)
    {
        var lines = Manifest.GetProperty("sections").GetProperty(section).GetProperty("lines").EnumerateArray()
            .Select(line => line.GetProperty("text").GetString()!).ToList();
        var line = Assert.Single(lines, text => text.StartsWith(starts, StringComparison.Ordinal));
        return [.. line.Split(':')[1].Split('·').Select(part => Number(part.Trim().Trim('*').TrimEnd('.', '*').TrimStart('x', '$', '{').Split('|')[0].TrimEnd('}')))];
    }

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}
