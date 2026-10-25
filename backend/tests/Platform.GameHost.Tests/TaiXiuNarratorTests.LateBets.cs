using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The one rule of how the narrator learns a bet, in every order of events (NC-7 of review P5.6 round 2 merged with
/// round 3's M3-2). A bet is told to it in one place — the bet writer, as it hands out a batch answered while its round
/// was open — and the book it keeps of a round stops there: once the round's close was read, the book IS that read, and
/// stays it. A stake the host was told of — before the close, or after — never stands beside what the close read: a
/// position without an outcome in a round already closed is one no snapshot can show ("closed without player N's
/// refund"), and every snapshot of that zone failed for the rest of the round.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    [Fact]
    public async Task A_stake_this_host_was_told_that_its_rounds_close_did_not_read_is_not_kept_beside_what_the_close_read()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(130);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);

        // This host was told a stake of player 7's; the round closes, and what its close reads holds no bet of that player.
        harness.Narrator.BetTaken(open, 7, Side.Tai, 60_000);
        rounds.Positions(1300, Position(8, Side.Xiu, 5_000, refund: 5_000, payout: 0, rake: 0));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 0));
        await zone.UntilAsync("""[5,{"cmd":1003,""");
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var reads = rounds.PositionReads;

        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.StartsWith("""[5,{"cmd":1005,"sid":130,"gS":3,""", snapshot, StringComparison.Ordinal);
        Assert.DoesNotContain(""","b":""", snapshot, StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    /// <summary>
    /// The other order: the batch's outcome is handed out once this host has read the round's close. Whatever it says —
    /// a player the close did not read, or more than the close read of one — the closed round's book does not take it.
    /// </summary>
    [Theory]
    [InlineData(6, 5_000)]
    [InlineData(7, 80_000)]
    public async Task A_bet_told_once_its_rounds_close_was_read_changes_nothing_of_what_the_close_read(int player, long stake)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(131);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(player);
        var probe = await harness.SubscribeAsync(9);
        rounds.Positions(1310, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await zone.UntilAsync("""[5,{"cmd":1003,""");
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var reads = rounds.PositionReads;

        // As the writer tells it: by the round's id, which is the round this host shows — closed.
        harness.Narrator.BetTaken(open.Id, new BetRequest(Guid.NewGuid(), 1, player, Side.Tai, stake), new BetReceipt(stake, stake, 1));
        var snapshot = await PushedSnapshotAsync(zone, probe, chat, clock);

        Assert.StartsWith("""[5,{"cmd":1005,"sid":131,"gS":3,""", snapshot, StringComparison.Ordinal);
        if (player == 7)
        {
            Assert.Contains(""","b":{"eid":1,"v":50000}}]""", snapshot, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain(""","b":""", snapshot, StringComparison.Ordinal);
        }

        Assert.Equal(0, rounds.PositionReads - reads);
    }

    // ---- The answer to a bet learnt after its round: the game as it stands, through the watcher the zone has ----

    /// <summary>
    /// What a zone whose bet was learnt after its round is answered with, in a round closed and not settled yet. Its work
    /// loop was in the bet's handler since before the close: the close's frames wait in its watcher, untaken. It gets its
    /// own 1004 and the snapshot read by key — the client then says "+N" as the 1005 reveals the dice — and nothing of
    /// that close again: not the frames that waited, not a second 1004 with a snapshot pushed later in the round.
    /// </summary>
    [Fact]
    public async Task A_late_bettor_whose_zone_never_took_its_rounds_close_is_answered_its_own_1004_and_the_snapshot_and_neither_again()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(132);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var bettor = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        var watching = bettor.Watching("taixiuPlugin");
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1320, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var reads = rounds.PositionReads;

        var answer = await LateAnswerAsync(harness, bettor, playerId: 7);

        Assert.Equal(2, answer.Length);
        Assert.Equal(Won109000, answer[0]);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":132,"gS":3,""", answer[1], StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", answer[1], StringComparison.Ordinal);
        Assert.Equal(1, rounds.PositionReads - reads);
        // Through the watcher the zone had: the zone watches through no other.
        Assert.Same(watching, bettor.Watching("taixiuPlugin"));
        // The turn queued for the close's frames finds them gone: the snapshot stands for them.
        Assert.Empty(await bettor.TurnAsync());
        // Answered, the zone is owed nothing more by key: a snapshot it is pushed later comes from what the close read.
        reads = rounds.PositionReads;
        Assert.StartsWith("""[5,{"cmd":1005,"sid":132,"gS":3,""", Assert.Single(await PushedTurnAsync(bettor, probe, chat, clock)), StringComparison.Ordinal);
        Assert.Equal(0, rounds.PositionReads - reads);
    }

    /// <summary>
    /// A zone that TOOK its close as frames — another bet of the player's, answered late, behind them in its work queue —
    /// is answered with the snapshot alone: a second 1004 would be a second "Trả Tiền Cân Cửa.". And once the round is
    /// settled the balance has told: the snapshot alone, whatever the zone took.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_late_bettor_whose_zone_was_told_its_rounds_close_or_whose_round_is_settled_is_answered_the_snapshot_alone(bool settled)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(133);
        rounds.Show(open);
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var bettor = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1330, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        if (settled)
        {
            rounds.Show(Settled(open, new Dice(2, 5, 6), 50_000));
            await EventuallyAsync(() => harness.View.Current is { Status: RoundStatus.Settled });
            // A settle is told to nobody (the client asks for its balance on its own). The narrator steps on the round
            // before it tells the chat: the second of two lines, written one after the other is told, was told by a
            // step that had seen the settle. The clock moves a second for each line.
            foreach (var line in new[] { "một", "hai" })
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                chat.Write("probe", line);
                await probe.UntilAsync($$"""[5,{"cmd":1011,"fu":"probe","mgs":"{{line}}"}]""");
            }
        }
        else
        {
            Assert.Equal([Won109000, Dice256], await bettor.TurnAsync());
        }

        var answer = await LateAnswerAsync(harness, bettor, playerId: 7);

        var snapshot = Assert.Single(answer);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":133,"gS":3,""", snapshot, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", snapshot, StringComparison.Ordinal);
    }

    /// <summary>
    /// The answer is read by key: while this host still shows the round open, nothing it remembers of the round holds a
    /// bet it was never told. A zone that did not watch — a client that bet without its 1005 — watches from that answer on.
    /// </summary>
    [Fact]
    public async Task A_late_answer_shows_the_stake_this_host_was_never_told_and_a_zone_that_did_not_watch_watches_from_then_on()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(134));
        var chat = new ScriptedChat();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(10)), chat);
        var probe = await harness.SubscribeAsync(9);
        // The database closed the round with the bet in it; this host has not read that yet.
        rounds.Positions(1340, Position(7, Side.Xiu, 5_000, refund: 0, payout: 9_900, rake: 100));
        var reads = rounds.PositionReads;
        var zone = new RecordingZone(WebSocketMessageType.Binary);

        var answer = await LateAnswerAsync(harness, zone, playerId: 7);

        var snapshot = Assert.Single(answer);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":134,"gS":2,""", snapshot, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":2,"v":5000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(1, rounds.PositionReads - reads);
        Assert.IsType<TaiXiuWatcher>(zone.Watching("taixiuPlugin"));
        chat.Write("writer", "xin chào");
        await probe.UntilAsync("""[5,{"cmd":1011,""");
        Assert.Equal(["""[5,{"cmd":1011,"fu":"writer","mgs":"xin chào"}]"""], await zone.TurnAsync());
    }

    /// <summary>
    /// The read of a late answer fails: nothing is sent now, and the zone's next turn — after the pause of any snapshot
    /// tried again — is still the server's answer: read by key, the bettor's own 1004 first.
    /// </summary>
    [Fact]
    public async Task A_late_answer_whose_read_fails_comes_as_the_zones_next_turn_still_read_by_key_and_still_with_the_bettors_1004()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(135);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var bettor = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1350, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var reads = rounds.PositionReads;

        rounds.PositionFault = new TimeoutException("The database did not answer.");
        var answer = await harness.Narrator.AnswerAsItStandsAsync(7, bettor, Ct);
        Assert.Empty(answer.Frames);
        // The turn queued for the close's frames: the database still away, it has nothing to send — and asks by key.
        Assert.Empty(await bettor.TurnAsync());
        Assert.Equal(2, rounds.PositionReads - reads);
        rounds.PositionFault = null;

        var turn = await bettor.TurnAsync();

        Assert.Equal(2, turn.Length);
        Assert.Equal(Won109000, turn[0]);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":135,"gS":3,""", turn[1], StringComparison.Ordinal);
        Assert.Equal(3, rounds.PositionReads - reads);
    }

    /// <summary>
    /// The answer to a bet of <paramref name="playerId"/> learnt after its round, as the bet command gives it to the
    /// player's zone (<see cref="TaiXiuBetCommand"/>): read, and handed to its socket.
    /// </summary>
    private static async Task<string[]> LateAnswerAsync(NarratorHarness harness, RecordingZone zone, long playerId)
    {
        var answer = await harness.Narrator.AnswerAsItStandsAsync(playerId, zone, Ct);
        Assert.NotEmpty(answer.Frames);
        // As TaiXiuSubscribeCommand.Hand does once the send queue took it.
        harness.Narrator.NoticesAnswered(playerId, answer.Notices);
        return [.. answer.Frames.Select(zone.Decoded)];
    }

    // ---- The third door: the answer to a zone's own 1005 that a TURN of the zone carries ----

    /// <summary>
    /// A 1005 whose read failed is answered later, by a turn of the zone — which the socket queues itself: no command is
    /// there to say the send queue took it. The socket says so (<c>IZoneWatch.Queued</c>): the notice that went with the
    /// answer is owed to the player no longer. Not when its queue refused the turn — a client that stopped reading:
    /// nothing went out, and the player who comes back is told. Until round 3 that answer ended no debt at all: the
    /// player was told again with its next own 1005 — the same toast twice to a client that never left.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_answer_a_turn_carries_to_a_zones_own_1005_ends_the_debt_of_its_notice_once_the_socket_queued_that_turn_and_only_then(bool refused)
    {
        var rounds = AfterARefundNobodySaw();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(1));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        await harness.SubscribeAsync(9);
        var zone = new RecordingZone(WebSocketMessageType.Binary) { Refusing = refused };
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        rounds.PositionFault = null;

        var answered = await zone.TurnAsync();

        Assert.Equal(2, answered.Length);
        Assert.StartsWith(Snapshot42, answered[0], StringComparison.Ordinal);
        Assert.Equal(Refunded41, answered[1]);
        Assert.Equal(refused ? 2 : 1, (await AskedAsync(harness, 7)).Length);
        // The round's other bettor is owed its own either way.
        Assert.Equal(2, (await AskedAsync(harness, 8)).Length);
    }

    /// <summary>
    /// Only the notices that went up to that answer: a round refunded AFTER the turn that carried it has its notice
    /// handed to the zone with no answer to anything — the player stays owed that one, as any bettor told live is.
    /// </summary>
    [Fact]
    public async Task A_notice_handed_to_the_zone_after_the_turn_that_answered_its_1005_stays_owed()
    {
        var rounds = AfterARefundNobodySaw();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(1));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        rounds.PositionFault = null;
        Assert.Equal(Refunded41, (await zone.TurnAsync())[1]);

        // Round 42 is refunded under the narrator's eyes; players 7 and 9 had bet in it.
        const string Refunded42 = """[5,{"cmd":1,"mgs":"Phiên #42 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]""";
        rounds.Positions(420, Position(7, Side.Tai, 5_000), Position(9, Side.Xiu, 5_000));
        rounds.Show(Voided(OpenRound(42)) with { VoidedAt = clock.GetUtcNow() });
        Assert.Equal([Refunded42], await probe.TurnAsync());
        // The zone's next turn says the answer before it was taken — and carries round 42's notice, which nothing answers.
        Assert.Equal([Refunded42], await zone.TurnAsync());

        var asked = await AskedAsync(harness, 7);

        Assert.Equal(2, asked.Length);
        Assert.Equal(Refunded42, new RecordingZone(WebSocketMessageType.Binary).Decoded(asked[1]));
    }
}
