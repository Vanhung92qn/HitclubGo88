using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.XocDia.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// What Xóc Đĩa Live's narrator tells, read by read (docs/THIET-KE-XOC-DIA-LIVE.md §5, §6): every branch of the story over tables built by
/// hand, and the countdown at its edges. Pure: no host, no database.
/// </summary>
public sealed class XocDiaLiveStoryTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeMilliseconds(1_762_966_626_000);

    private static readonly long[] OldestFirst = [9, 10];

    /// <summary>The upstream's own <c>betTypeResult</c> for "3" (capture), and what "0" glows (XocDiaLiveStreamController.ts:973-976).</summary>
    private static readonly string[] ThreeReds = ["ODD", "RED_X3"];

    private static readonly string[] FourWhites = ["EVEN", "WHITE_X4"];

    private long _version;

    [Fact]
    public void A_host_starting_tells_nothing_of_the_past_then_a_new_round_with_ours_open_is_told_with_its_countdown()
    {
        var story = new XocDiaLiveStory();
        Assert.Empty(story.Next(View(Dealer(10, result: "2"), Round(1, 10, LiveBetRoundStatus.Settled), results: Result(10, "2")), T0));

        var dealerCloses = T0.AddSeconds(30.9);
        var told = story.Next(View(Dealer(11), Round(2, 11, LiveBetRoundStatus.Open, dealerCloses), results: Result(10, "2")), T0);

        var started = Assert.IsType<XocDiaLiveStarted>(Assert.Single(told));
        Assert.Equal(11, started.SessionId);
        Assert.Equal(30, started.CountdownSeconds); // rounded down
        Assert.Equal("Ahhri", started.DealerName);
        Assert.Empty(story.Next(View(Dealer(11), Round(2, 11, LiveBetRoundStatus.Open, dealerCloses), results: Result(10, "2")), T0.AddSeconds(1)));
    }

    [Fact]
    public void A_new_round_ours_does_not_open_on_is_told_without_betting_after_the_grace_and_again_if_ours_opens_late()
    {
        var story = Primed();
        Assert.Empty(story.Next(View(Dealer(11), Round(1, 10, LiveBetRoundStatus.Settled), results: Result(10, "2")), T0));
        Assert.Empty(story.Next(View(Dealer(11), Round(1, 10, LiveBetRoundStatus.Settled), results: Result(10, "2")), T0 + XocDiaLiveStory.OursGrace - TimeSpan.FromMilliseconds(1)));

        var told = story.Next(View(Dealer(11), Round(1, 10, LiveBetRoundStatus.Settled), results: Result(10, "2")), T0 + XocDiaLiveStory.OursGrace);
        Assert.Equal(0, Assert.IsType<XocDiaLiveStarted>(Assert.Single(told)).CountdownSeconds);

        var late = story.Next(View(Dealer(11), Round(2, 11, LiveBetRoundStatus.Open, T0.AddSeconds(20)), results: Result(10, "2")), T0.AddSeconds(3));
        Assert.Equal(17, Assert.IsType<XocDiaLiveStarted>(Assert.Single(late)).CountdownSeconds);
    }

    [Fact]
    public void The_tables_betting_is_told_when_it_changes_at_most_once_a_second()
    {
        var story = Primed();
        var round = Round(2, 11, LiveBetRoundStatus.Open, T0.AddSeconds(30));
        Assert.IsType<XocDiaLiveStarted>(Assert.Single(story.Next(View(Dealer(11), round), T0)));

        var first = story.Next(View(Dealer(11), round, Totals((1, 10_000)), players: 1), T0.AddSeconds(1));
        var betting = Assert.IsType<XocDiaLiveBetting>(Assert.Single(first));
        Assert.Equal(10_000, betting.Totals[1]);
        Assert.Equal(1, betting.Players);

        Assert.Empty(story.Next(View(Dealer(11), round, Totals((1, 20_000)), players: 1), T0.AddSeconds(1.5))); // within the second
        Assert.IsType<XocDiaLiveBetting>(Assert.Single(story.Next(View(Dealer(11), round, Totals((1, 20_000)), players: 1), T0.AddSeconds(2))));
        Assert.Empty(story.Next(View(Dealer(11), round, Totals((1, 20_000)), players: 1), T0.AddSeconds(4))); // unchanged
    }

    [Fact]
    public void A_settled_round_is_told_with_its_result_and_its_round()
    {
        var story = Primed();
        var settled = Round(2, 11, LiveBetRoundStatus.Settled, raw: "3");
        var told = story.Next(View(Dealer(11, result: "3"), settled, results: [Result(11, "3"), Result(10, "2")]), T0);

        var finished = Assert.IsType<XocDiaLiveFinished>(Assert.Single(told));
        Assert.Equal(11, finished.SessionId);
        Assert.Equal("3", finished.ResultRaw);
        Assert.Same(settled, finished.Round);
        Assert.Empty(story.Next(View(Dealer(11, result: "3"), settled, results: [Result(11, "3"), Result(10, "2")]), T0.AddSeconds(1)));
    }

    [Fact]
    public void A_result_waits_for_ours_to_end_and_is_told_without_money_when_it_does_not_in_time()
    {
        var story = Primed();
        var closed = Round(2, 11, LiveBetRoundStatus.Closed);
        Assert.Empty(story.Next(View(Dealer(11, result: "1"), closed, results: Result(11, "1")), T0));
        Assert.Empty(story.Next(View(Dealer(11, result: "1"), closed, results: Result(11, "1")), T0 + XocDiaLiveStory.ResultGrace - TimeSpan.FromMilliseconds(1)));

        var told = story.Next(View(Dealer(11, result: "1"), closed, results: Result(11, "1")), T0 + XocDiaLiveStory.ResultGrace);
        Assert.Null(Assert.IsType<XocDiaLiveFinished>(Assert.Single(told)).Round);
    }

    [Fact]
    public void A_result_with_no_round_of_ours_is_told_at_once_and_a_result_comes_before_the_next_round()
    {
        var story = Primed();
        var told = story.Next(View(Dealer(12), Round(3, 12, LiveBetRoundStatus.Open, T0.AddSeconds(25)), results: [Result(11, "4"), Result(10, "2")]), T0);

        Assert.Collection(
            told,
            first => Assert.Null(Assert.IsType<XocDiaLiveFinished>(first).Round),
            second => Assert.Equal(12, Assert.IsType<XocDiaLiveStarted>(second).SessionId));
    }

    [Fact]
    public void A_round_refunded_with_its_result_is_told_once_with_it()
    {
        var story = Primed();
        var voided = Round(2, 11, LiveBetRoundStatus.Voided, voidReason: LiveVoidReason.ResultBeforeClose);
        var told = story.Next(View(Dealer(11, result: "0"), voided, results: Result(11, "0")), T0);

        Assert.Same(voided, Assert.IsType<XocDiaLiveFinished>(Assert.Single(told)).Round);
        Assert.Empty(story.Next(View(Dealer(11, result: "0"), voided, results: Result(11, "0")), T0.AddSeconds(1)));
    }

    [Fact]
    public void A_round_refunded_with_no_result_is_told_alone_and_its_late_result_does_not_refund_it_again()
    {
        var story = Primed();
        Assert.IsType<XocDiaLiveStarted>(Assert.Single(story.Next(View(Dealer(11), Round(2, 11, LiveBetRoundStatus.Open, T0.AddSeconds(30)), results: Result(10, "2")), T0)));
        var voided = Round(2, 11, LiveBetRoundStatus.Voided, voidReason: LiveVoidReason.NoResultInTime);
        var told = story.Next(View(Dealer(11), voided, results: Result(10, "2")), T0.AddMinutes(1));
        Assert.Same(voided, Assert.IsType<XocDiaLiveRefunded>(Assert.Single(told)).Round);

        var late = story.Next(View(Dealer(11, result: "2"), voided, results: [Result(11, "2"), Result(10, "2")]), T0.AddMinutes(2));
        Assert.Null(Assert.IsType<XocDiaLiveFinished>(Assert.Single(late)).Round);
    }

    [Fact]
    public void The_maintenance_cover_goes_on_when_the_feed_is_still_for_three_minutes_and_off_at_the_next_round()
    {
        var story = Primed();
        var settled = Round(1, 10, LiveBetRoundStatus.Settled, raw: "2");
        Assert.Empty(story.Next(View(Dealer(10, result: "2"), settled, results: Result(10, "2")), T0 + XocDiaLiveStory.StaleFeed - TimeSpan.FromSeconds(1)));

        var on = story.Next(View(Dealer(10, result: "2"), settled, results: Result(10, "2")), T0 + XocDiaLiveStory.StaleFeed);
        Assert.True(Assert.IsType<XocDiaLiveMaintenance>(Assert.Single(on)).On);
        Assert.True(story.Maintain);

        var off = story.Next(View(Dealer(11), Round(2, 11, LiveBetRoundStatus.Open, T0.AddMinutes(4)), results: Result(10, "2")), T0 + XocDiaLiveStory.StaleFeed + TimeSpan.FromSeconds(5));
        Assert.Contains(off, telling => telling is XocDiaLiveMaintenance { On: false });
        Assert.False(story.Maintain);
    }

    [Theory]
    [InlineData(30_900, 30)]
    [InlineData(3_999, 3)]
    [InlineData(1, 0)]
    [InlineData(0, 0)]
    [InlineData(-5_000, 0)]
    public void The_countdown_is_the_whole_seconds_to_the_dealers_close_rounded_down(int millisecondsLeft, int expected) =>
        Assert.Equal(expected, XocDiaLiveStory.CountdownSeconds(T0.AddMilliseconds(millisecondsLeft), T0));

    [Theory]
    [InlineData(3_000, 3)]
    [InlineData(2_100, 3)]
    [InlineData(1, 1)]
    [InlineData(0, 0)]
    public void The_client_stops_at_the_margin_rounded_up(int marginMilliseconds, int expected)
    {
        var round = Round(1, 10, LiveBetRoundStatus.Open, T0.AddSeconds(30)) with { ClosesAt = T0.AddSeconds(30).AddMilliseconds(-marginMilliseconds) };
        Assert.Equal(expected, XocDiaLiveStory.StopBetSeconds(round));
    }

    /// <summary>The client stops when its whole-second count reaches stopBetSecond: never after our close, whatever the fraction (§6).</summary>
    [Fact]
    public void The_client_stops_no_later_than_our_close_over_every_tenth_of_a_second()
    {
        var dealerCloses = T0.AddSeconds(40);
        var round = Round(1, 10, LiveBetRoundStatus.Open, dealerCloses) with { ClosesAt = dealerCloses.AddSeconds(-3) };
        for (var tenth = 0; tenth < 360; tenth++)
        {
            var now = T0.AddMilliseconds(tenth * 100);
            var stops = now.AddSeconds(XocDiaLiveStory.CountdownSeconds(dealerCloses, now) - XocDiaLiveStory.StopBetSeconds(round));
            Assert.True(stops <= round.ClosesAt, $"told at {tenth / 10.0} s, the client stops at {stops:O}, ours closes at {round.ClosesAt:O}");
            Assert.True(round.ClosesAt - stops < TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public void The_table_now_shows_ours_on_the_newest_round_only()
    {
        var round = Round(2, 11, LiveBetRoundStatus.Open, T0.AddSeconds(20.5));
        var open = XocDiaLiveStory.TableNow(View(Dealer(11), round, Totals((1, 5_000)), players: 1, results: [Result(10, "1"), Result(9, "4")]), T0);
        Assert.Equal((11L, (long?)2, 20, 3, 1), (open.SessionId, open.RoundId, open.CountdownSeconds, open.StopBetSeconds, open.Players));
        Assert.Equal(5_000, open.Totals[1]);
        Assert.Equal(OldestFirst, open.HistoryOldestFirst.Select(r => r.SessionId));

        var notOurs = XocDiaLiveStory.TableNow(View(Dealer(12), round, Totals((1, 5_000)), players: 1), T0);
        Assert.Equal((12L, (long?)null, 0, 0), (notOurs.SessionId, notOurs.RoundId, notOurs.CountdownSeconds, notOurs.Players));
        Assert.Empty(notOurs.Totals);
    }

    [Fact]
    public void The_winning_gates_are_named_as_the_buttons()
    {
        Assert.Equal(ThreeReds, XocDiaLiveStory.WinningGates("3"));
        Assert.Equal(FourWhites, XocDiaLiveStory.WinningGates("0"));
        Assert.Empty(XocDiaLiveStory.WinningGates("x"));
    }

    private XocDiaLiveStory Primed()
    {
        var story = new XocDiaLiveStory();
        Assert.Empty(story.Next(View(Dealer(10, result: "2"), Round(1, 10, LiveBetRoundStatus.Settled, raw: "2"), results: Result(10, "2")), T0));
        return story;
    }

    private LiveTableView View(LiveDealerRound? dealer, LiveBetRoundRecord? round, Dictionary<short, long>? totals = null, int players = 0, params LiveResult[] results) =>
        new(++_version, new LiveTableRead(306, dealer, round, totals ?? [], players, new Dictionary<short, int>()), results);

    private static Dictionary<short, long> Totals(params (short Gate, long Amount)[] totals) => totals.ToDictionary(t => t.Gate, t => t.Amount);

    private static LiveDealerRound Dealer(long session, string? result = null) =>
        new(session, result is not null, T0.AddSeconds(30), "Ahhri", result, result is null ? null : T0, T0);

    private static LiveResult Result(long session, string raw) => new(session, raw, T0, T0);

    private static LiveBetRoundRecord Round(
        long id, long session, LiveBetRoundStatus status, DateTimeOffset? dealerCloses = null, string? raw = null, LiveVoidReason? voidReason = null)
    {
        var dealer = dealerCloses ?? T0.AddSeconds(30);
        return new LiveBetRoundRecord(
            id, 306, session, status, T0, dealer.AddSeconds(-3), dealer,
            status == LiveBetRoundStatus.Open ? null : dealer.AddSeconds(-3),
            status == LiveBetRoundStatus.Settled ? dealer : null,
            status == LiveBetRoundStatus.Voided ? dealer : null,
            voidReason,
            status == LiveBetRoundStatus.Settled ? raw ?? "2" : null);
    }
}
