using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// How the narrator tells its zones (review P5.6, N-10 and N-11; add-on P-1): what it needs before it shows anything, whom
/// it holds on to, and that a change is told to every zone or to none.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    /// <summary>
    /// N-11: the first step read the chat with the round, so a chat that could not be read kept every zone without a
    /// snapshot. The round is shown without it. Once the chat can be read, what it holds is HISTORY — written before
    /// this narrator could tell anything, as at a start whose first read answers: in every snapshot from then on, and
    /// not told as if just written (round 2, NR-6: under the cap of four lines a second the backlog came as four "live"
    /// lines and the rest behind them, to zones shown an empty box). Lines written after that are told.
    /// </summary>
    [Fact]
    public async Task The_first_round_is_shown_although_the_chat_cannot_be_read_and_what_it_held_is_history_once_it_can()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(60));
        var chat = new ScriptedChat { Fault = new TimeoutException("The database did not answer.") };
        chat.WriteAll(Lines(1, 15));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat);

        var zone = await harness.SubscribeAsync(9);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":60,"gS":2,""", zone.Snapshot, StringComparison.Ordinal);
        Assert.EndsWith(""","cH":[]}]""", zone.Snapshot, StringComparison.Ordinal);

        chat.Fault = null;
        Assert.EndsWith(""","cH":[""" + Kept(1, 15) + "]}]", await SnapshotOnceKeptAsync(harness, "line 15"), StringComparison.Ordinal);
        chat.Write("late", "tài đi");

        // The zone's first turn since its snapshot: the line written since, and none of the fifteen before it.
        Assert.Equal(["""[5,{"cmd":1011,"fu":"late","mgs":"tài đi"}]"""], await zone.TurnAsync());
    }

    /// <summary>
    /// N-11: the zones are no longer copied at every narration — the array the narrator tells from is made again only after
    /// a zone joined or left. A zone that left must not stay in it: its socket's session would be held with it.
    /// </summary>
    [Fact]
    public async Task A_zone_that_left_is_let_go_once_the_next_change_is_told()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(61));
        var chat = new ScriptedChat();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat);
        var stays = await harness.SubscribeAsync(9);
        var left = await ToldThenLeftAsync(harness, chat, stays);

        chat.Write("writer", "ba");
        await stays.UntilAsync("""[5,{"cmd":1011,"fu":"writer","mgs":"ba"}]""");

        for (var attempt = 0; attempt < 20 && left.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50, Ct);
        }

        Assert.False(left.IsAlive, "The narrator still holds a zone that left.");
    }

    /// <summary>
    /// N-10: the close was shown, then told zone by zone while each zone's frames were built — a fault at one zone left the
    /// zones before it told and the others not, for good: the next read saw nothing left to tell. Every zone's frames are
    /// built first: a fault leaves the close untold, and the next read tells it to them all.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_close_whose_frames_cannot_all_be_built_is_told_to_no_zone_then_to_every_zone_once_they_can(bool codecRefuses)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(62);
        rounds.Show(open);
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var onlooker = await harness.SubscribeAsync(9);
        var bettor = await harness.SubscribeAsync(7);

        // A fault upstream no path expects: the close stored no outcome for the bettor — its 1004 cannot be built — or one
        // the client cannot hold (2^53), which the codec refuses when the frame is encoded.
        rounds.Positions(620, codecRefuses ? Position(7, Side.Tai, 5_000, refund: 0, payout: 9_007_199_254_740_992, rake: 0) : Position(7, Side.Tai, 5_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 5_000));
        Assert.True(await onlooker.QuietAsync(), "A zone was told a close that another zone could not be told.");

        rounds.Positions(620, Position(7, Side.Tai, 5_000, refund: 0, payout: 9_900, rake: 100));

        const string Dice = """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""";
        Assert.Equal(["""[5,{"cmd":1004,"gBB":5000}]""", Dice], await onlooker.TurnAsync());
        Assert.Equal(["""[5,{"cmd":1004,"G":0,"GX":9900,"gR":0,"gB":5000,"gBB":5000}]""", Dice], await bettor.TurnAsync());
    }

    /// <summary>N-10: what cannot be encoded is never shown either — a snapshot built from it would fail for every zone.</summary>
    [Fact]
    public async Task Totals_the_codec_refuses_are_not_shown_and_a_zone_that_subscribes_gets_the_last_ones_told()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(63));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);
        rounds.Totals(630, new SideTotals(5_000, 1, 0, 0));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":0,"tU":0}}]}]"""], await zone.TurnAsync());

        // 2^53: more than the client can hold, so more than the codec writes.
        rounds.Totals(630, new SideTotals(9_007_199_254_740_992, 2, 0, 0));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await zone.QuietAsync(), "Totals that cannot be encoded were told.");

        var tab = await harness.SubscribeAsync(8);
        Assert.Contains(""","gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":0,"tU":0}}]""", tab.Snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review P5.6, N-5: a zone's waiting work was bounded in NARRATIONS (32), and a narration can hold many frames — a chat
    /// read told up to 15. A zone whose work loop was busy for 4.5 s under 60 lines a second had 18 narrations waiting:
    /// under the limit, 270 frames in one enqueue against a send queue of 256 — closed "too slow" for having waited. The
    /// bound is in frames, well under the queue: past it the zone takes a snapshot.
    /// </summary>
    [Fact]
    public async Task A_zone_that_waited_through_more_frames_than_it_may_hold_takes_a_snapshot_not_a_turn_the_send_queue_cannot_take()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(64));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        await harness.SubscribeAsync(8);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);
        Assert.NotNull(await harness.Narrator.SnapshotAsync(watcher, WebSocketMessageType.Binary, asked: true, Ct));

        Outgoing[] fifteenLines = [.. Enumerable.Range(1, 15).SelectMany(line => Encode(WebSocketMessageType.Binary, TaiXiuClassicFrames.Chat("writer", $"line {line}")))];
        for (var narration = 1; narration <= 18; narration++)
        {
            watcher.Offer(1_000 + narration, fifteenLines);
        }

        var turn = await zone.TakeTurnAsync();
        Assert.StartsWith("""[5,{"cmd":1005,"sid":64,"gS":2,""", zone.Decoded(Assert.Single(turn)), StringComparison.Ordinal);
    }

    /// <summary>The bound holds to the frame: what fits is sent as it was told; one frame more, and the zone is behind.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_zone_holds_its_bound_of_waiting_frames_and_is_behind_at_one_frame_more(bool oneMore)
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(new ScriptedRounds(), TimeProvider.System, metrics: metrics);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);
        watcher.Shown(0);

        // Narrations of four frames — a second's chat lines — up to the bound exactly.
        const int FramesEach = 4;
        Outgoing[] four = [.. Enumerable.Range(1, FramesEach).SelectMany(sid => NewRound(sid))];
        for (var version = 1; version <= TaiXiuWatcher.MaxWaitingFrames / FramesEach; version++)
        {
            watcher.Offer(version, four);
        }

        if (oneMore)
        {
            watcher.Offer(100, NewRound(100));
        }

        // Behind, a zone waits for a snapshot — which this store, without a round, cannot give.
        Assert.Equal(oneMore ? 0 : TaiXiuWatcher.MaxWaitingFrames, (await zone.TurnAsync()).Length);
        Assert.Equal(oneMore ? 1 : 0, recorder.Sum("taixiu.watch.behind", "overflow"));
    }

    /// <summary>
    /// A turn is one enqueue, all or nothing, against the socket's send queue: the snapshot and everything that may wait
    /// must be a small part of it, or a zone that only waited is closed "too slow" (review P5.6, N-5).
    /// </summary>
    [Fact]
    public void What_a_zone_may_have_waiting_is_at_most_an_eighth_of_the_sockets_send_queue()
    {
        Assert.Equal(0, TaiXiuWatcher.MaxWaitingFrames % 4);
        Assert.InRange(TaiXiuWatcher.MaxWaitingFrames, 1, SendQueueCapacity / 8);
    }

    /// <summary>A zone that was told a line with the others, then left. In a method of its own: nothing here keeps it alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ToldThenLeftAsync(NarratorHarness harness, ScriptedChat chat, RecordingZone stays)
    {
        var zone = await harness.SubscribeAsync(8);
        chat.Write("writer", "hai");
        await zone.UntilAsync("""[5,{"cmd":1011,"fu":"writer","mgs":"hai"}]""");
        await stays.UntilAsync("""[5,{"cmd":1011,"fu":"writer","mgs":"hai"}]""");
        zone.Leave();
        return new WeakReference(zone);
    }
}
