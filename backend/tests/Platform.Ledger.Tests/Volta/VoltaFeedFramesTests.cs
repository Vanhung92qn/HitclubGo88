using System.Text.Json;
using Games.Volta.Classic;
using Platform.Infrastructure.Games.Live.Volta;

namespace Platform.Ledger.Tests.Volta;

/// <summary>
/// Reading the provider's frames (docs/HOP-DONG-VOLTA.md §4, §8, §13.4) on the frames it really sent (<see cref="VoltaGoldenFrames"/>): each
/// field the feed keeps, the result written exactly as the rules read it, and anything that is not one of these frames read as nothing.
/// </summary>
public sealed class VoltaFeedFramesTests
{
    private static readonly DateTimeOffset ClassicStart = new(2026, 11, 18, 3, 12, 45, TimeSpan.Zero);

    [Fact]
    public void A_313_match_before_its_start_has_its_teams_start_logos_and_hash_and_no_clip_yet()
    {
        var match = Assert.Single(VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("pre")));

        Assert.Equal(VoltaGoldenFrames.ClassicMatch, match.EventId);
        Assert.Equal(("Portugal", "England"), (match.Home, match.Away));
        Assert.Equal(ClassicStart, match.StartsAt);
        Assert.Equal(0, match.Won);
        Assert.Null(match.VideoLink);
        Assert.Null(match.FinishesAt);
        Assert.StartsWith("https://logo.example/", match.HomeLogo, StringComparison.Ordinal);
        Assert.Matches("^[0-9a-f]{32}$", match.Hash!);
        Assert.Null(match.ResultCode);
    }

    [Fact]
    public void A_313_match_gets_its_clip_at_its_start_and_its_finish_and_result_code_with_its_result()
    {
        var live = Assert.Single(VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("live")));
        Assert.Equal(0, live.Won);
        Assert.EndsWith(".m3u8", live.VideoLink, StringComparison.Ordinal);

        var result = Assert.Single(VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("result")));
        Assert.Equal(2, result.Won);
        Assert.True(result.FinishesAt > ClassicStart);
        // The code the hash is the MD5 of carries the score the client decodes: "_{home,away}_".
        Assert.Contains("_{0,1}_", result.ResultCode, StringComparison.Ordinal);
    }

    [Fact]
    public void The_result_is_written_as_the_rules_read_it()
    {
        var result = Assert.Single(VoltaFeedFrames.ReadClassicCurrent(VoltaGoldenFrames.ClassicData("result")));

        var raw = VoltaFeedFrames.ResultRawOf(result);

        Assert.Equal("Portugal\tEngland\t0\t1", raw);
        var returns = new VoltaClassicRules().Returns(raw!);
        Assert.NotNull(returns);
        Assert.Equal((0, 19_800), (returns[1], returns[2]));
    }

    [Theory]
    [InlineData("active", 0, false, true)]
    [InlineData("finished", 0, false, false)]
    [InlineData("live", 0, true, false)]
    [InlineData("settled", 1, true, false)]
    public void A_325_match_reads_through_its_four_moments(string moment, int won, bool clip, bool headToHead)
    {
        using var frame = JsonDocument.Parse(VoltaGoldenFrames.Balance(moment));

        var match = Assert.Single(VoltaFeedFrames.ReadBalanceSession(frame.RootElement));

        Assert.Equal(VoltaGoldenFrames.BalanceMatch, match.EventId);
        Assert.Equal(("Manchester City", "Paris Saint Germain"), (match.Home, match.Away));
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 3, 12, 4, TimeSpan.Zero), match.StartsAt);
        Assert.Equal(won, match.Won);
        Assert.Equal(clip, match.VideoLink is not null);
        Assert.Equal(headToHead, match.HeadToHeadJson is not null);
        Assert.Null(VoltaFeedFrames.ReadBalanceJackpot(frame.RootElement));
    }

    [Fact]
    public void A_325_result_is_written_as_the_rules_read_it()
    {
        using var frame = JsonDocument.Parse(VoltaGoldenFrames.Balance("settled"));

        Assert.Equal("Manchester City\tParis Saint Germain\t1\t0", VoltaFeedFrames.ResultRawOf(VoltaFeedFrames.ReadBalanceSession(frame.RootElement)[0]));
    }

    [Fact]
    public void The_325_jackpot_frame_is_its_meter_and_reels_and_the_statistics_frame_is_nothing()
    {
        using var jackpot = JsonDocument.Parse(VoltaGoldenFrames.Balance("jackpot"));
        Assert.Equal(new VoltaFeedJackpot(649_414_440, "1,4,3,5,3", false), VoltaFeedFrames.ReadBalanceJackpot(jackpot.RootElement));
        Assert.Empty(VoltaFeedFrames.ReadBalanceSession(jackpot.RootElement));

        using var stats = JsonDocument.Parse(VoltaGoldenFrames.Balance("stats"));
        Assert.Null(VoltaFeedFrames.ReadBalanceJackpot(stats.RootElement));
        Assert.Empty(VoltaFeedFrames.ReadBalanceSession(stats.RootElement));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("""[{"0":2009,"1":"Other","2":[{"8":1,"2":"A","3":"B"}]}]""")]
    [InlineData("""[{"0":2008,"1":"Volta League","2":[{"2":"A","3":"B"}]}]""")]
    [InlineData("""[{"0":2008,"1":"Volta League","2":"not a list"}]""")]
    public void A_313_frame_that_is_not_one_reads_as_nothing(string data) => Assert.Empty(VoltaFeedFrames.ReadClassicCurrent(data));

    [Theory]
    [InlineData("""{"pong":3}""")]
    [InlineData("""[0,3]""")]
    [InlineData("""{"1":4,"3":{"2":5,"3":false,"4":[1,2,3,4]}}""")]
    [InlineData("""{"1":4,"3":{"2":5,"3":false,"4":[1,2,3,4,6]}}""")]
    [InlineData("""{"1":4,"3":{"2":-5,"3":false,"4":[1,2,3,4,5]}}""")]
    [InlineData("""{"1":4,"3":{"2":"649397790","3":false,"4":[1,2,3,4,5]}}""")]
    [InlineData("""{"1":4,"3":{"2":5,"3":false,"4":[1,"2",3,4,5]}}""")]
    [InlineData("""{"1":2,"3":{"1":"Home","2":1000}}""")]
    [InlineData("""{"1":99,"3":{"0":1000}}""")]
    public void A_325_frame_that_is_neither_a_match_nor_a_jackpot_reads_as_nothing(string text)
    {
        using var frame = JsonDocument.Parse(text);
        Assert.Empty(VoltaFeedFrames.ReadBalanceSession(frame.RootElement));
        Assert.Null(VoltaFeedFrames.ReadBalanceJackpot(frame.RootElement));
    }

    [Theory]
    [InlineData("Napoli", "Tottenham", 0)]
    [InlineData("Napoli", "Tottenham", 3)]
    [InlineData("Nap\toli", "Tottenham", 1)]
    [InlineData(" ", "Tottenham", 1)]
    [InlineData("Napoli", "", 2)]
    public void A_match_without_a_result_or_with_names_that_cannot_be_written_has_no_result_to_write(string home, string away, int won) =>
        Assert.Null(VoltaFeedFrames.ResultRawOf(new VoltaFeedEvent(1, home, away, null, null, won, null, null, null, null, null, null)));
}
