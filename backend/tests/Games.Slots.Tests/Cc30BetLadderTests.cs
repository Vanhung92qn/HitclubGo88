using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The family's bet keys (docs/HOP-DONG-SLOT-CC30.md §4): the client keys a bet level by the first character of its mb
/// entry (Director.ts:404-416), so the tenth level is "a" — Bí Ngô's BETS (Config9801.ts), Frankenstein's and Momotaro's recorded mb —
/// and the eleventh is "b" — Hắc Thoại Ngộ Không's STEPS (Config9831.js:83-95) and its recorded trialJpl (9831_b_GRAND).
/// </summary>
public sealed class Cc30BetLadderTests
{
    // Bí Ngô's ladder (BETS 1:1500 … a:1500000, Config9801.ts:27-38): a line bet of 100 to 100,000 at ten levels, fifteen lines, one
    // extra level keyed "0" (EXTRA_BETS {0: 1}).
    private static readonly BetLadder Ten = new([100, 200, 400, 1_000, 2_000, 4_000, 10_000, 20_000, 40_000, 100_000], [15], firstExtraKey: 0);

    // Hắc Thoại Ngộ Không's ladder (STEPS 1:1000 … b:1000000, Config9831.js:83-95; the coin prices its rule page names,
    // Sprites/9831_Info_5.png): a coin of 20 to 20,000 at eleven levels, fifty coins a spin, one extra level keyed "0"
    // (EXTRA_BET_STEPS [0], EXTRA_STEPS {0: 0}).
    private static readonly BetLadder Eleven = new(
        [20, 40, 60, 100, 200, 400, 600, 1_000, 2_000, 10_000, 20_000], [50], firstExtraKey: 0);

    [Fact]
    public void A_bet_level_is_keyed_1_to_9_then_a_then_b()
    {
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9", "a", "b"], Enumerable.Range(1, BetLadder.MostBetLevels).Select(BetLadder.KeyOf));
        Assert.Equal(Enumerable.Range(1, 11).Cast<int?>(), "123456789ab".Select(BetLadder.LevelOf));
        Assert.Null(BetLadder.LevelOf('0'));
        Assert.Null(BetLadder.LevelOf('c'));
        Assert.Null(BetLadder.LevelOf('A'));
        Assert.Null(BetLadder.LevelOf('B'));
        Assert.Throws<ArgumentOutOfRangeException>(() => BetLadder.KeyOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BetLadder.KeyOf(12));
    }

    [Fact]
    public void A_ladder_of_ten_levels_names_its_tenth_a0_and_reads_it_back()
    {
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0"], Ten.All.Select(bet => bet.Id));
        var top = Ten.Of("a0")!.Value;
        Assert.Equal((10, 0, 100_000L, 1_500_000L), (top.BetLevel, top.ExtraLevel, top.Coin, top.TotalBet));
        Assert.Equal(Ten.All, Ten.All.Select(bet => Ten.Of(bet.Id)!.Value));

        // "10" is level 1 with extra level 0 — never the tenth; a key past the ladder names nothing.
        Assert.Equal(1, Ten.Of("10")!.Value.BetLevel);
        Assert.Null(Ten.Of("b0"));
        Assert.Null(Ten.Of("a1"));
        Assert.Null(Ten.Of("a"));
        Assert.Null(Ten.Of("a00"));
    }

    [Fact]
    public void A_ladder_of_eleven_levels_names_its_eleventh_b0_and_reads_it_back()
    {
        Assert.Equal(["10", "20", "30", "40", "50", "60", "70", "80", "90", "a0", "b0"], Eleven.All.Select(bet => bet.Id));
        var top = Eleven.Of("b0")!.Value;
        Assert.Equal((11, 0, 20_000L, 1_000_000L), (top.BetLevel, top.ExtraLevel, top.Coin, top.TotalBet));
        Assert.Equal(Eleven.All, Eleven.All.Select(bet => Eleven.Of(bet.Id)!.Value));

        // Every STEPS entry of Config9831.js:83-95, in order: the ladder prices a spin exactly as the client does.
        Assert.Equal(
            [1_000L, 2_000, 3_000, 5_000, 10_000, 20_000, 30_000, 50_000, 100_000, 500_000, 1_000_000],
            Eleven.All.Select(bet => bet.TotalBet));

        Assert.Null(Eleven.Of("c0"));
        Assert.Null(Eleven.Of("b1"));
    }

    [Fact]
    public void A_ladder_has_at_most_eleven_bet_levels_and_nine_extra_levels()
    {
        Assert.Throws<ArgumentException>(() => new BetLadder([.. Enumerable.Range(1, 12).Select(level => (long)level)], [15]));
        Assert.Throws<ArgumentException>(() => new BetLadder([1], [.. Enumerable.Range(1, 10)]));
        Assert.Equal(11, new BetLadder([.. Enumerable.Range(1, 11).Select(level => (long)level)], [15]).Coins.Count);
        Assert.Equal(9, new BetLadder([1], [.. Enumerable.Range(1, 9)]).ExtraCoins.Count);
    }
}
