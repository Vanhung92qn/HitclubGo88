using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby ticker's line builder (News &amp; Mail lane, Phase 2a). A pure function: the virtual lines are the same on every host for
/// the same minute and name pool, the real jackpot pops lead (biggest first, at or above the threshold), the whole set is capped in
/// count and length, and a minute with no names still shows its real pops.
/// </summary>
public sealed class LobbyTickerLinesTests
{
    private static readonly LobbyTickerOptions Options = new();

    private static readonly string[] Names = Enumerable.Range(1, 200).Select(i => $"nguoichoi{i}").ToArray();

    [Fact]
    public void The_same_minute_and_names_build_the_same_lines_on_every_host()
    {
        var day = new DateOnly(2026, 11, 23);
        var a = LobbyTickerLines.Build(day, 540, Names, [], Options);
        var b = LobbyTickerLines.Build(day, 540, Names, [], Options);
        Assert.Equal(a, b);
        Assert.NotEmpty(a);
    }

    [Fact]
    public void A_different_minute_builds_a_different_set()
    {
        var day = new DateOnly(2026, 11, 23);
        Assert.NotEqual(LobbyTickerLines.Build(day, 540, Names, [], Options), LobbyTickerLines.Build(day, 541, Names, [], Options));
    }

    [Fact]
    public void The_set_is_capped_in_count_and_line_length()
    {
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 100, Names, [], Options);
        Assert.True(lines.Count <= Options.MostLines);
        Assert.All(lines, line => Assert.True(line.Length <= Options.MostLineLength));
    }

    [Fact]
    public void Real_pops_lead_biggest_first_and_only_at_or_above_the_threshold()
    {
        var pops = new LobbyTickerPop[]
        {
            new(501, 2_000_000_000), // Sun Rồng, 2 tỷ
            new(415, 40_000_000),    // below the 50M threshold — not shown
            new(507, 120_000_000),   // Rồng Hổ
        };
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 200, Names, pops, Options);

        Assert.StartsWith("🔥 Hũ Sun Rồng vừa nổ 2 tỷ!", lines[0]);
        Assert.StartsWith("🔥 Hũ Rồng Hổ vừa nổ 120 triệu!", lines[1]);
        Assert.DoesNotContain(lines, line => line.Contains("40", StringComparison.Ordinal) && line.Contains("🔥", StringComparison.Ordinal));
        // At most MostRealLines real lines; the rest virtual, so the set is still mostly virtual.
        Assert.True(lines.Count(line => line.StartsWith("🔥", StringComparison.Ordinal)) <= Options.MostRealLines);
        Assert.Equal(Options.MostLines, lines.Count);
    }

    [Fact]
    public void With_no_names_only_the_real_pops_show()
    {
        var pops = new LobbyTickerPop[] { new(501, 500_000_000) };
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 200, [], pops, Options);
        Assert.Single(lines);
        Assert.StartsWith("🔥", lines[0]);
    }

    [Fact]
    public void With_no_names_and_no_pops_the_set_is_empty_not_a_crash()
    {
        Assert.Empty(LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 200, [], [], Options));
    }

    [Fact]
    public void The_virtual_lines_fill_to_the_cap_when_names_are_plenty()
    {
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 7, Names, [], Options);
        Assert.Equal(Options.MostLines, lines.Count);
        Assert.All(lines, line => Assert.True(line.StartsWith("🎉", StringComparison.Ordinal) || line.StartsWith("💥", StringComparison.Ordinal)));
    }
}
