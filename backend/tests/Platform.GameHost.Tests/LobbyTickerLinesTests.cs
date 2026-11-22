using Platform.Infrastructure.Lobby;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby ticker's line builder (News &amp; Mail lane, Phase 2a). A pure function: the virtual lines are the same on every host for
/// the same minute and name pool, the real jackpot pops lead in the store's order (newest first — "vừa"), a pop's game_id is a jackpot
/// CODE mapped to a game name (an unknown code is dropped, never shown as "game"), a virtual jackpot line never names a game with no
/// jackpot, there is no emoji, and the whole set is capped.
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
    public void Real_pops_lead_in_the_stores_order_newest_first_not_biggest()
    {
        // The store gives pops newest first; a smaller-but-newer pop leads a bigger older one ("vừa").
        var pops = new LobbyTickerPop[]
        {
            new(14, 120_000_000),    // Xóc Đĩa — newest
            new(507, 2_000_000_000), // Rồng Hổ — older, bigger
        };
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 200, Names, pops, Options);

        Assert.StartsWith("Hũ Xóc Đĩa vừa nổ 120 triệu!", lines[0]);
        Assert.StartsWith("Hũ Rồng Hổ vừa nổ 2 tỷ!", lines[1]);
    }

    [Fact]
    public void An_unknown_jackpot_code_is_dropped_and_a_below_threshold_pop_is_not_shown()
    {
        var pops = new LobbyTickerPop[]
        {
            new(99999, 2_000_000_000), // not a known jackpot code — dropped, never "Hũ game"
            new(16, 40_000_000),       // below the 50M threshold
            new(506, 500_000_000),     // Sun Phụng — shown
        };
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 200, Names, pops, Options);

        Assert.StartsWith("Hũ Sun Phụng vừa nổ 500 triệu!", lines[0]);
        Assert.DoesNotContain(lines, line => line.StartsWith("Hũ game", StringComparison.Ordinal));
        Assert.Equal(1, lines.Count(line => line.StartsWith("Hũ ", StringComparison.Ordinal)));
        Assert.True(lines.Count(line => line.StartsWith("Hũ ", StringComparison.Ordinal)) <= Options.MostRealLines);
    }

    [Fact]
    public void A_virtual_jackpot_line_never_names_a_game_with_no_jackpot()
    {
        // Over many minutes, no "nổ hũ … tại Baccarat" (the owner chose Baccarat has no jackpot), nor Tài Xỉu / Sicbo.
        for (long minute = 0; minute < 400; minute++)
        {
            foreach (var line in LobbyTickerLines.Build(new DateOnly(2026, 11, 23), minute, Names, [], Options))
            {
                if (line.Contains("nổ hũ", StringComparison.Ordinal))
                {
                    Assert.DoesNotContain("Baccarat", line, StringComparison.Ordinal);
                    Assert.DoesNotContain("Tài Xỉu", line, StringComparison.Ordinal);
                    Assert.DoesNotContain("Sicbo", line, StringComparison.Ordinal);
                }
            }
        }
    }

    [Fact]
    public void No_line_has_an_emoji()
    {
        for (long minute = 0; minute < 100; minute++)
        {
            foreach (var line in LobbyTickerLines.Build(new DateOnly(2026, 11, 23), minute, Names, [new(14, 2_000_000_000)], Options))
            {
                Assert.All(line, ch => Assert.True(ch <= '￿' && !char.IsSurrogate(ch), $"non-BMP/emoji char in: {line}"));
                Assert.DoesNotContain("🔥", line, StringComparison.Ordinal);
                Assert.DoesNotContain("💥", line, StringComparison.Ordinal);
                Assert.DoesNotContain("🎉", line, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void With_no_names_only_the_real_pops_show()
    {
        var lines = LobbyTickerLines.Build(new DateOnly(2026, 11, 23), 200, [], [new(501, 500_000_000)], Options);
        Assert.Single(lines);
        Assert.StartsWith("Hũ Sun Rồng vừa nổ 500 triệu!", lines[0]);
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
        Assert.All(lines, line => Assert.Contains(" vừa ", line, StringComparison.Ordinal));
    }
}
