using System.Net.WebSockets;
using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Tests;

/// <summary>
/// The doors through which a zone's own 1005 is answered (review of the narrator's second batch: N2C-1, N2C-2, N2R-2):
/// the client's cmd 1005, the server's answer in a 1000's place, and either of them answered later by a turn of the zone.
/// One rule for them all: what a zone was TOLD decides what its answer carries — never who asked — and the debt of a
/// refund's notice ends for the notices that went out with an answer the send queue took, and for no other.
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    /// <summary>
    /// N2C-1. A bettor reconnects in a colour switch and its 1005's read by key fails; the round closes while the retry
    /// waits. Its zone WATCHED through that close — the close's frames were built for it and wait in its watcher — and
    /// the retried snapshot, served "as asked", dropped them and brought no 1004: the dice at once, no "Trả Tiền Cân
    /// Cửa.", no "+N", and the win learnt from the balance 9 s later.
    /// </summary>
    [Theory]
    [InlineData(40)]
    [InlineData(41)]
    public async Task A_bettor_whose_own_1005_was_still_unanswered_when_its_round_closed_gets_its_1004_before_the_retried_snapshot(int seenAtSecond)
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(140);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        rounds.Positions(1400, Position(7, Side.Tai, 60_000));
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);

        // The close is seen as it happens and told by its frames — or a second late, and told by a snapshot to every zone.
        clock.Advance(TimeSpan.FromSeconds(seenAtSecond));
        rounds.Positions(1400, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync(seenAtSecond == 40 ? """[5,{"cmd":1003,""" : """[5,{"cmd":1005,"sid":140,"gS":3,""");
        rounds.PositionFault = null;

        var turn = await zone.UntilAsync("""[5,{"cmd":1005,""");

        Assert.Equal(2, turn.Count);
        Assert.Equal(Won109000, turn[0]);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":140,"gS":3,""", turn[1], StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", turn[1], StringComparison.Ordinal);
        // Once: the zone was told this close, and a snapshot it is pushed later in the round comes alone.
        Assert.True(Assert.IsType<TaiXiuWatcher>(zone.Watching("taixiuPlugin")).ToldClose(open.Id));
    }

    /// <summary>
    /// The other side of the same rule: a 1005 that comes AFTER the close was told — a page that has just loaded — is
    /// answered by the snapshot alone, also when its read fails first and a turn answers it: this watcher was never told
    /// the close, and cannot know what the one before it sent.
    /// </summary>
    [Fact]
    public async Task A_1005_that_came_after_the_close_and_was_answered_by_a_retry_gets_the_snapshot_alone()
    {
        var rounds = new ScriptedRounds();
        var open = OpenRound(141);
        rounds.Show(open);
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        clock.Advance(TimeSpan.FromSeconds(40));
        rounds.Positions(1410, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await probe.UntilAsync("""[5,{"cmd":1003,""");
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        rounds.PositionFault = new TimeoutException("The database did not answer.");
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        rounds.PositionFault = null;

        var turn = await zone.UntilAsync("""[5,{"cmd":1005,""");

        Assert.StartsWith("""[5,{"cmd":1005,"sid":141,"gS":3,""", Assert.Single(turn), StringComparison.Ordinal);
    }

    /// <summary>
    /// N2C-2. A 1005 handled before the narrator has a round to show — a host that has just started — got no answer and
    /// left no mark: the snapshot the narrator's first telling pushed was a PUSHED one. From the book, not by key; with a
    /// bettor's 1004 first, a second "Trả Tiền Cân Cửa." for a client that took its close from the process that died;
    /// and through no door that ends a debt. It is the answer to that 1005: by key, as asked, alone.
    /// </summary>
    [Fact]
    public async Task A_1005_handled_before_the_narrator_has_a_round_to_show_is_answered_by_its_first_telling_as_asked()
    {
        var rounds = new ScriptedRounds { HistoryFault = new TimeoutException("The database did not answer.") };
        var open = OpenRound(142);
        rounds.Positions(1420, Position(7, Side.Tai, 60_000, refund: 10_000, payout: 99_000, rake: 1_000));
        rounds.Show(Closed(open, new Dice(2, 5, 6), 50_000));
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(51)));
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        await SubscribeUnansweredAsync(harness, zone, playerId: 7);
        var reads = rounds.PositionReads;

        rounds.HistoryFault = null;
        var turn = await zone.TurnAsync();

        var snapshot = Assert.Single(turn);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":142,"gS":3,""", snapshot, StringComparison.Ordinal);
        Assert.Contains(""","b":{"eid":1,"v":50000}}]""", snapshot, StringComparison.Ordinal);
        Assert.Equal(1, rounds.PositionReads - reads);
    }

    // ---- N2R-2: a debt ends for the notices that WENT OUT with an answer the send queue took, and for no other ----

    /// <summary>
    /// The review's sequence at the narrator: the refund is told while the 1005's snapshot is being read. The notice is
    /// handed to the zone's new watcher, live — and goes out with this very answer, which says so. A round refunded
    /// after the answer was taken from the watcher is in no answer: handing that answer to the socket ends the first
    /// debt and leaves the second. ("Every notice this zone was handed" used to end both: the second went out with
    /// nothing, and a 1005 queued behind it then threw it away with its watcher.)
    /// </summary>
    [Fact]
    public async Task A_refund_told_while_a_1005_is_read_goes_out_with_its_answer_and_one_told_once_the_answer_was_taken_stays_owed()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        var zone = new RecordingZone(WebSocketMessageType.Binary);

        rounds.PositionHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reads = rounds.PositionReads;
        var answering = harness.Narrator.Watch(7, zone).AnswerOwnAsync(WebSocketMessageType.Binary, Ct).AsTask();
        await EventuallyAsync(() => rounds.PositionReads > reads);
        // Refunded while that read waits: the zone's watcher is handed the notice, and a turn is queued for it.
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        await EventuallyAsync(() => zone.Wakes.Count == 1);
        rounds.PositionHold.SetResult();

        var answer = await answering;

        Assert.Equal(2, answer.Frames.Length);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":41,""", zone.Decoded(answer.Frames[0]), StringComparison.Ordinal);
        Assert.Equal(Refunded41, zone.Decoded(answer.Frames[1]));
        Assert.Equal([41L], answer.Notices);

        // Before the socket has queued it, the next round is refunded too: told live, to this zone and to the probe's.
        const string Refunded42 = """[5,{"cmd":1,"mgs":"Phiên #42 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]""";
        rounds.Positions(420, Position(7, Side.Tai, 5_000), Position(9, Side.Xiu, 5_000));
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        await probe.UntilAsync("""[5,{"cmd":1002,"sid":42}]""");
        rounds.Show(Voided(OpenRound(42, clock.GetUtcNow())) with { VoidedAt = clock.GetUtcNow() });
        Assert.Equal([Refunded42], await probe.TurnAsync());

        // The answer is handed to the socket: round 41's notice went out with it, round 42's did not.
        harness.Narrator.NoticesAnswered(7, answer.Notices);
        var asked = await AskedAsync(harness, 7);
        Assert.Equal(2, asked.Length);
        Assert.Equal(Refunded42, zone.Decoded(asked[1]));
        // And the zone itself is told round 42's once, by its turn — which finds round 41's gone with the answer.
        var turn = await zone.UntilAsync(Refunded42);
        Assert.Single(turn, frame => frame == Refunded42);
        Assert.DoesNotContain(Refunded41, turn);
    }

    /// <summary>
    /// The same hole on the two other doors, one coincidence more: the zone falls behind again WHILE the answer's snapshot
    /// is read (here the narrator loses its place and retells), so that snapshot goes alone — a newer one follows. What is
    /// kept does not wait for that: a notice is as true after this snapshot as after the next, goes out with the answer,
    /// and is named by it. It used to stay in the watcher while the answer ended its debt.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_answer_whose_zone_fell_behind_again_while_it_was_read_still_carries_the_notice_kept_in_its_watcher(bool byATurn)
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        RecordingZone zone;
        if (byATurn)
        {
            // The zone's own 1005 found the database away: it watches, owed its answer.
            zone = new RecordingZone(WebSocketMessageType.Binary);
            rounds.PositionFault = new TimeoutException("The database did not answer.");
            await SubscribeUnansweredAsync(harness, zone, playerId: 7);
            rounds.PositionFault = null;
        }
        else
        {
            zone = await harness.SubscribeAsync(7);
        }

        // The round is refunded and the next one opens: the notice waits, kept, in the zone's watcher — its socket's work
        // loop is busy — with the new round's frames.
        var wakes = zone.Wakes.Count;
        rounds.PositionHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        await EventuallyAsync(() => zone.Wakes.Count > wakes);
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        await probe.UntilAsync("""[5,{"cmd":1002,"sid":42}]""");

        // The answer: the zone's turn (its own 1005, tried again) or the server's, in a 1000's place. Its read by key waits.
        var reads = rounds.PositionReads;
        var answering = byATurn ? zone.TakeNowAsync().AsTask() : Frames(harness.Narrator.AnswerAsItStandsAsync(7, zone, Ct));
        await EventuallyAsync(() => rounds.PositionReads > reads);
        // While it waits the narrator loses its place — round 42 played out unseen, round 44 open: every zone is behind.
        rounds.Put(Settled(OpenRound(42, clock.GetUtcNow()), new Dice(1, 2, 3), 0));
        clock.Advance(TimeSpan.FromSeconds(140));
        rounds.Show(OpenRound(44, clock.GetUtcNow()));
        await probe.UntilAsync("""[5,{"cmd":1005,"sid":44,""");
        rounds.PositionHold.SetResult();

        var answer = await answering;

        Assert.Equal(2, answer.Length);
        // Round 42 as it was told when the read began — its betting time over by now, on this host's clock.
        Assert.StartsWith("""[5,{"cmd":1005,"sid":42,"gS":1,""", zone.Decoded(answer[0]), StringComparison.Ordinal);
        Assert.Equal(Refunded41, zone.Decoded(answer[1]));
        if (!byATurn)
        {
            // As TaiXiuSubscribeCommand.Hand does once the send queue took it; a turn's socket has said so itself.
            harness.Narrator.NoticesAnswered(7, [41]);
        }

        Assert.Single(await AskedAsync(harness, 7));
        // The newer snapshot follows, alone: the notice left with the answer.
        Assert.StartsWith("""[5,{"cmd":1005,"sid":44,""", Assert.Single(await zone.UntilAsync("""[5,{"cmd":1005,"sid":44,""")), StringComparison.Ordinal);
    }

    private static async Task<Outgoing[]> Frames(ValueTask<ZoneAnswer> answer) => (await answer).Frames;

    /// <summary>
    /// What a socket was sent is that socket's memory, not one watcher's. A zone that TOOK the notice as the refund
    /// happened, and then sends a 1005 of its own on the same connection — a tab return, the window opened — is not sent
    /// the same words again: its client read them before it asked. And that answer ends the debt: the first request of
    /// the client's own after the notice went out is the proof this host was waiting for. (It was told a second time, by
    /// design, for want of that proof: "twice" was the ordinary case for a bettor who switched tabs within ten minutes.)
    /// A NEW socket has been sent nothing: its answer carries the notice.
    /// </summary>
    [Fact]
    public async Task A_zone_that_took_the_notice_as_it_happened_is_not_sent_it_again_by_its_next_1005_on_the_same_socket_and_that_answer_ends_the_debt()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000), Position(8, Side.Xiu, 5_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(7);
        var other = await harness.SubscribeAsync(8);
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        Assert.Equal([Refunded41], await zone.TurnAsync());
        Assert.Equal([Refunded41], await other.TurnAsync());
        // Told by a turn, which answers nothing: still owed — to a socket that has not been sent it.
        Assert.Equal(2, (await AskedAsync(harness, 7)).Length);

        // The same socket's own 1005: a new watcher, the snapshot alone — and the notice it had taken is named by the answer.
        var answer = await harness.Narrator.Watch(7, zone).AnswerOwnAsync(WebSocketMessageType.Binary, Ct);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":41,"gS":1,""", zone.Decoded(Assert.Single(answer.Frames)), StringComparison.Ordinal);
        Assert.Equal([41L], answer.Notices);
        harness.Narrator.NoticesAnswered(7, answer.Notices);
        Assert.Single(await AskedAsync(harness, 7));

        // The socket logs in as another player — player 8, who took its own on another socket: this one has been sent
        // nothing of player 8's, and its answer carries the notice.
        var asAnother = await harness.Narrator.Watch(8, zone).AnswerOwnAsync(WebSocketMessageType.Binary, Ct);
        Assert.Equal(2, asAnother.Frames.Length);
        Assert.Equal(Refunded41, zone.Decoded(asAnother.Frames[1]));
    }
}
