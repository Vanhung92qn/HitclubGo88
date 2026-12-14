using System.Net.WebSockets;
using Games.TaiXiu;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using static Platform.GameHost.Realtime.SocketConnection;
using Platform.GameHost.Realtime.Dialects;
using Platform.GameHost.Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Review P5.6, C-6: the notice of a refunded round (E8-i) was told once, to the zones watching at that instant. A host that
/// dies across a round's close is the main cause of a refund — and its players come back seconds later, to a new round:
/// their bet gone from the table, their balance back, not a word. Every bettor is owed the notice for
/// <see cref="TaiXiuNarrator.RefundNoticeOwed"/>, whether this narrator saw the refund or not, until it went out with the
/// answer to a 1005 of the player's own (round 2, NC-6: "told" used to mean handed to a zone — a socket nobody read).
/// </summary>
public sealed partial class TaiXiuNarratorTests
{
    private const string Refunded41 = """[5,{"cmd":1,"mgs":"Phiên #41 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]""";

    private const string Snapshot42 = """[5,{"cmd":1005,"sid":42,"gS":2,""";

    [Fact]
    public async Task A_bettor_back_after_its_round_was_refunded_and_the_next_one_opened_is_told_with_its_snapshot_once()
    {
        // The host died across the close of round 41. Started again, its narrator's first read already shows round 42.
        var rounds = AfterARefundNobodySaw();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(1)));
        // A player who had no bet in it: its snapshot, and nothing else.
        await harness.SubscribeAsync(9);

        var (_, bettor) = await harness.AnsweredAsync(7);
        Assert.Equal(2, bettor.Length);
        Assert.StartsWith(Snapshot42, bettor[0], StringComparison.Ordinal);
        Assert.Equal(Refunded41, bettor[1]);

        // The same player asking again — a second 1005, another tab, a reconnection: told once.
        Assert.StartsWith(Snapshot42, Assert.Single((await harness.AnsweredAsync(7)).Answer), StringComparison.Ordinal);
        // The round's other bettor, on a JSON socket: in its codec.
        var (_, other) = await harness.AnsweredAsync(8, WebSocketMessageType.Text);
        Assert.Equal(2, other.Length);
        Assert.Equal(Refunded41, other[1]);
        // The round's bettors were read once, for however many zones ask.
        Assert.Equal(1, rounds.RefundedReads);
    }

    /// <summary>
    /// A 1005 that comes before the narrator's first read has nothing to be answered with — and is owed its answer: the
    /// narrator's first telling brings it, read by key, with the notice behind it. That turn is the answer to a request
    /// of the player's own, so the debt ends once the socket queued it. (It used to be a PUSHED snapshot, which ends no
    /// debt: the player was told again at its next own 1005 — review of the narrator's second batch, N2C-2.)
    /// </summary>
    [Fact]
    public async Task A_zone_that_asked_before_the_narrators_first_read_is_told_with_the_answer_the_first_telling_brings_and_owed_no_longer_once_that_was_taken()
    {
        var rounds = AfterARefundNobodySaw();
        rounds.LatestHold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(1)));
        var zone = new RecordingZone(WebSocketMessageType.Binary);
        Assert.Empty((await harness.Narrator.Watch(7, zone).AnswerOwnAsync(WebSocketMessageType.Binary, Ct)).Frames);
        var reads = rounds.PositionReads;

        rounds.LatestHold.SetResult();

        var answered = await zone.TurnAsync();
        Assert.Equal(2, answered.Length);
        Assert.StartsWith(Snapshot42, answered[0], StringComparison.Ordinal);
        Assert.Equal(Refunded41, answered[1]);
        Assert.Equal(1, rounds.PositionReads - reads);
        Assert.True(await zone.NothingToldAsync(), "The notice of a refunded round was told twice.");

        // The socket queued that turn: the answer to its own 1005 went out, and the player is owed the notice no longer.
        Assert.Single(await AskedAsync(harness, 7));
        // The round's other bettor still is.
        Assert.Equal(2, (await AskedAsync(harness, 8)).Length);
    }

    [Fact]
    public async Task A_bettor_who_was_not_watching_when_its_round_was_refunded_is_told_with_its_next_snapshot()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000), Position(8, Side.Xiu, 3_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var watching = await harness.SubscribeAsync(8);

        // Refunded under the narrator's eyes: the bettor who is watching is told as it happens.
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        Assert.Equal([Refunded41], await watching.TurnAsync());
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await watching.TurnAsync());

        // The bettor who was away comes back into the next round.
        var (_, back) = await harness.AnsweredAsync(7);
        Assert.Equal(2, back.Length);
        Assert.StartsWith(Snapshot42, back[0], StringComparison.Ordinal);
        Assert.Equal(Refunded41, back[1]);
        // The one told as it happened sends a 1005 of its own — a tab, a reconnection: told again with that answer, the
        // only proof this host has that somebody took it; and never after.
        var (_, again) = await harness.AnsweredAsync(8);
        Assert.Equal(2, again.Length);
        Assert.Equal(Refunded41, again[1]);
        Assert.StartsWith(Snapshot42, Assert.Single((await harness.AnsweredAsync(8)).Answer), StringComparison.Ordinal);
    }

    /// <summary>
    /// NC-6, the review's scenario: the player's phone lost its connection before the refund; this host still holds the
    /// socket, and its zone is "told" the notice as it happens — to nobody. The player reconnects seconds later.
    /// </summary>
    [Fact]
    public async Task A_bettor_told_through_a_socket_nobody_reads_is_told_again_with_the_answer_to_its_own_1005()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        // Its turns are never taken: nobody reads that socket.
        await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await probe.TurnAsync());

        var (_, back) = await harness.AnsweredAsync(7);

        Assert.Equal(2, back.Length);
        Assert.StartsWith(Snapshot42, back[0], StringComparison.Ordinal);
        Assert.Equal(Refunded41, back[1]);
    }

    /// <summary>
    /// The other way a notice told live was lost: a second 1005 of the same socket, waiting in its work queue at the
    /// refund, replaces the watcher that holds the notice — and its answer came without it.
    /// </summary>
    [Fact]
    public async Task A_1005_that_replaces_the_watcher_holding_the_notice_is_answered_with_it()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await probe.TurnAsync());

        // The zone's next 1005, served before the turn that held the notice: the old watcher is dropped with what waited.
        var answer = await harness.Narrator.Watch(7, zone).AnswerOwnAsync(WebSocketMessageType.Binary, Ct);

        Assert.Equal(2, answer.Frames.Length);
        Assert.Equal(Refunded41, zone.Decoded(answer.Frames[1]));
        // And it says so: the debt of that round's notice ends when the send queue takes this answer.
        Assert.Equal([41L], answer.Notices);
    }

    /// <summary>A zone that stays connected is told once: by its frames as the refund happens, and by no snapshot it is pushed after.</summary>
    [Fact]
    public async Task A_zone_told_the_notice_as_it_happened_is_not_told_again_by_the_snapshots_it_is_pushed()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        var chat = new ScriptedChat();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock, chat);
        var zone = await harness.SubscribeAsync(7);
        var probe = await harness.SubscribeAsync(9);
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        Assert.Equal([Refunded41], await zone.TurnAsync());
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await zone.TurnAsync());
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await probe.TurnAsync());

        // Twice behind, twice a snapshot — the player still owed the notice all the while — and no notice with either.
        var first = await PushedTurnAsync(zone, probe, chat, clock);
        var second = await PushedTurnAsync(zone, probe, chat, clock);
        Assert.StartsWith(Snapshot42, first[0], StringComparison.Ordinal);
        Assert.StartsWith(Snapshot42, second[0], StringComparison.Ordinal);
        Assert.DoesNotContain(Refunded41, first.Concat(second));
        // Nor did a snapshot it was PUSHED answer anything, however many turns followed it: its player is owed the notice
        // still — a 1005 of its own brings it.
        Assert.Equal(2, (await AskedAsync(harness, 7)).Length);
    }

    /// <summary>
    /// What ends the debt is the answer HANDED to the socket (TaiXiuSubscribeCommand), not the answer read: a socket whose
    /// send queue is full — its client stopped reading — takes nothing, and the player who comes back is still owed.
    /// </summary>
    [Fact]
    public async Task The_notice_is_owed_until_an_answer_to_the_players_own_1005_was_handed_to_its_socket()
    {
        var rounds = AfterARefundNobodySaw();
        await using var harness = await NarratorHarness.StartedAsync(rounds, new SteppedClock(Opened + TimeSpan.FromSeconds(1)));
        await harness.SubscribeAsync(9);
        var command = new TaiXiuSubscribeCommand(harness.Narrator, TaiXiuClassicSunwinWire.Instance);

        // A socket that takes nothing more: the answer, with the notice in it, does not fit.
        var full = new SocketConnection(null!, TimeProvider.System, NullLogger.Instance, RealtimeMetrics.Unread, SunwinSocketDialect.Instance);
        Assert.Null(full.Enqueue(new Outgoing[SendQueueCapacity]));
        Assert.Equal(Closing.TooSlow, await command.HandleAsync(Subscription(new RecordingZone(WebSocketMessageType.Binary), playerId: 7, full), Ct));
        Assert.Equal(2, (await AskedAsync(harness, 7)).Length);

        // One that takes it: owed no longer.
        var taking = new SocketConnection(null!, TimeProvider.System, NullLogger.Instance, RealtimeMetrics.Unread, SunwinSocketDialect.Instance);
        Assert.Null(await command.HandleAsync(Subscription(new RecordingZone(WebSocketMessageType.Binary), playerId: 7, taking), Ct));
        Assert.Single(await AskedAsync(harness, 7));
        // The round's other bettor still is.
        Assert.Equal(2, (await AskedAsync(harness, 8)).Length);
    }

    /// <summary>What a 1005 of <paramref name="playerId"/> would be answered with now — read, and handed to no socket.</summary>
    private static async Task<Outgoing[]> AskedAsync(NarratorHarness harness, long playerId)
    {
        var answer = await harness.Narrator.Watch(playerId, new RecordingZone(WebSocketMessageType.Binary)).AnswerOwnAsync(WebSocketMessageType.Binary, Ct);
        Assert.NotEmpty(answer.Frames);
        return answer.Frames;
    }

    [Fact]
    public async Task A_narrator_that_starts_on_a_refunded_round_owes_its_notice_and_tells_it_once()
    {
        // Its first read falls between the refund and the next round's opening.
        var rounds = new ScriptedRounds();
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() - TimeSpan.FromSeconds(2) });
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        await harness.SubscribeAsync(9);

        var (zone, back) = await harness.AnsweredAsync(7);
        Assert.Equal(2, back.Length);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":41,"gS":1,""", back[0], StringComparison.Ordinal);
        Assert.Equal(Refunded41, back[1]);

        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await zone.TurnAsync());
    }

    /// <summary>Ten minutes from the refund, to the millisecond: a bound on what the host remembers, not a promise for ever.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task The_notice_is_owed_for_ten_minutes_after_the_refund_and_not_a_millisecond_longer(int millisecondsPast, bool told)
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);
        rounds.Show(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        rounds.Show(OpenRound(42, clock.GetUtcNow()));
        Assert.Equal(["""[5,{"cmd":1002,"sid":42}]""", ZeroTotals], await probe.TurnAsync());

        clock.Advance(TaiXiuNarrator.RefundNoticeOwed + TimeSpan.FromMilliseconds(millisecondsPast));

        var (_, back) = await harness.AnsweredAsync(7);
        Assert.Equal(told ? 2 : 1, back.Length);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":42,""", back[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refund_seen_as_it_happened_and_found_again_among_the_sessions_passed_over_is_told_once()
    {
        var rounds = new ScriptedRounds();
        rounds.Show(OpenRound(41));
        rounds.Positions(410, Position(7, Side.Tai, 5_000), Position(8, Side.Xiu, 3_000));
        var clock = new SteppedClock(Opened + TimeSpan.FromSeconds(10));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var watching = await harness.SubscribeAsync(8);

        // Between two reads: round 41 refunded, round 42 played out, round 43 open. The narrator reads the end of the round
        // it had told — a refund: its notice — and then everything it passed over.
        rounds.Put(Voided(OpenRound(41)) with { VoidedAt = clock.GetUtcNow() });
        rounds.Put(Settled(OpenRound(42, clock.GetUtcNow()), new Dice(1, 2, 3), 0));
        clock.Advance(TimeSpan.FromSeconds(70));
        rounds.Show(OpenRound(43, clock.GetUtcNow()));

        var frames = new List<string>();
        while (!frames.Exists(frame => frame.StartsWith("""[5,{"cmd":1005,"sid":43,""", StringComparison.Ordinal)))
        {
            frames.AddRange(await watching.TurnAsync());
        }

        Assert.True(await watching.NothingToldAsync(), "The notice of a refunded round was told twice.");
        Assert.Single(frames, frame => frame == Refunded41);
        // The bettor who was away is still owed it — once.
        var (_, back) = await harness.AnsweredAsync(7);
        Assert.Equal(Refunded41, Assert.Single(back[1..]));
    }

    /// <summary>
    /// The bettors of refunded rounds are read only when a session the narrator passed over has no dice: on an ordinary
    /// start, and on an ordinary catch-up, nothing more is read than before.
    /// </summary>
    [Fact]
    public async Task No_refund_is_looked_for_while_every_session_passed_over_has_its_dice_or_was_refunded_too_long_ago()
    {
        var rounds = new ScriptedRounds();
        var clock = new SteppedClock(Opened);
        // Round 38 was refunded twenty minutes ago; the rounds since were played out.
        var longAgo = Opened - TimeSpan.FromMinutes(21);
        rounds.Put(Settled(OpenRound(37, longAgo - TimeSpan.FromSeconds(130)), new Dice(1, 2, 3), 0));
        rounds.Put(Voided(OpenRound(38, longAgo - TimeSpan.FromSeconds(65))));
        rounds.Positions(380, Position(7, Side.Tai, 5_000));
        rounds.Put(Settled(OpenRound(39, longAgo), new Dice(1, 2, 3), 0));
        rounds.Put(Settled(OpenRound(40, Opened - TimeSpan.FromSeconds(130)), new Dice(1, 2, 3), 0));
        rounds.Put(Settled(OpenRound(41, Opened - TimeSpan.FromSeconds(65)), new Dice(1, 2, 3), 0));
        rounds.Show(OpenRound(42));
        await using var harness = await NarratorHarness.StartedAsync(rounds, clock);
        var probe = await harness.SubscribeAsync(9);

        // A catch-up over a round played out between two reads.
        rounds.Put(Settled(OpenRound(42), new Dice(1, 2, 3), 0));
        clock.Advance(TimeSpan.FromSeconds(70));
        rounds.Show(OpenRound(43, clock.GetUtcNow()));
        Assert.StartsWith("""[5,{"cmd":1005,"sid":43,""", Assert.Single(await probe.TurnAsync()), StringComparison.Ordinal);

        Assert.Equal(0, rounds.RefundedReads);
        Assert.StartsWith("""[5,{"cmd":1005,"sid":43,""", Assert.Single((await harness.AnsweredAsync(7)).Answer), StringComparison.Ordinal);
    }

    /// <summary>
    /// The rounds as a host finds them when it starts again after dying across a close: round 40 played out, round 41
    /// refunded twenty seconds ago — players 7 and 8 had bet in it — and round 42 open.
    /// </summary>
    private static ScriptedRounds AfterARefundNobodySaw()
    {
        var rounds = new ScriptedRounds();
        rounds.Put(Settled(OpenRound(40, Opened - TimeSpan.FromSeconds(140)), new Dice(1, 2, 3), 0));
        rounds.Put(Voided(OpenRound(41, Opened - TimeSpan.FromSeconds(70))));
        rounds.Positions(410, Position(7, Side.Tai, 5_000), Position(8, Side.Xiu, 3_000));
        rounds.Show(OpenRound(42));
        return rounds;
    }
}
