namespace Games.Xeng.Tests;

public sealed class RoundResultTests
{
    private static int CellOf(SymbolKind kind) => Ring.CellsOf(kind)[0];

    [Fact]
    public void A_plain_stop_lights_itself()
    {
        var result = RoundResult.Of(9, [13]);
        Assert.False(result.IsLucky);
        Assert.False(result.IsJackpot);
        Assert.Equal([13], result.LitCells);
        Assert.Equal(13, result.Rest);
        Assert.Equal(ScoreSide.Big, result.Side);
        Assert.Equal([SymbolKind.Apple], result.Kinds);
    }

    [Fact]
    public void Jackpot_lights_no_picture_of_its_own()
    {
        var result = RoundResult.Of(7, [Ring.JackpotCell]);
        Assert.True(result.IsJackpot);
        Assert.Empty(result.LitCells);
    }

    [Fact]
    public void Lucky_lights_its_picks_and_rests_on_the_last()
    {
        var result = RoundResult.Of(4, [Ring.LuckyCell, 2, 17, 6]);
        Assert.True(result.IsLucky);
        Assert.Equal([2, 17, 6], result.Picks);
        Assert.Equal([2, 17, 6], result.LitCells);
        Assert.Equal(6, result.Rest);
        Assert.Equal(RoundResult.Of(4, [Ring.LuckyCell, 2, 17, 6]), result);
    }

    public static TheoryData<int, int[]> Broken => new()
    {
        { 0, [13] },
        { 14, [13] },
        { 5, [] },
        { 5, [25] },
        { 5, [0] },
        { 5, [Ring.LuckyCell] }, // LUCKY with no pick
        { 5, [Ring.LuckyCell, 2] }, // one pick
        { 5, [Ring.LuckyCell, 1, 2, 3, 4] }, // four picks
        { 5, [13, 2, 3] }, // picks without LUCKY
        { 5, [Ring.LuckyCell, Ring.JackpotCell, 2] }, // a pick on JACKPOT
        { 5, [Ring.LuckyCell, 2, Ring.LuckyCell] }, // a pick on LUCKY
        { 5, [Ring.LuckyCell, 13, 22] }, // the apple twice (two cells, one picture)
        { 5, [Ring.LuckyCell, 13, 13] }, // a cell twice
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void A_result_against_the_rules_cannot_be_built(int score, int[] cells) =>
        Assert.ThrowsAny<ArgumentException>(() => RoundResult.Of(score, cells));

    [Fact]
    public void Lucky_may_light_a_fruit_and_its_small_picture()
    {
        var result = RoundResult.Of(5, [Ring.LuckyCell, CellOf(SymbolKind.Apple), CellOf(SymbolKind.AppleX3)]);
        Assert.Equal(2, result.Picks.Count);
    }
}
