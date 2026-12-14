using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Identity;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// What a snapshot costs (review P5.6, N-6): a retell of every zone reads the round's positions once and encodes one
/// snapshot per codec for the zones without a bet; a zone's own 1005 still reads its own position; a snapshot that
/// could not be read comes after a pause, not with the next narration.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    /// <summary>
    /// A retell of every zone at once: the round's positions are read once for them all, and the zones without a bet —
    /// nearly all of them — share one encoded snapshot per codec. It was a read and a frame for each.
    /// </summary>
    [Fact]
    public async Task A_retell_reads_the_rounds_positions_once_and_encodes_one_snapshot_per_codec_for_the_zones_without_a_bet()
    {
        const int Zones = 2_000;
        const int Bettors = 10;
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(40));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        var zones = new List<RecordingZone>();
        for (var player = 1; player <= Zones; player++)
        {
            zones.Add(await harness.SubscribeAsync(player, player % 2 == 0 ? WebSocketMessageType.Text : WebSocketMessageType.Binary));
        }

        var (askedByKey, askedWhole) = (rounds.PositionReads, rounds.PositionsReads);

        // Round 40 played out and round 41 opened unseen; ten of the players are in it already, through another host.
        rounds.Positions(410, [.. Enumerable.Range(1, Bettors).Select(player => Position(player, Side.Tai, 1_000 * player))]);
        rounds.Put(Settled(OpenRound(40), new Dice(1, 1, 2), 0));
        rounds.Show(OpenRound(41));

        var encoded = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        for (var player = 1; player <= Zones; player++)
        {
            var zone = zones[player - 1];
            var frame = Assert.Single(await zone.TakeTurnAsync());
            encoded.Add(frame.Bytes);
            var snapshot = zone.Decoded(frame);
            Assert.StartsWith("""[5,{"cmd":1005,"sid":41,"gS":2,"rmT":40000,""", snapshot, StringComparison.Ordinal);
            Assert.Equal(player <= Bettors, snapshot.Contains($$""","b":{"eid":1,"v":{{1_000 * player}}}""", StringComparison.Ordinal));
        }

        Assert.Multiple(
            () => Assert.Equal((0, 1), (rounds.PositionReads - askedByKey, rounds.PositionsReads - askedWhole)),
            () => Assert.Equal(2 + Bettors, encoded.Count));
    }

    [Fact]
    public async Task The_snapshot_the_zones_without_a_bet_share_is_served_for_a_tenth_of_a_second_then_built_again()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(42));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        RecordingZone[] zones = [await harness.SubscribeAsync(1), await harness.SubscribeAsync(2), await harness.SubscribeAsync(3)];

        // A round played out unseen: each zone's next turn is a snapshot, all of the same version.
        rounds.Put(Settled(OpenRound(42), new Dice(1, 1, 2), 0));
        rounds.Show(OpenRound(43));
        var first = Assert.Single(await zones[0].TakeTurnAsync());
        clock.Advance(TimeSpan.FromMilliseconds(99));
        var within = Assert.Single(await zones[1].TakeTurnAsync());
        clock.Advance(TimeSpan.FromMilliseconds(1));
        var past = Assert.Single(await zones[2].TakeTurnAsync());

        Assert.Same(first.Bytes, within.Bytes);
        Assert.NotSame(first.Bytes, past.Bytes);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":43,"gS":2,"rmT":40000,""", zones[0].Decoded(first), StringComparison.Ordinal);
        // The time left it shows moved on with the clock.
        Assert.StartsWith("""[5,{"cmd":1005,"sid":43,"gS":2,"rmT":39900,""", zones[2].Decoded(past), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_snapshot_shared_for_one_version_is_never_served_for_the_next()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(44));
        var chat = new ScriptedChat();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat);
        var early = await harness.SubscribeAsync(1);
        var late = await harness.SubscribeAsync(2);
        rounds.Put(Settled(OpenRound(44), new Dice(1, 1, 2), 0));
        rounds.Show(OpenRound(45));
        Assert.EndsWith(""","cH":[]}]""", Assert.Single(await early.TurnAsync()), StringComparison.Ordinal);

        // A line told at the same instant of the clock: the zone still waiting for its snapshot gets one that shows it.
        chat.Write("writer", "xin chào");
        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"xin chào"}]"""], await early.TurnAsync());

        Assert.EndsWith(""","cH":[{"fu":"writer","mgs":"xin chào"}]}]""", Assert.Single(await late.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>The zone's own 1005 keeps its own read: it shows a bet another host took after the positions were read here.</summary>
    [Fact]
    public async Task A_zones_own_subscription_reads_its_position_whatever_the_narrator_knows_of_the_round()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(46));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        await harness.SubscribeAsync(9);
        var reads = rounds.PositionReads;

        rounds.Positions(460, Position(7, Side.Xiu, 5_000));
        var zone = await harness.SubscribeAsync(7);

        Assert.Contains(""","b":{"eid":2,"v":5000}}]""", zone.Snapshot, StringComparison.Ordinal);
        Assert.Equal(1, rounds.PositionReads - reads);
    }

    /// <summary>
    /// A bet this host took after the round's positions were read shows in the snapshot its zone is pushed — without a
    /// read: the client hides the "my bet" label on a 1005 that carries none.
    /// </summary>
    [Fact]
    public async Task A_bet_this_host_took_shows_in_the_snapshot_its_zone_is_pushed_without_a_read()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(47);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        await using var writer = new BetWriter(
            (batch, _) => Task.FromResult(new BetBatchOutcome(
                batch.Bets.ToDictionary(bet => bet.RequestId, bet => new BetReceipt(bet.Amount, bet.Amount, 1)), new Dictionary<Guid, BetRefusal?>())),
            (_, _) => throw new NotSupportedException("Every batch of this test is answered: none has a fate to read."),
            RetryJitter.None,
            TimeProvider.System,
            TaiXiuMetrics.Unread,
            NullLogger.Instance)
        {
            // As the host wires it (TaiXiuServiceCollectionExtensions).
            Taken = harness.Narrator.BetTaken,
        };
        await writer.StartAsync(Ct);
        var bet = new TaiXiuBetCommand(harness.View, writer, harness.Narrator, TaiXiuClassicSunwinWire.Instance);
        var connection = new SocketConnection(null!, TimeProvider.System, NullLogger.Instance, RealtimeMetrics.Unread, SunwinSocketDialect.Instance);
        var reads = rounds.PositionReads;

        // The bet as the socket serves it: taken, answered — the store the narrator reads knows nothing of it.
        Assert.Null(await bet.HandleAsync(
            new ZoneRequest(
                new Session(7, 1, "user7", "show7"),
                new JsonObject { ["cmd"] = 1000L, ["b"] = 12_000L, ["aid"] = 1L, ["sid"] = open.Sid, ["eid"] = 2L },
                WebSocketMessageType.Binary,
                connection,
                NullLogger.Instance,
                Lobby: null),
            Ct));
        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.Contains(""","b":{"eid":2,"v":12000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    /// <summary>
    /// Review P5.6 round 2, NC-7: the socket ends while the bet's batch is in flight — its handler stops waiting there, the
    /// batch commits. The bet is in the round; the narrator, told by the handler after its await, never learnt it, and a
    /// snapshot pushed to the player's other zone later in the round showed no bet.
    /// </summary>
    [Fact]
    public async Task A_bet_whose_socket_ended_before_its_answer_still_shows_in_the_snapshot_the_players_zone_is_pushed()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(66);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        // The player's other tab, and somebody else's zone.
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var writer = new BetWriter(
            async (batch, _) =>
            {
                await inFlight.Task;
                return new BetBatchOutcome(
                    batch.Bets.ToDictionary(bet => bet.RequestId, bet => new BetReceipt(bet.Amount, bet.Amount, 1)), new Dictionary<Guid, BetRefusal?>());
            },
            (_, _) => throw new NotSupportedException("Every batch of this test is answered: none has a fate to read."),
            RetryJitter.None,
            TimeProvider.System,
            metrics,
            NullLogger.Instance)
        {
            // As the host wires it (TaiXiuServiceCollectionExtensions).
            Taken = harness.Narrator.BetTaken,
        };
        await writer.StartAsync(Ct);
        var bet = new TaiXiuBetCommand(harness.View, writer, harness.Narrator, TaiXiuClassicSunwinWire.Instance);
        var connection = new SocketConnection(null!, TimeProvider.System, NullLogger.Instance, RealtimeMetrics.Unread, SunwinSocketDialect.Instance);
        var reads = rounds.PositionReads;
        using var socket = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var handling = bet.HandleAsync(
            new ZoneRequest(
                new Session(7, 1, "user7", "show7"),
                new JsonObject { ["cmd"] = 1000L, ["b"] = 12_000L, ["aid"] = 1L, ["sid"] = open.Sid, ["eid"] = 2L },
                WebSocketMessageType.Binary,
                connection,
                NullLogger.Instance,
                Lobby: null),
            socket.Token);
        // The socket ends with its bet's batch in flight; then the batch commits.
        await socket.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handling);
        inFlight.SetResult();
        await EventuallyAsync(() => recorder.Sum("taixiu.bets", "taken") == 1);

        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.Contains(""","b":{"eid":2,"v":12000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    /// <summary>
    /// The writer tells a bet by its round's id. One whose batch is answered once its round is over is not a bet of the
    /// round the host shows now — that round's close read it.
    /// </summary>
    [Fact]
    public async Task A_bet_answered_once_its_round_is_over_is_not_learnt_as_a_bet_of_the_round_shown_now()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(67);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        var reads = rounds.PositionReads;
        var bet = new BetRequest(Guid.NewGuid(), 1, 7, Side.Tai, 5_000);

        // The last batch of round 66 — its id comes before this round's — is answered only now.
        harness.Narrator.BetTaken(open.Id - 10, bet, new BetReceipt(5_000, 5_000, 1));
        Assert.DoesNotContain(""","b":""", await PushedSnapshotAsync(zone, probe, chat, clock), StringComparison.Ordinal);

        // A bet of the round shown is learnt.
        harness.Narrator.BetTaken(open.Id, bet, new BetReceipt(5_000, 5_000, 1));
        Assert.Contains(""","b":{"eid":1,"v":5000}}]""", await PushedSnapshotAsync(zone, probe, chat, clock), StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    [Fact]
    public async Task The_stake_known_of_a_player_is_the_largest_seen_whichever_came_first_the_read_or_the_bet()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(48));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var other = await harness.SubscribeAsync(8);
        var probe = await harness.SubscribeAsync(9);

        // Round 49 opened unseen. This host took two bets in it before the narrator read its positions — and that read
        // saw only the first of player 7's (10,000), and a bet of player 8's it took after (4,000 then 6,000, answered in
        // the other order).
        var next = OpenRound(49);
        harness.Narrator.BetTaken(next, 7, Side.Tai, 15_000);
        harness.Narrator.BetTaken(next, 8, Side.Xiu, 6_000);
        harness.Narrator.BetTaken(next, 8, Side.Xiu, 4_000);
        rounds.Positions(490, Position(7, Side.Tai, 10_000));
        rounds.Put(Settled(OpenRound(48), new Dice(1, 1, 2), 0));
        rounds.Show(next);

        Assert.Contains(""","b":{"eid":1,"v":15000}}]""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":2,"v":6000}}]""", Assert.Single(await other.TurnAsync()), StringComparison.Ordinal);

        // A bet's answer for the round before, late: the round shown stays known.
        var reads = rounds.PositionReads;
        harness.Narrator.BetTaken(OpenRound(48), 9, Side.Tai, 1_000);
        await probe.TurnAsync();
        Assert.Contains(""","b":{"eid":1,"v":15000}}]""", await PushedSnapshotAsync(zone, probe, chat, clock), StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    [Fact]
    public async Task Once_a_round_closed_what_its_close_read_of_a_player_stands_for_the_bets_this_host_took()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(50);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);

        // The player's 60,000 went in through this host; the close gave 10,000 of it back.
        harness.Narrator.BetTaken(open, 7, Side.Tai, 60_000);
        rounds.Positions(500, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await zone.UntilAsync("""[5,{"cmd":1003,""");
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var reads = rounds.PositionReads;

        // A bet's answer that comes after the close says nothing the close did not read.
        harness.Narrator.BetTaken(open, 7, Side.Tai, 60_000);
        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        // The stake less what balancing gave back, as since the 1004 — from the positions the close read.
        Assert.Contains(""","gS":3,""", snapshot, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    /// <summary>
    /// A round told from its 1002 is known as of its opening — nobody had bet — and by the bets this host took in it since:
    /// a zone pushed a snapshot of it is served from that, without a read (review P5.6 round 2, NC-2; this test held the
    /// opposite: one read by key for each such zone). The accepted limit is the one of every pushed snapshot: a bet
    /// another host took shows at the zone's next own 1005.
    /// </summary>
    [Fact]
    public async Task A_snapshot_pushed_in_a_round_told_from_its_1002_is_served_from_the_bets_this_host_took_in_it_without_a_read()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(51);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        var next = await NextRoundToldAsync(rounds, clock, open, zone, probe);

        // This host took player 7's bet in it; another player's went in through another host.
        harness.Narrator.BetTaken(next, 7, Side.Xiu, 3_000);
        rounds.Positions(520, Position(7, Side.Xiu, 3_000), Position(8, Side.Tai, 2_000));
        var reads = rounds.PositionReads;
        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.Contains(""","b":{"eid":2,"v":3000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    [Fact]
    public async Task The_positions_known_of_one_round_are_never_shown_for_the_next()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(56);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);

        // Player 7 bet in round 56, whose close read every position; nobody bet in round 57 yet.
        rounds.Positions(560, Position(7, Side.Tai, 4_000, refund: 0, payout: 0, rake: 0));
        await NextRoundToldAsync(rounds, clock, open, zone, probe);
        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.StartsWith("""[5,{"cmd":1005,"sid":57,"gS":2,""", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain(""","b":""", snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// A 1005 whose read fails is not left for the next narration — none comes in a quiet round: the zone has another turn
    /// after a pause. That turn reads by key, as the 1005 did: while the database is still away the zone is not served
    /// from the positions the narrator remembers (review P5.6 round 2, NC-1 — this test held the opposite), and gets its
    /// snapshot once the read works.
    /// </summary>
    [Fact]
    public async Task A_subscription_whose_read_fails_gets_its_snapshot_after_a_pause_in_a_round_where_nothing_is_told()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(53));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        await harness.SubscribeAsync(9);
        var zone = new RecordingZone(WebSocketMessageType.Binary);

        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        var reads = rounds.PositionReads;
        // The database still away: a turn of the zone asks it again, and has nothing to send.
        Assert.Empty(await zone.TakeNowAsync());
        Assert.Equal(1, rounds.PositionReads - reads);
        rounds.PositionFault = null;

        Assert.StartsWith("""[5,{"cmd":1005,"sid":53,"gS":2,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        Assert.Equal(2, rounds.PositionReads - reads);
        Assert.True(await zone.QuietAsync(TimeSpan.FromSeconds(2)), "A zone that has its snapshot was given another turn.");
    }

    /// <summary>
    /// Review P5.6 round 2, NC-1: the retry of a zone's OWN 1005 was a snapshot like any pushed one — served from what this
    /// host remembers of the round. A host that has just started knows every position of the round it starts in as of its
    /// first read; a bet the other colour took after that read is not among them, and the zone was shown no bet — the
    /// client then hides its "my bet" label (TaiXiuGameView.ts:464-465, 518) for the rest of the betting time.
    /// </summary>
    [Fact]
    public async Task A_zones_own_subscription_tried_again_reads_by_key_and_shows_a_bet_another_host_took()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(58));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        // The narrator has begun: it read the round's positions whole, and nobody had bet.
        await harness.SubscribeAsync(9);
        // Another host takes player 7's bet; the player's first 1005 on this host finds the database away.
        rounds.Positions(580, Position(7, Side.Tai, 50_000));
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        // A turn while it is still away — a narration's: nothing, and the zone still asks by key afterwards.
        Assert.Empty(await zone.TakeNowAsync());
        rounds.PositionFault = null;

        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>
    /// The same for a zone that a 1005 over its budget made watch: that 1005 was answered by nothing, and the snapshot the
    /// zone is given in its place is read by key.
    /// </summary>
    [Fact]
    public async Task A_zone_made_to_watch_by_a_subscription_over_its_budget_gets_its_snapshot_read_by_key()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(59));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)));
        await harness.SubscribeAsync(9);
        rounds.Positions(590, Position(7, Side.Xiu, 20_000));
        var zone = new RecordingZone(WebSocketMessageType.Binary);

        Assert.Null(new TaiXiuSubscribeCommand(harness.Narrator, TaiXiuClassicSunwinWire.Instance).Refuse(Subscription(zone, playerId: 7), Unserved.OverBudget));

        Assert.Contains(""","b":{"eid":2,"v":20000}}]""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>
    /// Once a read by key has answered it, the zone is a zone like the others: a snapshot it is pushed later comes from
    /// what the narrator knows, without a read (N-6's saving is not lost for good).
    /// </summary>
    [Fact]
    public async Task Once_its_own_subscription_was_answered_by_key_a_zone_is_pushed_its_snapshots_without_a_read_again()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(60));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var probe = await harness.SubscribeAsync(9);
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        rounds.PositionFault = null;
        Assert.StartsWith("""[5,{"cmd":1005,"sid":60,"gS":2,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        var reads = rounds.PositionReads;

        await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.Equal(0, rounds.PositionReads - reads);
    }

    [Fact]
    public async Task A_snapshot_whose_read_keeps_failing_is_tried_again_after_each_pause()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(54);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var next = await NextRoundToldAsync(rounds, clock, open, probe);
        var zone = new RecordingZone(WebSocketMessageType.Binary);

        // Its own 1005 unanswered: the zone's snapshot is read by key at each try.
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        Assert.Empty(await zone.TurnAsync());
        rounds.PositionFault = null;

        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{next.Sid}},"gS":2,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        Assert.True(await zone.QuietAsync(TimeSpan.FromSeconds(2)), "A zone that has its snapshot was given another turn.");
    }

    [Fact]
    public async Task A_zone_waits_out_one_pause_at_a_time_however_often_its_snapshot_fails_meanwhile()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(55);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var next = await NextRoundToldAsync(rounds, clock, open, probe);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);

        // A turn within the pause — a narration's — fails again: no second pause starts beside the first.
        Assert.Empty(await zone.TakeNowAsync());
        rounds.PositionFault = null;

        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{next.Sid}},"gS":2,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
        Assert.True(await zone.QuietAsync(TimeSpan.FromSeconds(2)), "A second pause ran beside the first.");
    }

    /// <summary>
    /// Review P5.6, N-9: a snapshot shows what was told up to the moment its read began. A zone that falls behind again
    /// while that read waits — more told than it may have waiting — dropped what waited and kept only the newest: sent
    /// after the snapshot, those frames followed a gap. The snapshot goes alone; the zone's next turn brings a newer one.
    /// </summary>
    [Fact]
    public async Task A_snapshot_read_before_the_zone_fell_behind_again_is_sent_alone_and_a_newer_one_follows()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(57);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var next = await NextRoundToldAsync(rounds, clock, open, probe);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        var watcher = harness.Narrator.Watch(7, zone);
        watcher.OwnUnanswered();

        // The zone's first turn reads its snapshot — its own 1005 is unanswered, so by key — and the read waits.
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

        // Meanwhile one narration more than a zone may have waiting is told: it falls behind, and keeps the newest only.
        for (var told = 1; told <= TaiXiuWatcher.MaxWaitingFrames + 1; told++)
        {
            watcher.Offer(1_000 + told, NewRound(told));
        }

        rounds.PositionHold.SetResult();

        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{next.Sid}},"gS":2,""", zone.Decoded(Assert.Single(await turn)), StringComparison.Ordinal);
        Assert.StartsWith($$"""[5,{"cmd":1005,"sid":{{next.Sid}},"gS":2,""", Assert.Single(await zone.TurnAsync()), StringComparison.Ordinal);
    }

    /// <summary>
    /// The round after <paramref name="open"/>, told to <paramref name="zones"/> from its 1002 as it opens: the narrator
    /// read nothing of it.
    /// </summary>
    private static async Task<RoundRecord> NextRoundToldAsync(ScriptedRounds rounds, SteppedClock clock, RoundRecord open, params RecordingZone[] zones)
    {
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        foreach (var zone in zones)
        {
            await zone.UntilAsync("""[5,{"cmd":1003,""");
        }

        var next = OpenRound(open.Sid + 1, clock.GetUtcNow());
        rounds.Show(next);
        foreach (var zone in zones)
        {
            await zone.UntilAsync("""[5,{"cmd":1002,""");
        }

        return next;
    }

    /// <summary>A 1005 as the socket serves it (<see cref="TaiXiuSubscribeCommand"/>) on a database that is away: no answer, nothing closed.</summary>
    private static async Task SubscribeUnansweredAsync(NarratorHarness harness, RecordingZone zone, long playerId) =>
        Assert.Null(await new TaiXiuSubscribeCommand(harness.Narrator, TaiXiuClassicSunwinWire.Instance).HandleAsync(Subscription(zone, playerId), Ct));

    /// <summary>A 1005 of <paramref name="playerId"/>'s zone, as the socket hands it to its command.</summary>
    private static ZoneRequest Subscription(RecordingZone zone, long playerId, SocketConnection? connection = null) =>
        new(
            new Session(playerId, 1, "user" + playerId, "show" + playerId),
            new JsonObject { ["cmd"] = 1005L },
            zone.PushCodec,
            connection!,
            NullLogger.Instance,
            Lobby: null,
            zone);

    /// <summary>
    /// The zone falls behind — its work queue full while a line is told — and its next turn is the snapshot it is pushed in
    /// place of what it missed. The clock moves a second for each line.
    /// </summary>
    private static async Task<string> PushedSnapshotAsync(RecordingZone zone, RecordingZone probe, ScriptedChat chat, SteppedClock clock) =>
        (await PushedTurnAsync(zone, probe, chat, clock))[0];

    /// <summary>The same, with everything that turn brings: the snapshot first, then what was told after it.</summary>
    private static async Task<string[]> PushedTurnAsync(RecordingZone zone, RecordingZone probe, ScriptedChat chat, SteppedClock clock)
    {
        zone.Full = true;
        clock.Advance(TimeSpan.FromSeconds(1));
        chat.Write("probe", "một");
        await probe.UntilAsync("""[5,{"cmd":1011,"fu":"probe","mgs":"một"}]""");
        zone.Full = false;
        clock.Advance(TimeSpan.FromSeconds(1));
        chat.Write("probe", "hai");
        await probe.UntilAsync("""[5,{"cmd":1011,"fu":"probe","mgs":"hai"}]""");
        var turn = await zone.TurnAsync();
        Assert.StartsWith("""[5,{"cmd":1005,""", turn[0], StringComparison.Ordinal);
        return turn;
    }
}
