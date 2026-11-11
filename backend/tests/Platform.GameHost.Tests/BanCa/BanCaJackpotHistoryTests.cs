using Platform.GameHost.Games.BanCa;
using Platform.Infrastructure.Games.BanCa;

namespace Platform.GameHost.Tests.BanCa;

/// <summary>
/// The jackpot history's page with the virtual pops among the real ones (BanCaRest.Merge, docs/THIET-KE-BAN-CA.md §12.3): newest first
/// by time whichever they are, the page cut from both, the total counting both; the virtual ones filtered by level as the real ones are.
/// </summary>
public sealed class BanCaJackpotHistoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);

    private static BanCaPopLine Line(string name, int minutesAgo, long bet = 1_000) => new(Now.AddMinutes(-minutesAgo), name, bet, 50_000_000);

    [Fact]
    public void Real_and_virtual_pops_are_one_history_by_time()
    {
        // The real pops' first from + size, newest first, and how many in all; the virtual ones newest first.
        var real = new BanCaPopPage(3, [Line("real-1", 5), Line("real-2", 50), Line("real-3", 500)]);
        IReadOnlyList<BanCaPopLine> invented = [Line("virtual-1", 20), Line("virtual-2", 100), Line("virtual-3", 1_000)];

        var first = BanCaRest.Merge(real, invented, 0, 5);
        Assert.Equal(6, first.Total);
        Assert.Equal(["real-1", "virtual-1", "real-2", "virtual-2", "real-3"], first.Lines.Select(line => line.DisplayName));

        var second = BanCaRest.Merge(real, invented, 5, 5);
        Assert.Equal(6, second.Total);
        Assert.Equal(["virtual-3"], second.Lines.Select(line => line.DisplayName));
        Assert.Empty(BanCaRest.Merge(real, invented, 10, 5).Lines);
    }

    [Fact]
    public void Without_real_pops_the_virtual_ones_make_the_pages()
    {
        IReadOnlyList<BanCaPopLine> invented = [.. Enumerable.Range(1, 12).Select(i => Line($"v{i}", i * 60))];

        var page = BanCaRest.Merge(new BanCaPopPage(0, []), invented, 10, 5);
        Assert.Equal(12, page.Total);
        Assert.Equal(["v11", "v12"], page.Lines.Select(line => line.DisplayName));
    }

    [Fact]
    public void The_virtual_pops_are_filtered_by_the_levels_named()
    {
        IReadOnlyList<BanCaPopLine> invented = [Line("a", 1, 1_000), Line("b", 2, 5_000), Line("c", 3, 1_000_000)];

        Assert.Same(invented, BanCaRest.Filtered(invented, []));
        Assert.Equal(["a", "c"], BanCaRest.Filtered(invented, [1_000, 1_000_000, 2_000]).Select(line => line.DisplayName));
        Assert.Empty(BanCaRest.Filtered(invented, [2_000]));
    }
}
