using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Review P5.6 round 2, NC-5 and NC-8: what a close builds before it tells, for whom, and when its lateness is measured.
/// It built and encoded a 1004 for every position of the round, in both codecs, in front of the tell — and read the clock
/// for its lag meter before that work, so the meter the load verdict judges said how late the narrator decided, not how
/// late the room was told.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private const string Lost1004 = """[5,{"cmd":1004,"G":0,"GX":0,"gR":0,"gB":5000,"gBB":5000}]""";

    /// <summary>
    /// Read 200 ms after the transition, it is told as frames; read 800 ms after, it is retold. Either way handing it to
    /// the room takes time — 150 ms here, passing as the zone is woken — and the meter says when the room had it.
    /// </summary>
    [Theory]
    [InlineData(200, false, 350)]
    [InlineData(800, true, 950)]
    public async Task The_lag_of_a_close_is_measured_once_every_zone_was_offered_it_not_when_the_narrator_chose_to_tell(
        int readAfterMilliseconds, bool retold, double lagMilliseconds)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(130);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(40));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, metrics: metrics);
        var zone = await harness.SubscribeAsync(9);
        zone.Woken = () => clock.Advance(TimeSpan.FromMilliseconds(150));

        clock.Advance(TimeSpan.FromSeconds(10) + TimeSpan.FromMilliseconds(readAfterMilliseconds));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));

        var turn = await zone.TurnAsync();
        Assert.Equal(retold ? 1 : 2, turn.Length);
        Assert.StartsWith(retold ? """[5,{"cmd":1005,"sid":130,"gS":3,""" : """[5,{"cmd":1004,"gBB":0}]""", turn[0], StringComparison.Ordinal);
        await EventuallyAsync(() => recorder.Values("taixiu.narrator.lag", "close").Count > 0);
        Assert.Equal([lagMilliseconds], recorder.Values("taixiu.narrator.lag", "close"));
    }

    [Theory]
    [InlineData(200, false, 350)]
    [InlineData(800, true, 950)]
    public async Task The_lag_of_an_opening_is_measured_once_every_zone_was_offered_it_too(int readAfterMilliseconds, bool retold, double lagMilliseconds)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(131);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(50));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, metrics: metrics);
        var zone = await harness.SubscribeAsync(9);
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await zone.UntilAsync("""[5,{"cmd":1003,""");
        zone.Woken = () => clock.Advance(TimeSpan.FromMilliseconds(150));

        // The next round opens 15 s later.
        clock.Advance(TimeSpan.FromSeconds(15) + TimeSpan.FromMilliseconds(readAfterMilliseconds));
        rounds.Show(OpenRound(132, Opened + TimeSpan.FromSeconds(65)));

        var turn = await zone.TurnAsync();
        Assert.Equal(retold ? 1 : 2, turn.Length);
        Assert.StartsWith(retold ? """[5,{"cmd":1005,"sid":132,"gS":2,""" : """[5,{"cmd":1002,"sid":132}]""", turn[0], StringComparison.Ordinal);
        await EventuallyAsync(() => recorder.Values("taixiu.narrator.lag", "open").Count > 0);
        Assert.Equal([lagMilliseconds], recorder.Values("taixiu.narrator.lag", "open"));
    }

    /// <summary>
    /// A position nobody watches costs the close nothing — no frame is built for it. Seen from outside: one the close
    /// stored no outcome for, whose 1004 cannot be built, used to hold the close back from every zone.
    /// </summary>
    [Fact]
    public async Task A_close_builds_a_1004_for_the_bettors_whose_zones_watch_and_for_no_other_position()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(133);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(40));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var bettor = await harness.SubscribeAsync(7);
        var onlooker = await harness.SubscribeAsync(9);

        // Player 8 bet and watches from nowhere; the close stored it no outcome.
        rounds.Positions(1330, Position(7, Side.Tai, 5_000, refund: 0, payout: 9_800, rake: 200), Position(8, Side.Xiu, 5_000));
        clock.Advance(TimeSpan.FromSeconds(10));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 5_000));

        Assert.Equal([Won1004, Dice256], await bettor.TurnAsync());
        Assert.Equal(["""[5,{"cmd":1004,"gBB":5000}]""", Dice256], await onlooker.TurnAsync());
    }

    /// <summary>
    /// The bettors' frames are built for the zones watching when the close is first read. A bettor's zone that joins
    /// while its positions are read has none: it is told by a snapshot — its own 1004 first — never by the frames of a
    /// zone without a bet, whose 1004 says nothing of what it won.
    /// </summary>
    [Fact]
    public async Task A_bettor_whose_zone_joined_while_the_close_was_read_is_told_by_a_snapshot_with_its_own_1004_first()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(134);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(40));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var watching = await harness.SubscribeAsync(7);
        rounds.Positions(
            1340,
            Position(7, Side.Tai, 5_000, refund: 0, payout: 9_800, rake: 200),
            Position(8, Side.Xiu, 5_000, refund: 0, payout: 0, rake: 0));

        // The close's read of the positions is slow, and two zones subscribe meanwhile: player 8's, who bet, and one
        // without a bet. Both are answered with the round as this host still shows it — open, past its time (gS 1).
        var reads = rounds.PositionsReads;
        rounds.PositionsHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.Advance(TimeSpan.FromSeconds(10));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 5_000));
        await EventuallyAsync(() => rounds.PositionsReads > reads);
        var joined = await harness.SubscribeAsync(8);
        var onlooker = await harness.SubscribeAsync(9);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":134,"gS":1,""", joined.Snapshot, StringComparison.Ordinal);
        rounds.PositionsHold.SetResult();

        Assert.Equal([Won1004, Dice256], await watching.TurnAsync());
        Assert.Equal(["""[5,{"cmd":1004,"gBB":5000}]""", Dice256], await onlooker.TurnAsync());
        var turn = await joined.TurnAsync();
        Assert.Equal(2, turn.Length);
        Assert.Equal(Lost1004, turn[0]);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":134,"gS":3,""", turn[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// NC-8: N-10's "told to none" is not "for ever" only because the lateness test comes before the frames are built —
    /// nothing held the two together. A close whose frames can never be built is retold once it is late: every zone gets
    /// a snapshot.
    /// </summary>
    [Fact]
    public async Task A_close_whose_frames_can_never_be_built_is_retold_once_it_is_late_not_left_untold_for_ever()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(135);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(40));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var onlooker = await harness.SubscribeAsync(9);
        await harness.SubscribeAsync(7);

        // The close stored no outcome for player 7, whose zone watches: its 1004 cannot be built, at any read.
        rounds.Positions(1350, Position(7, Side.Tai, 5_000));
        var reads = rounds.PositionsReads;
        clock.Advance(TimeSpan.FromSeconds(10));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 5_000));
        // Tried at two reads, and told to nobody (N-10: every zone or none).
        await EventuallyAsync(() => rounds.PositionsReads >= reads + 2);

        clock.Advance(TaiXiuNarrator.RetoldAfter + TimeSpan.FromMilliseconds(1));

        Assert.StartsWith("""[5,{"cmd":1005,"sid":135,"gS":3,""", Assert.Single(await onlooker.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>Waits, within the patience of a turn, for something the narrator's loop does on its own time.</summary>
    private static async Task EventuallyAsync(Func<bool> happened)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!happened())
        {
            await Task.Delay(10, timeout.Token);
        }
    }
}
