using System.Text.Json.Nodes;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Protocol;

namespace Platform.GameHost.Tests.Rooms;

/// <summary>
/// The line of ONE binding as the gateway builds it (<see cref="SeatWatch"/>; seam 3, docs/THIET-KE-P6.md §5.4, §5.9,
/// §5.11), alone: a socket that only counts the turns it is asked for stands for the session, and the clock moves by hand.
/// What the session does with a turn — the recipient check above all — is RoomFramesTests'.
/// </summary>
public sealed class SeatWatchTests
{
    private static readonly RoomBinding Binding = new(tableId: 48_211, seat: 1, playerId: 1002);
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(600);

    [Fact]
    public void A_frame_told_waits_for_the_work_loops_turn_and_one_turn_is_asked_for_however_many_wait()
    {
        var (watch, socket, _) = New();

        Assert.True(watch.Tell(Binding, Frame(1)));
        Assert.True(watch.Tell(Binding, Frame(2)));
        Assert.True(watch.Tell(Binding, Frame(3)));

        Assert.Equal(1, socket.Turns);
        Assert.Equal([1, 2, 3], Numbers(watch.TakeDue()));

        // The turn is over: what is told now asks for the next one.
        Assert.True(watch.Tell(Binding, Frame(4)));
        Assert.Equal(2, socket.Turns);
        Assert.Equal([4], Numbers(watch.TakeDue()));
        Assert.Empty(watch.TakeDue());
    }

    [Fact]
    public void Every_frame_keeps_the_binding_its_table_named_for_it()
    {
        var (watch, _, _) = New();
        var other = new RoomBinding(Binding.TableId, Binding.Seat, Binding.PlayerId);

        watch.Tell(Binding, Frame(1));
        watch.Tell(other, Frame(2));

        var due = watch.TakeDue();
        Assert.Same(Binding, due[0].To);
        Assert.Same(other, due[1].To);
    }

    [Fact]
    public void Sixty_four_frames_wait_and_the_next_one_is_refused_the_watch_dies_and_closes_its_own_socket()
    {
        var (watch, socket, _) = New();
        for (var i = 1; i <= 64; i++)
        {
            Assert.True(watch.Tell(Binding, Frame(i)));
        }

        Assert.Equal(0, socket.ClosedBehind);

        Assert.False(watch.Tell(Binding, Frame(65)));

        // No frame was skipped for a seat that stays bound: the seat's socket goes, with everything that waited.
        Assert.Equal(1, socket.ClosedBehind);
        Assert.True(watch.IsDead);
        Assert.Empty(watch.TakeDue());
        Assert.False(watch.Tell(Binding, Frame(66)));
        Assert.Equal(1, socket.ClosedBehind);
    }

    [Fact]
    public void A_full_watch_still_takes_the_last_frame_of_a_seal_and_sends_it_behind_the_sixty_four()
    {
        // A table takes a seat away from a watch whose socket is slow to take its frames: the leave frame must not be
        // the one that is lost — its page would stay at a table that is gone, with nothing said.
        var (watch, socket, _) = New();
        for (var i = 1; i <= SeatWatch.Capacity; i++)
        {
            Assert.True(watch.Tell(Binding, Frame(i)));
        }

        watch.Seal(Binding, Frame(4));

        Assert.Equal(0, socket.ClosedBehind);
        Assert.False(watch.IsDead);
        var sent = Numbers(watch.TakeDue());
        Assert.Equal(65, sent.Length);
        Assert.Equal([.. Enumerable.Range(1, 64).Select(number => (long)number), 4L], sent);

        // The one frame over the limit, and the last: sealed, it takes nothing more.
        Assert.True(watch.IsDead);
        Assert.False(watch.Tell(Binding, Frame(66)));
        Assert.Equal(0, socket.ClosedBehind);
    }

    [Fact]
    public void A_seal_whose_turn_the_work_queue_refuses_closes_the_socket_the_page_is_not_left_at_a_table_that_is_gone()
    {
        var (watch, socket, _) = New();
        Assert.True(watch.Tell(Binding, Frame(1)));
        watch.TakeDue();
        socket.RefusesTurns = true;

        watch.Seal(Binding, Frame(4));

        Assert.Equal(1, socket.ClosedBehind);
        Assert.True(watch.IsDead);
        Assert.Empty(watch.TakeDue());
    }

    [Fact]
    public void A_turn_the_work_queue_refuses_is_a_seat_behind_the_frame_is_not_taken_and_the_socket_is_closed()
    {
        var (watch, socket, _) = New();
        socket.RefusesTurns = true;

        Assert.False(watch.Tell(Binding, Frame(1)));

        Assert.Equal(1, socket.ClosedBehind);
        Assert.True(watch.IsDead);
        socket.RefusesTurns = false;
        Assert.False(watch.Tell(Binding, Frame(2)));
        Assert.Empty(watch.TakeDue());
    }

    [Fact]
    public async Task A_snapshot_goes_at_once_and_what_is_told_in_its_quiet_is_held_until_the_quiet_has_passed_then_sent_in_order()
    {
        var (watch, socket, clock) = New();

        Assert.True(watch.TellSnapshot(Binding, Frame(202), Quiet));
        Assert.Equal([202], Numbers(watch.TakeDue()));

        Assert.True(watch.Tell(Binding, Frame(1)));
        clock.Advance(TimeSpan.FromMilliseconds(300));
        Assert.True(watch.Tell(Binding, Frame(2)));
        var turns = socket.Turns;
        Assert.Empty(watch.TakeDue());

        // Not a moment before the quiet is over, whatever turn comes meanwhile.
        await clock.AsleepAsync(1);
        clock.Advance(TimeSpan.FromMilliseconds(299));
        Assert.Empty(watch.TakeDue());
        Assert.Equal(turns, socket.Turns);

        // The quiet is over: the watch asks for its turn by itself.
        clock.Advance(TimeSpan.FromMilliseconds(2));
        await StagedClock.InRealTimeAsync(() => socket.Turns == turns + 1, () => "The watch never asked for the turn of the frames it held.");
        Assert.Equal([1, 2], Numbers(watch.TakeDue()));

        // And a frame told after the quiet waits for nothing.
        Assert.True(watch.Tell(Binding, Frame(3)));
        Assert.Equal([3], Numbers(watch.TakeDue()));
    }

    [Fact]
    public void A_frame_told_before_a_snapshot_is_never_overtaken_by_it()
    {
        var (watch, _, _) = New();

        watch.Tell(Binding, Frame(1));
        watch.TellSnapshot(Binding, Frame(202), Quiet);
        watch.Tell(Binding, Frame(2));

        Assert.Equal([1, 202], Numbers(watch.TakeDue()));
    }

    [Fact]
    public void Sealed_it_sends_what_waited_then_the_last_frame_then_nothing_ever_again()
    {
        var (watch, socket, _) = New();
        watch.Tell(Binding, Frame(1));
        watch.Tell(Binding, Frame(2));

        watch.Seal(Binding, Frame(4));

        // No binding from that moment: nothing more is taken, and nobody is behind the seat.
        Assert.False(watch.IsLive);
        Assert.False(watch.IsDead);
        Assert.False(watch.Tell(Binding, Frame(3)));
        Assert.Equal(TimeSpan.MaxValue, watch.SinceLastPing);

        Assert.Equal([1, 2, 4], Numbers(watch.TakeDue()));
        Assert.True(watch.IsDead);
        Assert.Empty(watch.TakeDue());
        Assert.Equal(0, socket.ClosedBehind);
    }

    [Fact]
    public async Task The_last_frame_of_a_sealed_watch_waits_out_the_quiet_of_its_snapshot_as_any_frame_does()
    {
        // A table seals a seat without knowing whether its snapshot's quiet is over; a leave frame that reaches a page
        // still switching to the table's scene throws its player out to the main lobby with no words (probe S8-b2).
        var (watch, socket, clock) = New();
        watch.TellSnapshot(Binding, Frame(202), Quiet);
        Assert.Equal([202], Numbers(watch.TakeDue()));

        watch.Seal(Binding, Frame(4));
        var turns = socket.Turns;

        Assert.Empty(watch.TakeDue());
        Assert.False(watch.IsDead);
        await clock.AsleepAsync(1);
        clock.Advance(Quiet - TimeSpan.FromMilliseconds(1));
        Assert.Empty(watch.TakeDue());

        clock.Advance(TimeSpan.FromMilliseconds(2));
        await StagedClock.InRealTimeAsync(() => socket.Turns == turns + 1, () => "The sealed watch never asked for the turn of its last frame.");
        Assert.Equal([4], Numbers(watch.TakeDue()));
        Assert.True(watch.IsDead);
    }

    [Fact]
    public void Cancelled_it_drops_what_waited_takes_nothing_more_and_closes_no_socket()
    {
        var (watch, socket, _) = New();
        watch.Tell(Binding, Frame(1));

        watch.Cancel();

        Assert.True(watch.IsDead);
        Assert.Empty(watch.TakeDue());
        Assert.False(watch.Tell(Binding, Frame(2)));
        Assert.False(watch.TellSnapshot(Binding, Frame(202), Quiet));
        watch.Seal(Binding, Frame(4));
        Assert.Empty(watch.TakeDue());
        Assert.Equal(0, socket.ClosedBehind);
    }

    [Fact]
    public void How_long_since_the_last_ping_is_the_sockets_number_from_the_moment_the_watch_is_made_and_no_number_once_it_is_not_live()
    {
        var socket = new CountingSocket { SinceLastPing = TimeSpan.FromSeconds(7) };
        var live = new SeatWatch(socket, new StagedClock(DateTimeOffset.UnixEpoch));
        var cancelled = new SeatWatch(socket, new StagedClock(DateTimeOffset.UnixEpoch));
        var sealedOne = new SeatWatch(socket, new StagedClock(DateTimeOffset.UnixEpoch));
        var behind = new SeatWatch(socket, new StagedClock(DateTimeOffset.UnixEpoch));

        // Before anything was told through it, and before any socket made its binding its own.
        Assert.Equal(TimeSpan.FromSeconds(7), live.SinceLastPing);

        // One number a socket: every watch it made reads the same, and follows it.
        socket.SinceLastPing = TimeSpan.FromSeconds(11);
        Assert.Equal(TimeSpan.FromSeconds(11), live.SinceLastPing);
        Assert.Equal(TimeSpan.FromSeconds(11), cancelled.SinceLastPing);

        cancelled.Cancel();
        sealedOne.Seal(Binding, Frame(4));
        socket.RefusesTurns = true;
        Assert.False(behind.Tell(Binding, Frame(1)));

        Assert.Equal(TimeSpan.MaxValue, cancelled.SinceLastPing);
        Assert.Equal(TimeSpan.MaxValue, sealedOne.SinceLastPing);
        Assert.Equal(TimeSpan.MaxValue, behind.SinceLastPing);
        Assert.Equal(TimeSpan.FromSeconds(11), live.SinceLastPing);
    }

    [Fact]
    public void Nothing_a_table_calls_throws_whatever_it_is_handed()
    {
        var (watch, socket, clock) = New();

        Assert.False(watch.Tell(null!, Frame(1)));
        Assert.False(watch.Tell(Binding, null!));
        Assert.False(watch.TellSnapshot(null!, Frame(202), Quiet));
        watch.Seal(null!, Frame(4));
        Assert.True(watch.IsLive);

        // A quiet no clock could hold, and one that is no time at all: neither holds a seat's frames for good.
        Assert.True(watch.TellSnapshot(Binding, Frame(202), TimeSpan.MaxValue));
        Assert.True(watch.Tell(Binding, Frame(1)));
        Assert.True(watch.TellSnapshot(Binding, Frame(203), TimeSpan.FromTicks(-5)));
        Assert.Equal([202], Numbers(watch.TakeDue()));
        clock.Advance(SeatWatch.MostQuiet);
        Assert.Equal([1, 203], Numbers(watch.TakeDue()));

        watch.Cancel();
        watch.Cancel();
        watch.Kill();
        Assert.Equal(0, socket.ClosedBehind);
    }

    [Fact]
    public async Task A_wake_that_comes_due_after_its_socket_ended_asks_for_nothing()
    {
        var (watch, socket, clock) = New();
        using var session = new CancellationTokenSource();
        socket.Stopping = session.Token;
        watch.TellSnapshot(Binding, Frame(202), Quiet);
        watch.TakeDue();
        watch.Tell(Binding, Frame(1));
        Assert.Empty(watch.TakeDue());
        await clock.AsleepAsync(1);
        var turns = socket.Turns;

        await session.CancelAsync();

        await clock.AsleepAsync(0);
        clock.Advance(Quiet);
        Assert.Equal(turns, socket.Turns);
        Assert.Equal(0, socket.ClosedBehind);
    }

    private static (SeatWatch Watch, CountingSocket Socket, StagedClock Clock) New()
    {
        var clock = new StagedClock(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));
        var socket = new CountingSocket();
        return (new SeatWatch(socket, clock), socket, clock);
    }

    /// <summary>A frame that carries a number, in both codecs: <c>[5, {cmd: n}]</c>.</summary>
    private static WireFrame Frame(long number)
    {
        JsonArray frame = [5, new JsonObject { ["cmd"] = number }];
        return new WireFrame(WireCodec.EncodeMessagePack(frame), WireCodec.EncodeJson(frame), 5);
    }

    private static long[] Numbers(IReadOnlyList<ToldFrame> frames) =>
        [.. frames.Select(told => (long)WireCodec.DecodeJson(told.Frame.Json)![1]!["cmd"]!)];

    /// <summary>The socket of a watch, as far as a watch knows one: it counts what it is asked for.</summary>
    private sealed class CountingSocket : ISeatSocket
    {
        private int _turns;
        private int _closedBehind;

        public int Turns => Volatile.Read(ref _turns);

        public int ClosedBehind => Volatile.Read(ref _closedBehind);

        public bool RefusesTurns { get; set; }

        public TimeSpan SinceLastPing { get; set; }

        public CancellationToken Stopping { get; set; }

        public bool TryQueueTurn(SeatWatch watch)
        {
            if (RefusesTurns)
            {
                return false;
            }

            Interlocked.Increment(ref _turns);
            return true;
        }

        public void CloseBehind() => Interlocked.Increment(ref _closedBehind);
    }
}
