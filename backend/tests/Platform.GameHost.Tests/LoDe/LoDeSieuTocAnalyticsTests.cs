using Games.LoDe;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.Ledger.Tests.LoDe;

namespace Platform.GameHost.Tests.LoDe;

/// <summary>
/// The numbers' statistics (LoDeSieuTocAnalytics; docs/HOP-DONG-LO-DE.md §2.9) on sheets whose lô are counted by hand here.
/// The 28 October sheet's lô (last two digits of its 27 prizes) are 75 90 31 68 39 73 08 41 27 88 48 83 50 61 28 17 85 52 75 61
/// 01 97 49 58 30 05 41: 75, 61 and 41 twice, 21 others once.
/// </summary>
public sealed class LoDeSieuTocAnalyticsTests
{
    [Fact]
    public void A_number_counts_every_prize_it_comes_out_in_and_its_change_is_against_as_many_draws_before()
    {
        // Counted: the two newest (the 28 October sheet twice); compared with: the two before (one sheet of all 00s, one of the 28th).
        var zeros = Zeros();
        var stats = LoDeSieuTocAnalytics.Count([LoDeWorld.North28Oct2026, LoDeWorld.North28Oct2026, zeros, LoDeWorld.North28Oct2026], 2, 10);

        // 75, 61 and 41: twice a sheet, four times in the two counted; twice in the two before (the 28th's sheet once).
        Assert.Equal(
            ["41:4:+2", "61:4:+2", "75:4:+2", "01:2:+1", "05:2:+1", "08:2:+1", "17:2:+1", "27:2:+1", "28:2:+1", "30:2:+1"],
            stats.Most.Select(Show));
        // The least: the once-a-sheet numbers, by number. 00 never came out in the counted draws: no count, it is "Chưa Về".
        Assert.Equal("01:2:+1", Show(stats.Least[0]));
        Assert.DoesNotContain(stats.Least, count => count.Number == "00");
        Assert.All(stats.Least, count => Assert.True(count.Appearances > 0));
    }

    [Fact]
    public void Chua_ve_counts_the_draws_gone_by_since_a_number_came_out_and_all_of_them_when_it_never_did()
    {
        // Newest first: all 00s, then the 28th's sheet, then all 00s. 41 last came out one draw ago; 99 never in the three.
        var zeros = Zeros();
        var stats = LoDeSieuTocAnalytics.Count([zeros, LoDeWorld.North28Oct2026, zeros], 3, 100);

        var gaps = stats.LongestOut.ToDictionary(gap => gap.Number, gap => gap.DrawsSince);
        Assert.Equal(3, gaps["99"]);
        Assert.Equal(1, gaps["41"]);
        Assert.False(gaps.ContainsKey("00"), "00 came out in the newest draw: no draw has gone by since");
        Assert.Equal("02", stats.LongestOut[0].Number);
        Assert.Equal(3, stats.LongestOut[0].DrawsSince);
    }

    [Fact]
    public void With_no_draw_counted_every_list_is_empty()
    {
        var stats = LoDeSieuTocAnalytics.Count([], 100, 10);

        Assert.Empty(stats.LongestOut);
        Assert.Empty(stats.Most);
        Assert.Empty(stats.Least);
    }

    private static string Show(LoDeSieuTocAnalytics.NumberCount count) =>
        $"{count.Number}:{count.Appearances}:{(count.Change >= 0 ? "+" : string.Empty)}{count.Change}";

    /// <summary>A North sheet whose every prize ends in 00.</summary>
    private static PrizeSheet Zeros() =>
        new(SheetLayout.North, [.. SheetLayout.North.Tiers.SelectMany(tier => Enumerable.Repeat(new string('0', tier.Digits), tier.Count))]);
}
