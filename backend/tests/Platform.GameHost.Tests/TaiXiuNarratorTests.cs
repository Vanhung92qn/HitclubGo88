using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The narrator (docs/THIET-KE-P5.md §4.9) on rounds the test scripts: what each zone is told, in which order, for each
/// change of the round — and what it is told in place of what it missed. Frames are compared as the client reads them.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private static readonly RoundParameters Classic = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);
    private static readonly DateTimeOffset Opened = new(2026, 10, 9, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The totals a new round starts at, told with its 1002: the client's own copy of them reset with its labels.</summary>
    private const string ZeroTotals = """[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}]}]""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_snapshot_while_betting_shows_the_countdown_the_results_the_totals_and_the_players_own_bet()
    {
        var rounds = new ScriptedRounds();
        rounds.Put(Settled(OpenRound(3), new Dice(1, 2, 6), 0));
        rounds.Show(OpenRound(4));
        rounds.Totals(40, new SideTotals(30_000, 2, 12_000, 1));
        rounds.Positions(40, Position(7, Side.Xiu, 12_000));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));

        var bettor = await harness.SubscribeAsync(7, WebSocketMessageType.Text);
        var watcher = await harness.SubscribeAsync(9);

        Assert.Equal(
            """[5,{"cmd":1005,"sid":4,"gS":2,"rmT":40000,"tFB":50000,"tFP":15000,"htr":[{"sid":3,"d1":1,"d2":2,"d3":6}],"gi":"""
            + """[{"aid":1,"B":{"tB":30000,"tU":2},"S":{"tB":12000,"tU":1},"b":{"eid":2,"v":12000}}],"cH":[]}]""",
            bettor.Snapshot);
        Assert.Equal(
            """[5,{"cmd":1005,"sid":4,"gS":2,"rmT":40000,"tFB":50000,"tFP":15000,"htr":[{"sid":3,"d1":1,"d2":2,"d3":6}],"gi":"""
            + """[{"aid":1,"B":{"tB":30000,"tU":2},"S":{"tB":12000,"tU":1}}],"cH":[]}]""",
            watcher.Snapshot);
    }

    [Fact]
    public async Task The_close_tells_each_bettor_its_money_then_the_dice_and_everyone_else_the_matched_total()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(5));
        rounds.Totals(50, new SideTotals(60_000, 1, 50_000, 1));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var winner = await harness.SubscribeAsync(7);
        var loser = await harness.SubscribeAsync(8, WebSocketMessageType.Text);
        var watcher = await harness.SubscribeAsync(9);

        // Balancing refunded 10,000 of the winner's 60,000; 2 % of its 50,000 won is the rake.
        rounds.Positions(50, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000), Position(8, Side.Xiu, 50_000, 0, 0, 0));
        rounds.Show(Closed(OpenRound(5), new Dice(2, 5, 6), 50_000));

        const string Dice = """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""";
        Assert.Equal(["""[5,{"cmd":1004,"G":0,"GX":109000,"gR":10000,"gB":60000,"gBB":50000}]""", Dice], await winner.TurnBeyondTotalsAsync());
        Assert.Equal(["""[5,{"cmd":1004,"G":0,"GX":0,"gR":0,"gB":50000,"gBB":50000}]""", Dice], await loser.TurnBeyondTotalsAsync());
        Assert.Equal(["""[5,{"cmd":1004,"gBB":50000}]""", Dice], await watcher.TurnBeyondTotalsAsync());

        // A tab opened now: the result phase, this round last of the results, both sides at the matched total, the bet
        // what balancing left of it — as the open tabs show them since their 1004.
        clock.Advance(TimeSpan.FromSeconds(42));
        var tab = await harness.SubscribeAsync(7);
        Assert.Equal(
            """[5,{"cmd":1005,"sid":5,"gS":3,"rmT":13000,"tFB":50000,"tFP":15000,"htr":[{"sid":5,"d1":2,"d2":5,"d3":6}],"gi":"""
            + """[{"aid":1,"B":{"tB":50000,"tU":1},"S":{"tB":50000,"tU":1},"b":{"eid":1,"v":50000}}],"cH":[]}]""",
            tab.Snapshot);
    }

    [Fact]
    public async Task Totals_are_told_at_most_once_a_second_only_when_they_changed_and_never_after_the_close()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(6));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(9);

        rounds.Totals(60, new SideTotals(5_000, 1, 0, 0));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":0,"tU":0}}]}]"""], await zone.TurnAsync());

        // The second's read of the totals, unchanged — waited for, not hoped for within a quiet window: read only once the
        // totals below had changed, it would tell them, and nothing was wrong but the machine's pace.
        var reads = rounds.TotalsReads;
        clock.Advance(TimeSpan.FromSeconds(1));
        await UntilAsync(() => rounds.TotalsReads > reads);
        Assert.True(await zone.NothingToldAsync(), "Totals that did not change were told.");
        rounds.Totals(60, new SideTotals(5_000, 1, 7_000, 2));
        Assert.True(await zone.NothingToldAsync(), "Totals were told twice within a second.");
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(["""[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":5000,"tU":1},"S":{"tB":7000,"tU":2}}]}]"""], await zone.TurnAsync());

        rounds.Show(Closed(OpenRound(6), new Dice(1, 1, 1), 5_000));
        Assert.Equal("""[5,{"cmd":1004,"gBB":5000}]""", (await zone.TurnAsync())[0]);
        // After the 1004, a 1008 would take both sides back to the totals before balancing (contract §3.2).
        rounds.Totals(60, new SideTotals(9_000, 2, 7_000, 2));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await zone.QuietAsync(), "Totals were told after the close.");
    }

    [Fact]
    public async Task A_refunded_round_is_told_once_to_its_bettors_only_and_the_next_round_follows()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(7));
        rounds.Positions(70, Position(7, Side.Tai, 4_000));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var bettor = await harness.SubscribeAsync(7);
        var watcher = await harness.SubscribeAsync(9, WebSocketMessageType.Text);

        rounds.Show(OpenRound(7) with { Status = RoundStatus.Voiding });
        Assert.True(await bettor.QuietAsync(), "A round being refunded was told before its money was back.");
        rounds.Show(Voided(OpenRound(7)));

        Assert.Equal(["""[5,{"cmd":1,"mgs":"Phiên #7 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]"""], await bettor.TurnAsync());
        Assert.True(await watcher.QuietAsync(), "A player who did not bet was told of the refund.");

        // The next round, seen as it opens (one first seen more than a second late is retold, N-3).
        rounds.Show(OpenRound(8, Opened + TimeSpan.FromSeconds(10)));
        Assert.Equal(["""[5,{"cmd":1002,"sid":8}]""", ZeroTotals], await bettor.TurnAsync());
        Assert.Equal(["""[5,{"cmd":1002,"sid":8}]""", ZeroTotals], await watcher.TurnAsync());
    }

    [Fact]
    public async Task A_close_not_seen_is_never_told_late_every_zone_gets_a_snapshot_in_its_place()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(9));
        rounds.Positions(90, Position(7, Side.Xiu, 2_000, 0, 3_960, 40));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var bettor = await harness.SubscribeAsync(7);

        // Closed, settled and followed by the next round between two reads: a database out for a whole phase.
        rounds.Put(Settled(OpenRound(9), new Dice(1, 1, 2), 2_000));
        rounds.Show(OpenRound(10));

        Assert.Equal(
            ["""[5,{"cmd":1005,"sid":10,"gS":2,"rmT":40000,"tFB":50000,"tFP":15000,"htr":[{"sid":9,"d1":1,"d2":1,"d3":2}],"gi":"""
            + """[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}],"cH":[]}]"""],
            await bettor.TurnAsync());
    }

    [Fact]
    public async Task A_refund_not_seen_is_still_told_to_its_bettors_before_the_next_round()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(11));
        rounds.Positions(110, Position(7, Side.Tai, 3_000));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var bettor = await harness.SubscribeAsync(7, WebSocketMessageType.Text);
        var watcher = await harness.SubscribeAsync(9);

        // Refunded unseen; the next round is seen as it opens (one first seen more than a second late is retold, N-3).
        rounds.Put(Voided(OpenRound(11)));
        rounds.Show(OpenRound(12, Opened + TimeSpan.FromSeconds(10)));

        Assert.Equal(
            ["""[5,{"cmd":1,"mgs":"Phiên #11 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]""", """[5,{"cmd":1002,"sid":12}]"""],
            await bettor.UntilAsync("""[5,{"cmd":1002,"""));
        Assert.Equal(["""[5,{"cmd":1002,"sid":12}]""", ZeroTotals], await watcher.TurnAsync());
    }

    [Fact]
    public async Task A_refund_found_on_catching_up_is_told_after_the_snapshot_that_replaces_the_rest()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(13));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var bettor = await harness.SubscribeAsync(7);

        // Round 13 played out unseen; round 14, where the player bet, was refunded unseen too.
        rounds.Positions(140, Position(7, Side.Xiu, 5_000));
        rounds.Put(Settled(OpenRound(13), new Dice(6, 6, 6), 0));
        rounds.Show(Voided(OpenRound(14)));

        Assert.Equal(
            ["""[5,{"cmd":1005,"sid":14,"gS":1,"rmT":0,"tFB":50000,"tFP":15000,"htr":[{"sid":13,"d1":6,"d2":6,"d3":6}],"gi":"""
            + """[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}],"cH":[]}]""",
            """[5,{"cmd":1,"mgs":"Phiên #14 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]"""],
            await bettor.UntilAsync("""[5,{"cmd":1,"""));
    }

    [Fact]
    public async Task A_zone_whose_work_queue_was_full_gets_a_snapshot_in_place_of_what_it_missed()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(15));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var zone = await harness.SubscribeAsync(9);

        zone.Full = true;
        rounds.Show(Closed(OpenRound(15), new Dice(3, 3, 3), 0));
        Assert.True(await zone.QuietAsync());
        zone.Full = false;
        rounds.Show(Settled(OpenRound(15), new Dice(3, 3, 3), 0));
        rounds.Show(OpenRound(16));

        var turn = Assert.Single(await zone.TurnAsync());
        Assert.StartsWith("""[5,{"cmd":1005,"sid":16,"gS":2,""", turn, StringComparison.Ordinal);
        Assert.Contains(""","htr":[{"sid":15,"d1":3,"d2":3,"d3":3}]""", turn, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_zone_subscribed_before_the_first_round_gets_its_snapshot_with_it()
    {
        var rounds = new ScriptedRounds();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);
        Assert.Null(await harness.Narrator.SnapshotAsync(watcher, WebSocketMessageType.Binary, asked: true, Ct));

        rounds.Show(OpenRound(1));

        Assert.Equal(
            ["""[5,{"cmd":1005,"sid":1,"gS":2,"rmT":40000,"tFB":50000,"tFP":15000,"htr":[],"gi":[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}],"cH":[]}]"""],
            await zone.TurnAsync());
    }

    [Fact]
    public async Task A_zone_that_stopped_watching_is_told_nothing_more()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(17));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var left = await harness.SubscribeAsync(9);
        var stays = await harness.SubscribeAsync(8);

        left.Leave();
        rounds.Show(Closed(OpenRound(17), new Dice(4, 5, 6), 0));

        Assert.Equal("""[5,{"cmd":1004,"gBB":0}]""", (await stays.TurnAsync())[0]);
        Assert.True(await left.QuietAsync());
    }

    [Fact]
    public async Task A_chat_line_is_told_to_every_zone_the_writers_too_and_the_snapshot_keeps_the_last_fifteen()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(20));
        var chat = new ScriptedChat();
        chat.Write("early", "xin chào");
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var writer = await harness.SubscribeAsync(7);
        var other = await harness.SubscribeAsync(8, WebSocketMessageType.Text);
        Assert.EndsWith(""","cH":[{"fu":"early","mgs":"xin chào"}]}]""", writer.Snapshot, StringComparison.Ordinal);

        chat.Write("writer", "tài đi");

        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"tài đi"}]"""], await writer.TurnAsync());
        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"tài đi"}]"""], await other.TurnAsync());

        // Fifteen lines at the pace lines are told live — four in any one second (N-1): three a second here.
        var told = new List<string>();
        for (var i = 0; i < 15; i += 3)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            chat.WriteAll(Enumerable.Range(i, 3).Select(line => ($"p{line}", $"line {line}")));
            told.AddRange(await writer.UntilAsync($$"""[5,{"cmd":1011,"fu":"p{{i + 2}}","""));
        }

        Assert.Equal([.. Enumerable.Range(0, 15).Select(i => $$"""[5,{"cmd":1011,"fu":"p{{i}}","mgs":"line {{i}}"}]""")], told);
        var tab = await harness.SubscribeAsync(9);
        Assert.EndsWith(
            ""","cH":[""" + string.Join(",", Enumerable.Range(0, 15).Select(i => $$"""{"fu":"p{{i}}","mgs":"line {{i}}"}""")) + "]}]",
            tab.Snapshot,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The narrator reads every line written, the oldest first — it read the newest fifteen, and of twenty lines between
    /// two reads the first five were read by nobody: told to no one, their writers included (the narrator's second batch,
    /// N2R-1). A snapshot carries what was told.
    /// </summary>
    [Fact]
    public async Task Of_more_lines_between_two_reads_than_the_chat_shows_every_one_is_read_and_the_oldest_four_told()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(21));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(9);

        chat.WriteAll(Enumerable.Range(1, 20).Select(i => ($"p{i}", $"line {i}")));

        // Four lines a second are told live (N-1): the oldest of the twenty, the others in their turn — all of them.
        Assert.Equal(Told(1, 4), await zone.TurnAsync());
        var tab = await harness.SubscribeAsync(8);
        Assert.EndsWith(""","cH":[""" + Kept(1, 4) + "]}]", tab.Snapshot, StringComparison.Ordinal);
        for (var first = 5; first <= 17; first += 4)
        {
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(Told(first, 4), await zone.TurnAsync());
        }
    }

    /// <summary>
    /// A line becomes visible when its INSERT commits, not in the order of the ids: one another host committed late is
    /// under an id below a line already read, and told. It is told when it shows — after that line, and a snapshot carries
    /// the lines in the order they were told, which is the order every box shows them in.
    /// </summary>
    [Fact]
    public async Task A_line_another_host_committed_late_is_told_when_it_shows_and_kept_in_the_order_told()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(22));
        var chat = new ScriptedChat();
        chat.Write("a", "first");
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat);
        var zone = await harness.SubscribeAsync(9);
        var late = chat.Reserve();

        chat.Write("c", "third");
        Assert.Equal(["""[5,{"cmd":1011,"fu":"c","mgs":"third"}]"""], await zone.TurnAsync());
        chat.WriteLate(late, "b", "second");
        Assert.Equal(["""[5,{"cmd":1011,"fu":"b","mgs":"second"}]"""], await zone.TurnAsync());

        var tab = await harness.SubscribeAsync(8);
        Assert.EndsWith(""","cH":[{"fu":"a","mgs":"first"},{"fu":"c","mgs":"third"},{"fu":"b","mgs":"second"}]}]""", tab.Snapshot, StringComparison.Ordinal);
    }

    /// <summary>The narrator's numbers (§4.13): its watchers, its snapshots, what it told, how late, and who fell behind.</summary>
    [Fact]
    public async Task The_narrator_counts_its_watchers_snapshots_narrations_how_late_it_told_them_and_who_fell_behind()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(30);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, metrics: metrics);
        var zone = await harness.SubscribeAsync(9);
        var full = await harness.SubscribeAsync(8);
        full.Full = true;

        // Closed at the round's close time, told 400 ms later by the narrator's clock; the next round opened 300 ms before it
        // is told; refunded 2 s before it is told. (A close or an opening first seen more than a second late is retold,
        // N-3: this test told them 2 s and 52 s late, as frames.)
        clock.Advance(TimeSpan.FromSeconds(40.4));
        rounds.Show(Closed(open, new Dice(1, 2, 3), 0));
        await zone.TurnAsync();
        var next = OpenRound(31, clock.GetUtcNow() - TimeSpan.FromMilliseconds(300));
        rounds.Show(next);
        await zone.TurnAsync();
        rounds.Show(Voided(next) with { VoidedAt = clock.GetUtcNow() - TimeSpan.FromSeconds(2) });
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            while (recorder.Sum("taixiu.narrations", "void") < 1)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        zone.Leave();

        Assert.Equal(1, recorder.Sum("taixiu.watchers"));
        Assert.True(recorder.Sum("taixiu.snapshots", "sent") >= 2);
        Assert.Equal((1.0, 1.0, 1.0), (recorder.Sum("taixiu.narrations", "close"), recorder.Sum("taixiu.narrations", "new-round"), recorder.Sum("taixiu.narrations", "void")));
        Assert.Equal([400.0], recorder.Values("taixiu.narrator.lag", "close"));
        Assert.Equal([300.0], recorder.Values("taixiu.narrator.lag", "open"));
        Assert.Equal([2_000.0], recorder.Values("taixiu.narrator.lag", "void"));
        // The full zone missed the close and the new round: each a turn it could not queue.
        Assert.Equal(2, recorder.Sum("taixiu.watch.behind", "queue-full"));
    }

    /// <summary>The watcher's own bookkeeping, on a narrator with nothing to show: no snapshot can stand in for a frame.</summary>
    [Fact]
    public async Task A_watcher_sends_what_came_after_its_snapshot_and_nothing_it_already_showed()
    {
        await using var harness = await NarratorHarness.StartedAsync(new ScriptedRounds(), TimeProvider.System);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);

        watcher.Offer(1, NewRound(1));
        watcher.Offer(2, NewRound(2));
        watcher.Offer(3, NewRound(3));
        // A snapshot read at version 2 went out: it showed 1 and 2.
        watcher.Shown(2);
        Assert.Equal(["""[5,{"cmd":1002,"sid":3}]"""], await zone.TurnAsync());

        watcher.Offer(4, NewRound(4));
        watcher.Offer(5, NewRound(5));
        Assert.Equal(["""[5,{"cmd":1002,"sid":4}]""", """[5,{"cmd":1002,"sid":5}]"""], await zone.TurnAsync());
    }

    /// <summary>The 1005's race (§4.9): the zone watches before its snapshot is read, and what is told meanwhile follows it.</summary>
    [Fact]
    public async Task A_frame_told_while_the_first_snapshot_is_read_follows_it()
    {
        await using var harness = await NarratorHarness.StartedAsync(new ScriptedRounds(), TimeProvider.System);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);

        watcher.Offer(1, NewRound(1));
        // The snapshot was read at version 0, before it.
        watcher.Shown(0);

        Assert.Equal(["""[5,{"cmd":1002,"sid":1}]"""], await zone.TurnAsync());
    }

    [Fact]
    public async Task A_watcher_too_far_behind_waits_for_a_snapshot_and_only_a_newer_one_brings_it_back()
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var harness = await NarratorHarness.StartedAsync(new ScriptedRounds(), TimeProvider.System, metrics: metrics);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);
        watcher.Shown(0);

        for (var version = 1; version <= TaiXiuWatcher.MaxWaitingFrames + 1; version++)
        {
            watcher.Offer(version, NewRound(version));
        }

        Assert.Empty(await zone.TurnAsync());
        Assert.Equal(1, recorder.Sum("taixiu.watch.behind", "overflow"));

        // A snapshot read before the zone fell behind does not bring it back; one read after does.
        watcher.Shown(TaiXiuWatcher.MaxWaitingFrames);
        watcher.Offer(100, NewRound(100));
        Assert.Empty(await zone.TurnAsync());
        watcher.Shown(TaiXiuWatcher.MaxWaitingFrames + 1);
        watcher.Offer(101, NewRound(101));
        Assert.Equal(["""[5,{"cmd":1002,"sid":100}]""", """[5,{"cmd":1002,"sid":101}]"""], await zone.TurnAsync());
    }

    [Fact]
    public async Task A_watcher_gone_stale_after_its_snapshot_was_read_stays_stale()
    {
        await using var harness = await NarratorHarness.StartedAsync(new ScriptedRounds(), TimeProvider.System);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(9, zone);
        watcher.Shown(0);
        watcher.Offer(1, NewRound(1));

        // Retold at version 2 while a snapshot read at version 1 was on its way: what comes next waits for a newer one.
        watcher.Stale(2);
        watcher.Shown(1);
        watcher.Offer(3, NewRound(3));

        Assert.Empty(await zone.TurnAsync());
    }

    [Fact]
    public void A_snapshot_shows_each_status_of_the_round_as_the_client_expects_it()
    {
        var totals = new SideTotals(70_000, 3, 40_000, 2);
        var position = Position(7, Side.Tai, 70_000, refund: 30_000, payout: 79_200, rake: 800);
        IReadOnlyList<TaiXiuPastResult> results = [new TaiXiuPastResult(1, 1, 2, 3)];
        var open = OpenRound(2);
        var closed = Closed(open, new Dice(6, 5, 4), 40_000);

        var betting = TaiXiuNarrator.Describe(new(open, results, totals, []), position with { Refund = null, Payout = null, Rake = null }, Opened + TimeSpan.FromSeconds(12.5));
        Assert.Equal((TaiXiuPhase.Betting, 37_500L), (betting.Phase, betting.RemainingMilliseconds));
        Assert.Equal((new TaiXiuSideTotals(70_000, 3), new TaiXiuSideTotals(40_000, 2)), (betting.Tai, betting.Xiu));
        Assert.Equal(new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 70_000), betting.Own);

        // A host clock behind the database's: never more than the phase lasts.
        var early = TaiXiuNarrator.Describe(new(open, results, totals, []), null, Opened - TimeSpan.FromMilliseconds(240));
        Assert.Equal((TaiXiuPhase.Betting, 50_000L), (early.Phase, early.RemainingMilliseconds));
        var earlyResult = TaiXiuNarrator.Describe(new(closed, results, totals, []), null, closed.ClosedAt!.Value - TimeSpan.FromMilliseconds(240));
        Assert.Equal((TaiXiuPhase.Result, 15_000L), (earlyResult.Phase, earlyResult.RemainingMilliseconds));

        // Past the close, not closed yet: no driver closed it, or it is closing — the client waits.
        var late = TaiXiuNarrator.Describe(new(open, results, totals, []), null, Opened + TimeSpan.FromSeconds(51));
        Assert.Equal((TaiXiuPhase.Waiting, 0L), (late.Phase, late.RemainingMilliseconds));

        var paying = TaiXiuNarrator.Describe(new(closed, results, totals, []), position, Opened + TimeSpan.FromSeconds(56));
        Assert.Equal((TaiXiuPhase.Result, 9_000L), (paying.Phase, paying.RemainingMilliseconds));
        Assert.Equal((new TaiXiuSideTotals(40_000, 3), new TaiXiuSideTotals(40_000, 2)), (paying.Tai, paying.Xiu));
        // What the round returned to the player — 30,000 back and 79,200 won —, the generation-B wire's b.GX; Sunwin's frame does not show it.
        Assert.Equal(new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 40_000, Returned: 109_200), paying.Own);

        // The next round is late: 0, never less.
        var overdue = TaiXiuNarrator.Describe(new(closed with { Status = RoundStatus.Settled }, results, totals, []), null, Opened + TimeSpan.FromSeconds(70));
        Assert.Equal((TaiXiuPhase.Result, 0L), (overdue.Phase, overdue.RemainingMilliseconds));

        foreach (var refunded in new[] { open with { Status = RoundStatus.Voiding }, Voided(open) })
        {
            var snapshot = TaiXiuNarrator.Describe(new(refunded, results, totals, []), position with { Refund = null, Payout = null, Rake = null }, Opened);
            Assert.Equal((TaiXiuPhase.Waiting, 0L, default(TaiXiuSideTotals), default(TaiXiuSideTotals)), (snapshot.Phase, snapshot.RemainingMilliseconds, snapshot.Tai, snapshot.Xiu));
            Assert.Null(snapshot.Own);
            Assert.Equal((50_000L, 15_000L), (snapshot.BettingMilliseconds, snapshot.PayingMilliseconds));
        }
    }

    private static Outgoing[] NewRound(long sid) => Encode(WebSocketMessageType.Binary, TaiXiuClassicFrames.NewRound(sid));

    private static RoundRecord OpenRound(long sid) => OpenRound(sid, Opened);

    private static RoundRecord OpenRound(long sid, DateTimeOffset opensAt) =>
        new(sid * 10, sid, RoundStatus.Open, Classic, opensAt, opensAt + Classic.Betting, null, null, null, null, null);

    private static RoundRecord Closed(RoundRecord round, Dice dice, long matched) =>
        round with { Status = RoundStatus.Closed, ClosedAt = round.ClosesAt, Dice = dice, Matched = matched };

    private static RoundRecord Settled(RoundRecord round, Dice dice, long matched) =>
        Closed(round, dice, matched) with { Status = RoundStatus.Settled, SettledAt = round.ClosesAt + TimeSpan.FromSeconds(6.5) };

    private static RoundRecord Voided(RoundRecord round) => round with { Status = RoundStatus.Voided, VoidedAt = round.ClosesAt };

    private static PositionRecord Position(long playerId, Side side, long stake, long? refund = null, long? payout = null, long? rake = null) =>
        new(playerId, side, stake, refund, payout, rake);
}
