using System.Collections.Immutable;
using Games.SunRong;
using Platform.GameHost.Games.SunRong;
using Platform.Infrastructure.Games.SunRong;
using Platform.Protocol.SunRong;

namespace Platform.GameHost.Tests;

/// <summary>
/// The soi cầu a table shows (SunRongNarrator.ResultsFor): a zone still owed a result's own line gets the soi cầu without that round,
/// which the line adds when it goes (SDBViewController.ts:656); every other table shows the soi cầu as told.
/// </summary>
public sealed class SunRongResultsForTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeMilliseconds(1_762_394_400_000);

    private static readonly ImmutableArray<SunRongResult> Before = [new(5, 3, At)];

    private static readonly ImmutableArray<SunRongResult> After = [new(5, 3, At), new(6, 7, At.AddSeconds(30))];

    private static readonly SunRongRoundRecord Round =
        new(1, 6, SunRongRoundStatus.Settled, 0, 0, default, null, null, null, null);

    private static readonly SunRongNarrator.Told Told = new(Round, At, 0, After, null);

    private static readonly SunRongNarrator.Told Finished =
        Told with { Finish = new SunRongNarrator.FinishTold(5, ImmutableHashSet<SunRongWatcher>.Empty, Before) };

    [Fact]
    public void A_table_with_no_result_told_shows_the_soi_cau_as_told() =>
        Assert.Equal(After, SunRongNarrator.ResultsFor(Told, owed: true, took: false));

    [Fact]
    public void A_table_for_a_zone_still_owed_its_result_line_leaves_the_round_to_that_line() =>
        Assert.Equal(Before, SunRongNarrator.ResultsFor(Finished, owed: true, took: false));

    [Fact]
    public void A_table_for_a_zone_whose_result_line_went_out_keeps_the_round() =>
        Assert.Equal(After, SunRongNarrator.ResultsFor(Finished, owed: true, took: true));

    [Fact]
    public void A_table_for_a_zone_owed_no_result_line_shows_the_round() =>
        Assert.Equal(After, SunRongNarrator.ResultsFor(Finished, owed: false, took: false));
}
