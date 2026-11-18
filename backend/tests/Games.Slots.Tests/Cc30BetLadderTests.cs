using Games.Slots.Cc30;

namespace Games.Slots.Tests;

/// <summary>
/// The family's bet keys (docs/THIET-KE-SLOT-CC30-RESPIN.md §4 L2): the client keys a bet level by the first character of its mb
/// entry (Director.ts:404-416), so the tenth level is "a" — Bí Ngô's BETS (Config9801.ts), Frankenstein's and Momotaro's recorded mb.
/// </summary>
public sealed class Cc30BetLadderTests
{
    // Bí Ngô's ladder (BETS 1:1500 … a:1500000, Config9801.ts:27-38): a line bet of 100 to 100,000 at ten levels, fifteen lines, one
    // extra level keyed "0" (EXTRA_BETS {0: 1}).
    private static readonly BetLadder Ten = new([100, 200, 400, 1_000, 2_000, 4_000, 10_000, 20_000, 40_000, 100_000], [15], firstExtraKey: 0);

    [Fact]
    public void A_bet_level_is_keyed_1_to_9_then_a()
    {
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9", "a"], Enumerable.Range(1, BetLadder.MostBetLevels).Select(BetLadder.KeyOf));
        Assert.Equal(Enumerable.Range(1, 10).Cast<int?>(), "123456789a".Select(BetLadder.LevelOf));
        Assert.Null(BetLadder.LevelOf('0'));
        Assert.Null(BetLadder.LevelOf('b'));
        Assert.Null(BetLadder.LevelOf('A'));
        Assert.Throws<ArgumentOutOfRangeException>(() => BetLadder.KeyOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BetLadder.KeyOf(11));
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
    public void A_ladder_has_at_most_ten_bet_levels_and_nine_extra_levels()
    {
        Assert.Throws<ArgumentException>(() => new BetLadder([.. Enumerable.Range(1, 11).Select(level => (long)level)], [15]));
        Assert.Throws<ArgumentException>(() => new BetLadder([1], [.. Enumerable.Range(1, 10)]));
        Assert.Equal(9, new BetLadder([1], [.. Enumerable.Range(1, 9)]).ExtraCoins.Count);
    }
}
