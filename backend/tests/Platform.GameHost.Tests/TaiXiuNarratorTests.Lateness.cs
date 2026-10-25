using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// A transition seen late (review P5.6, N-3): the client counts from the moment a frame ARRIVES — 6 s of shaking from a
/// 1003, the whole betting time from a 1002 — so a close or a new round told more than a second after it happened is
/// told by a snapshot, which carries the time really left. Lateness is judged by the clock, when the narrator first sees
/// the change and again when a zone's turn finally takes it.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private const string Dice256 = """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_close_first_seen_ten_seconds_late_is_retold_with_the_time_really_left(bool settled)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(91);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, metrics: metrics);
        var bettor = await harness.SubscribeAsync(7);
        var onlooker = await harness.SubscribeAsync(9, WebSocketMessageType.Text);

        // The view stalled across the close: the narrator first sees it 10 s after closed_at — 3.5 s after the settlement.
        rounds.LatestHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Advance(TimeSpan.FromSeconds(50));
        var (wholeReads, totalsReads) = (rounds.PositionsReads, rounds.TotalsReads);
        rounds.Positions(910, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        var closed = Closed(open, new Dice(2, 5, 6), 50_000);
        rounds.Show(settled ? closed with { Status = RoundStatus.Settled, SettledAt = closed.ClosedAt + TimeSpan.FromSeconds(6.5) } : closed);
        rounds.LatestHold.SetResult();

        // 5 s of the 15 are left; told as a 1003, the client would have shaken the dice for 6 s from now. While the round is
        // not settled the bettor's own 1004 comes first, so that the client says "+N" as it shows the dice (NC-2).
        const string Shown = """[5,{"cmd":1005,"sid":91,"gS":3,"rmT":5000,"tFB":50000,"tFP":15000,"htr":[{"sid":91,"d1":2,"d2":5,"d3":6}],"gi":[{"aid":1,"B":{"tB":50000,"tU":1},"S":{"tB":50000,"tU":0}""";
        string[] told = settled ? [Shown + ""","b":{"eid":1,"v":50000}}],"cH":[]}]"""] : [Won109000, Shown + ""","b":{"eid":1,"v":50000}}],"cH":[]}]"""];
        Assert.Equal(told, await bettor.TurnAsync());
        Assert.Equal([Shown + """}],"cH":[]}]"""], await onlooker.TurnAsync());
        // One read for it all: the positions, which also give the players of each side.
        Assert.Equal((1, 0), (rounds.PositionsReads - wholeReads, rounds.TotalsReads - totalsReads));
        Assert.Equal((1.0, 0.0), (recorder.Sum("taixiu.narrations", "retell"), recorder.Sum("taixiu.narrations", "close")));
        Assert.Equal([10_000.0], recorder.Values("taixiu.narrator.lag", "close"));
    }

    [Theory]
    [InlineData(700, false)]
    [InlineData(701, true)]
    public async Task A_close_is_told_as_it_happened_up_to_seven_tenths_of_a_second_after_it_and_retold_past_that(int lateMilliseconds, bool retold)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(92);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);

        clock.Advance(TimeSpan.FromSeconds(40) + TimeSpan.FromMilliseconds(lateMilliseconds));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));

        var turn = await zone.TurnAsync();
        if (retold)
        {
            Assert.StartsWith("""[5,{"cmd":1005,"sid":92,"gS":3,"rmT":14299,""", Assert.Single(turn), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(["""[5,{"cmd":1004,"gBB":0}]""", Dice256], turn);
        }
    }

    /// <summary>A host clock behind the database's hides the lateness: a round seen settled is past its reveal whatever the clock says.</summary>
    [Fact]
    public async Task A_close_first_seen_once_the_round_is_settled_is_retold_whatever_the_clock_says()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(93);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);

        clock.Advance(TimeSpan.FromSeconds(40.5));
        rounds.Show(Settled(open, new Dice(2, 5, 6), 0));

        Assert.StartsWith("""[5,{"cmd":1005,"sid":93,"gS":3,"rmT":14500,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_round_first_seen_ten_seconds_late_is_retold_with_the_time_really_left_and_the_bets_already_in()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(94);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, metrics: metrics);
        var bettor = await harness.SubscribeAsync(7);
        var onlooker = await harness.SubscribeAsync(9, WebSocketMessageType.Text);
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await bettor.UntilAsync("""[5,{"cmd":1003,""");
        await onlooker.UntilAsync("""[5,{"cmd":1003,""");
        var (wholeReads, totalsReads) = (rounds.PositionsReads, rounds.TotalsReads);

        // The next round opened 10 s ago, and a bet went in through another host: a 1002 now would count 50 s from here,
        // and show "05" when betting closes.
        rounds.Positions(950, Position(7, Side.Xiu, 12_000));
        rounds.Show(OpenRound(95, clock.GetUtcNow() - TimeSpan.FromSeconds(10)));

        const string Shown = """[5,{"cmd":1005,"sid":95,"gS":2,"rmT":40000,"tFB":50000,"tFP":15000,"htr":[{"sid":94,"d1":2,"d2":5,"d3":6}],"gi":[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":12000,"tU":1}""";
        Assert.Equal([Shown + ""","b":{"eid":2,"v":12000}}],"cH":[]}]"""], await bettor.TurnAsync());
        Assert.Equal([Shown + """}],"cH":[]}]"""], await onlooker.TurnAsync());
        Assert.Equal((1, 0), (rounds.PositionsReads - wholeReads, rounds.TotalsReads - totalsReads));
        Assert.Equal((1.0, 0.0), (recorder.Sum("taixiu.narrations", "retell"), recorder.Sum("taixiu.narrations", "new-round")));
        Assert.Equal([10_000.0], recorder.Values("taixiu.narrator.lag", "open"));
    }

    [Theory]
    [InlineData(700, false)]
    [InlineData(701, true)]
    public async Task A_new_round_is_told_as_it_opened_up_to_seven_tenths_of_a_second_after_it_and_retold_past_that(int lateMilliseconds, bool retold)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(96);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await zone.UntilAsync("""[5,{"cmd":1003,""");

        rounds.Show(OpenRound(97, clock.GetUtcNow() - TimeSpan.FromMilliseconds(lateMilliseconds)));

        var turn = await zone.TurnAsync();
        if (retold)
        {
            Assert.StartsWith("""[5,{"cmd":1005,"sid":97,"gS":2,"rmT":49299,""", Assert.Single(turn), StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(["""[5,{"cmd":1002,"sid":97}]""", ZeroTotals], turn);
        }
    }

    /// <summary>
    /// Told on time, taken late: a zone whose work loop was busy — a slow history read — takes its turn seconds after the
    /// narrator told the close. Its frames are as stale as if the narrator had seen the close late: a snapshot instead.
    /// </summary>
    [Fact]
    public async Task A_close_and_a_new_round_that_waited_more_than_a_second_for_their_zones_turn_become_a_snapshot()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(98);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, metrics: metrics);
        var prompt = await harness.SubscribeAsync(8);
        var slow = await harness.SubscribeAsync(9);
        var probe = await harness.SubscribeAsync(10);

        // Told the moment it closed.
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var reads = rounds.PositionReads;

        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1004,"gBB":0}]""", Dice256], await prompt.TurnAsync());
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.StartsWith("""[5,{"cmd":1005,"sid":98,"gS":3,"rmT":13999,""", Assert.Single(await slow.TurnAsync()), StringComparison.Ordinal);
        // The close read every position: the snapshot needs no read.
        Assert.Equal(0, rounds.PositionReads - reads);
        Assert.Equal(1, recorder.Sum("taixiu.watch.behind", "late"));

        // The next round, told as it opens: the same second of grace.
        rounds.Show(OpenRound(99, clock.GetUtcNow()));
        await probe.UntilAsync("""[5,{"cmd":1002,""");
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1002,"sid":99}]""", ZeroTotals], await prompt.TurnAsync());
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.StartsWith("""[5,{"cmd":1005,"sid":99,"gS":2,"rmT":48999,""", Assert.Single(await slow.TurnAsync()), StringComparison.Ordinal);
        // Nor does the opening's: the round is known as of its opening (NC-2).
        Assert.Equal(0, rounds.PositionReads - reads);
        Assert.Equal(2, recorder.Sum("taixiu.watch.behind", "late"));
    }

    /// <summary>
    /// The same age test after a snapshot: a close told while a zone's snapshot was being read — a slow database — waits
    /// behind it; taken seconds later, it is not sent after the snapshot: the snapshot goes alone and a newer one follows.
    /// </summary>
    [Fact]
    public async Task A_close_told_while_a_zones_snapshot_was_read_for_seconds_is_not_sent_after_it_as_if_on_time()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(100);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var next = await NextRoundToldAsync(rounds, clock, open, probe);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        harness.Narrator.Watch(7, zone).OwnUnanswered();

        // The zone's first turn reads its snapshot by key — its own 1005 is unanswered — and the read waits.
        var reads = rounds.PositionReads;
        rounds.PositionHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var turn = zone.TakeNowAsync().AsTask();
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            while (rounds.PositionReads == reads)
            {
                await Task.Delay(10, timeout.Token);
            }
        }

        // Meanwhile the round closes, told on time; the read ends three seconds later.
        clock.Advance(next.ClosesAt - clock.GetUtcNow());
        rounds.Show(Closed(next, new Dice(2, 5, 6), 0));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        clock.Advance(TimeSpan.FromSeconds(3));
        rounds.PositionHold.SetResult();

        Assert.StartsWith("""[5,{"cmd":1005,""", zone.Decoded(Assert.Single(await turn)), StringComparison.Ordinal);
        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{next.Sid}},"gS":3,"rmT":12000,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>
    /// The narrator waited for the read AFTER its step: a close the view read while a step was in the database — its
    /// totals read slow — was told a whole read later, or never while the view's next read hung. It steps again at once.
    /// </summary>
    [Fact]
    public async Task A_close_the_view_read_while_a_step_was_in_the_database_is_told_without_waiting_for_another_read()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(102);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);

        // A step reads the totals, and the database is slow to answer.
        var totalsReads = rounds.TotalsReads;
        rounds.TotalsHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Advance(TimeSpan.FromSeconds(1));
        await UntilAsync(() => rounds.TotalsReads > totalsReads);

        // Meanwhile the view reads the close — and its next read hangs.
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await UntilAsync(() => harness.View.Current is { Status: RoundStatus.Closed });
        rounds.LatestHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            rounds.TotalsHold.SetResult();

            Assert.Equal(["""[5,{"cmd":1004,"gBB":0}]""", Dice256], await zone.TurnBeyondTotalsAsync());
        }
        finally
        {
            rounds.LatestHold.SetResult();
        }
    }

    [Fact]
    public async Task At_the_close_each_sides_players_come_from_the_positions_read_for_it_not_from_a_second_read()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(103);
        rounds.Show(open);
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var zone = await harness.SubscribeAsync(9);
        var totalsReads = rounds.TotalsReads;

        // Three players on Tài, two on Xỉu; the totals' own table is not read for them.
        rounds.Positions(
            1030,
            Position(1, Side.Tai, 10_000, 0, 0, 0),
            Position(2, Side.Tai, 10_000, 0, 0, 0),
            Position(3, Side.Tai, 10_000, 10_000, 0, 0),
            Position(4, Side.Xiu, 10_000, 0, 19_800, 200),
            Position(5, Side.Xiu, 10_000, 0, 19_800, 200));
        rounds.Show(Closed(open, new Dice(1, 1, 2), 20_000));
        await zone.UntilAsync("""[5,{"cmd":1003,""");

        var tab = await harness.SubscribeAsync(8);
        Assert.Contains(""","gi":[{"aid":1,"B":{"tB":20000,"tU":3},"S":{"tB":20000,"tU":2}}]""", tab.Snapshot, StringComparison.Ordinal);
        Assert.Equal(0, rounds.TotalsReads - totalsReads);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
