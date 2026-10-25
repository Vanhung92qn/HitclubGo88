using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Ledger;
using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The parts a host gives its tables (docs/THIET-KE-P6.md §5.2, §5.3, §5.6, §5.8; check V20): the two lanes of a table's
/// mailbox, the one clock of every table, the round ids drawn ahead of need, and the number that names a pool.
/// </summary>
public sealed class TableHostPartsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- The mailbox.

    [Fact]
    public void The_internal_lane_is_read_before_the_players_whatever_arrived_first()
    {
        var mailbox = new TableMailbox();
        Assert.Equal(Delivery.Taken, mailbox.TryPost(new BalanceSeen(new PlayerBalances(1, 5, 1, 0, 0))));
        Assert.Equal(Delivery.Taken, mailbox.TryPost(new BalanceSeen(new PlayerBalances(2, 5, 1, 0, 0))));
        Assert.True(mailbox.Post(new ClockDue(7)));
        Assert.True(mailbox.Post(new Stop()));

        var order = new List<string>();
        while (mailbox.TryTake(out var message))
        {
            order.Add(message.GetType().Name);
        }

        Assert.Equal(["ClockDue", "Stop", "BalanceSeen", "BalanceSeen"], order);
        Assert.Equal(4, mailbox.Taken);
    }

    [Fact]
    public void A_sender_that_floods_fills_its_own_share_of_the_players_lane_and_nobody_elses_message_is_refused_for_it()
    {
        var mailbox = new TableMailbox();
        var flood = Enumerable.Range(0, 10_000).Select(_ => mailbox.TryPost(new BalanceSeen(new PlayerBalances(1, 5, 1, 0, 0)))).ToList();

        // The flooder: its share, and the rest dropped — its cost alone.
        Assert.Equal(TableMailbox.PlayerShare, flood.Count(delivery => delivery == Delivery.Taken));
        Assert.Equal(10_000 - TableMailbox.PlayerShare, flood.Count(delivery => delivery == Delivery.Full));

        // Everybody else still gets in; and the table's own messages are not counted at all.
        Assert.Equal(Delivery.Taken, mailbox.TryPost(new BalanceSeen(new PlayerBalances(2, 5, 1, 0, 0))));
        Assert.True(mailbox.Post(new ClockDue(1)));
        Assert.Equal(TableMailbox.PlayerShare + 2, mailbox.Depth);

        // Taken, a message gives its place back to its sender.
        Assert.True(mailbox.TryTake(out _));
        Assert.True(mailbox.TryTake(out _));
        Assert.Equal(Delivery.Taken, mailbox.TryPost(new BalanceSeen(new PlayerBalances(1, 5, 1, 0, 0))));
        Assert.Equal(Delivery.Full, mailbox.TryPost(new BalanceSeen(new PlayerBalances(1, 5, 1, 0, 0))));
    }

    [Fact]
    public void A_players_lane_that_is_full_to_its_bound_still_lets_every_message_of_the_tables_own_through()
    {
        var mailbox = new TableMailbox();
        for (var player = 1; mailbox.Depth < TableMailbox.PlayersCapacity; player++)
        {
            for (var sent = 0; sent < TableMailbox.PlayerShare; sent++)
            {
                mailbox.TryPost(new BalanceSeen(new PlayerBalances(player, 5, 1, 0, 0)));
            }
        }

        Assert.Equal(TableMailbox.PlayersCapacity, mailbox.Depth);
        Assert.Equal(Delivery.Full, mailbox.TryPost(new BalanceSeen(new PlayerBalances(999, 5, 1, 0, 0))));

        // A clock that came due, a binding that ended, the host retiring and stopping: never refused, and read first.
        Assert.True(mailbox.Post(new ClockDue(1)));
        Assert.True(mailbox.Post(new BindingDetached(new RoomBinding(1, 0, 1))));
        Assert.True(mailbox.Post(new Retire()));
        Assert.True(mailbox.Post(new Stop()));
        Assert.Equal(["ClockDue", "BindingDetached", "Retire", "Stop"], Enumerable.Range(0, 4).Select(_ => mailbox.TryTake(out var message) ? message.GetType().Name : ""));
    }

    [Fact]
    public async Task A_clock_a_dropped_socket_a_retirement_and_a_stop_reach_a_table_whose_players_lane_is_full()
    {
        // The table waits for a slow hold; meanwhile a seat floods its lane, the round's... nothing of the table's own is lost.
        await using var world = await TableWorld.CreateAsync(new LowCardPays(), stake: 100, seats: 4);
        var owner = await world.SitAsync(1001);
        var guest = await world.SitAsync(1002);
        var third = await world.SitAsync(1003);
        await world.ReadyAsync(guest);
        world.Store.Gate = new TaskCompletionSource();
        world.Post(owner, TableWire.Ready);
        var turn = world.TurnAsync();
        await world.Store.ArrivedAsync();

        var flooded = Enumerable.Range(0, 5_000).Count(_ => world.Post(guest, LowCardPays.Show) == Delivery.Taken);
        Assert.Equal(TableMailbox.PlayerShare, flooded);
        Assert.Equal(5_000 - TableMailbox.PlayerShare, world.Meter.Sum("tables.mailbox.dropped"));

        // Another seat's message still gets in, and the table's own messages too.
        Assert.Equal(Delivery.Taken, world.Post(third, TableWire.Ready));
        Assert.True(world.Table.Post(new BindingDetached(third.Binding)));
        Assert.True(world.Table.Post(new Stop()));

        world.Store.Gate.SetResult();
        await turn;

        // The hold ended, the round was dealt — and then the stop, read before any of the flood: voided, closed.
        Assert.Single(guest.Watch.Of(LowCardPays.Hand));
        Assert.Equal(CardRoundStatus.Voided, world.Store.StatusOf(world.Store.Rounds.Single()));
        Assert.True(world.Table.Glance.Closed);
        Assert.Empty(guest.Watch.Of(LowCardPays.YouShowed));
    }

    // ---- The clock.

    [Fact]
    public void The_clock_tells_each_table_at_its_deadline_in_the_order_they_come_due_and_never_before()
    {
        var time = new StagedClock(DateTimeOffset.UnixEpoch);
        var clock = new TableClock(time);
        var first = new Target();
        var second = new Target();
        var late = clock.Schedule(first, TimeSpan.FromSeconds(21));
        var soon = clock.Schedule(second, TimeSpan.FromSeconds(5));
        var same = clock.Schedule(first, TimeSpan.FromSeconds(5));

        Assert.Equal(0, clock.FireDue());
        time.Advance(TimeSpan.FromSeconds(5) - TimeSpan.FromTicks(1));
        Assert.Equal(0, clock.FireDue());
        time.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(2, clock.FireDue());
        Assert.Equal([same], first.Due);
        Assert.Equal([soon], second.Due);
        Assert.Equal(1, clock.Pending);

        time.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal(1, clock.FireDue());
        Assert.Equal([same, late], first.Due);
    }

    [Fact]
    public void Deadlines_are_measured_on_the_processs_monotonic_clock_a_wall_clock_that_jumps_plays_nobodys_turn()
    {
        var time = new JumpyClock();
        var clock = new TableClock(time);
        var table = new Target();
        clock.Schedule(table, TimeSpan.FromSeconds(21));

        // The wall clock leaps three hours ahead (an NTP step, a suspended machine's guess): nothing is due.
        time.Wall += TimeSpan.FromHours(3);
        Assert.Equal(0, clock.FireDue());

        // It leaps back six hours while 21 s really pass: the deadline is due, to the tick.
        time.Wall -= TimeSpan.FromHours(6);
        time.Stamp += 20_999;
        Assert.Equal(0, clock.FireDue());
        time.Stamp += 1;
        Assert.Equal(1, clock.FireDue());
    }

    /// <summary>A clock whose wall time a test moves apart from its monotonic time (a thousand stamps a second).</summary>
    private sealed class JumpyClock : TimeProvider
    {
        public DateTimeOffset Wall { get; set; } = DateTimeOffset.UnixEpoch;

        public long Stamp { get; set; } = 5_000;

        public override long TimestampFrequency => 1_000;

        public override long GetTimestamp() => Stamp;

        public override DateTimeOffset GetUtcNow() => Wall;
    }

    [Fact]
    public void A_table_whose_telling_throws_loses_its_own_deadline_is_told_it_is_faulty_and_every_other_table_is_told_all_the_same()
    {
        var time = new StagedClock(DateTimeOffset.UnixEpoch);
        var clock = new TableClock(time);
        var broken = new Target { Throws = true };
        var before = new Target();
        var after = new Target();
        clock.Schedule(before, TimeSpan.FromSeconds(1));
        clock.Schedule(broken, TimeSpan.FromSeconds(2));
        var due = clock.Schedule(after, TimeSpan.FromSeconds(3));

        time.Advance(TimeSpan.FromSeconds(3));
        Assert.Equal(3, clock.FireDue());

        Assert.Single(before.Due);
        Assert.Equal([due], after.Due);
        Assert.Equal(1, broken.Failed);
    }

    [Fact]
    public async Task The_clocks_loop_sleeps_to_the_nearest_deadline_wakes_for_a_nearer_one_goes_on_after_a_table_that_throws_and_ends_only_when_told()
    {
        var time = new StagedClock(DateTimeOffset.UnixEpoch);
        var clock = new TableClock(time);
        var table = new Target();
        var broken = new Target { Throws = true };
        using var stop = new CancellationTokenSource();
        var loop = clock.RunAsync(stop.Token);

        clock.Schedule(table, TimeSpan.FromSeconds(20));
        await time.AsleepAsync(1);
        time.Advance(TimeSpan.FromSeconds(19));
        Assert.Empty(table.Due);

        // A nearer deadline — of a table that throws — and one right after it: the loop is not asleep to the old one.
        clock.Schedule(broken, TimeSpan.FromMilliseconds(100));
        var next = clock.Schedule(table, TimeSpan.FromMilliseconds(200));
        await StagedClock.InRealTimeAsync(() => clock.Pending == 3 && time.Asleep == 1, () => "The loop never slept to the nearer deadline.");
        time.Advance(TimeSpan.FromMilliseconds(100));
        await StagedClock.InRealTimeAsync(() => broken.Failed == 1 && time.Asleep == 1, () => "The table that throws was never told.");
        time.Advance(TimeSpan.FromMilliseconds(100));
        await StagedClock.InRealTimeAsync(() => table.Due.Count == 1, () => "The loop died with the table that threw.");
        Assert.Equal([next], table.Due);
        Assert.False(loop.IsCompleted);

        await stop.CancelAsync();
        await loop;
    }

    private sealed class Target : IClockTarget
    {
        private readonly List<long> _due = [];
        private int _failed;

        public bool Throws { get; init; }

        public IReadOnlyList<long> Due
        {
            get
            {
                lock (_due)
                {
                    return [.. _due];
                }
            }
        }

        public int Failed => Volatile.Read(ref _failed);

        public void ClockDue(long deadline)
        {
            if (Throws)
            {
                throw new InvalidOperationException("This table's lane is broken.");
            }

            lock (_due)
            {
                _due.Add(deadline);
            }
        }

        public void ClockFailed(Exception fault) => Interlocked.Increment(ref _failed);
    }

    // ---- The round ids.

    [Fact]
    public async Task Round_ids_come_from_the_databases_sequence_in_blocks_drawn_ahead_of_need_and_no_id_is_ever_given_twice()
    {
        var store = new FakeTableStore();
        var pool = new RoundIdPool(store, RetryJitter.None, new StagedClock(DateTimeOffset.UnixEpoch), NullLogger.Instance);
        Assert.False(pool.TryTake(out _));

        using var stop = new CancellationTokenSource();
        var loop = pool.RunAsync(stop.Token);
        await StagedClock.InRealTimeAsync(() => pool.Left >= RoundIdPool.Block, () => "The pool was never filled.");

        var taken = new HashSet<long>();
        for (var deal = 0; deal < 5 * RoundIdPool.Block; deal++)
        {
            await StagedClock.InRealTimeAsync(() => pool.Left > 0, () => "The pool was never filled again.");
            Assert.True(pool.TryTake(out var id));
            Assert.True(taken.Add(id), $"round id {id} was given twice");
        }

        // Never below the low-water mark for long: a new block is drawn before the last one is used up.
        Assert.True(store.Calls.Count(call => call.What == "ids") >= 5);
        Assert.All(store.Calls.Where(call => call.What == "ids"), call => Assert.Equal(RoundIdPool.Block, call.Request));
        await stop.CancelAsync();
        await loop;
    }

    [Fact]
    public async Task While_the_database_is_away_no_id_is_drawn_a_deal_finds_none_without_waiting_and_the_pool_fills_when_it_is_back()
    {
        var store = new FakeTableStore { RoundIdsUnavailable = true };
        var time = new StagedClock(DateTimeOffset.UnixEpoch);
        var pool = new RoundIdPool(store, RetryJitter.None, time, NullLogger.Instance);
        using var stop = new CancellationTokenSource();
        var loop = pool.RunAsync(stop.Token);

        await time.AsleepAsync(1);
        Assert.False(pool.TryTake(out _));
        time.Advance(RoundIdPool.RetryPause);
        await time.AsleepAsync(1);
        Assert.Equal(2, store.Calls.Count(call => call.What == "ids"));

        store.RoundIdsUnavailable = false;
        time.Advance(RoundIdPool.RetryPause);
        await StagedClock.InRealTimeAsync(() => pool.Left == RoundIdPool.Block, () => "The pool was never filled.");
        Assert.True(pool.TryTake(out var id));
        Assert.True(id > 0);
        await stop.CancelAsync();
        await loop;
    }

    [Fact]
    public async Task A_pool_whose_loop_dies_says_so_once_where_an_operator_reads_and_hands_the_fault_on()
    {
        // Whatever ends the loop — here the store throws what its contract never does — the pool will not fill again:
        // every start of every table of the host reads "busy" from then on. One Error line says so, and the fault goes
        // on to whoever supervises the loop (the host, step P6.6).
        var store = new FakeTableStore { RoundIdsThrow = new InvalidOperationException("the ace of spades") };
        var log = new RecordingLogger();
        var pool = new RoundIdPool(store, RetryJitter.None, new StagedClock(DateTimeOffset.UnixEpoch), log);

        await Assert.ThrowsAsync<InvalidOperationException>(() => pool.RunAsync(Ct));

        var line = Assert.Single(log.Errors);
        Assert.Contains("The pool of round ids stopped", line, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException", line, StringComparison.Ordinal);
        Assert.DoesNotContain("spades", line, StringComparison.Ordinal);
        Assert.False(pool.TryTake(out _));

        // The host's end is no fault of the pool: its loop ends, and nothing is said.
        var quiet = new RecordingLogger();
        using var stop = new CancellationTokenSource();
        var loop = new RoundIdPool(new FakeTableStore(), RetryJitter.None, new StagedClock(DateTimeOffset.UnixEpoch), quiet).RunAsync(stop.Token);
        await stop.CancelAsync();
        await loop;
        Assert.Empty(quiet.Errors);
    }

    // ---- The pool number.

    [Fact]
    public void A_pool_number_names_a_game_a_stake_a_size_and_new_or_not_lives_above_every_table_id_and_reads_back_exactly()
    {
        foreach (var game in new[] { 0, 1, 2, 97, 4_095 })
        {
            foreach (var stake in new[] { 0, 1, 14, 63 })
            {
                foreach (var seats in new[] { 2, 4, 9, 15 })
                {
                    foreach (var createNew in new[] { false, true })
                    {
                        var pool = new PoolNumber(game, stake, seats, createNew);
                        var number = pool.Encode();
                        Assert.InRange(number, TableWire.FirstPoolNumber, (long)int.MaxValue);
                        Assert.True(PoolNumber.TryDecode(number, out var read));
                        Assert.Equal(pool, read);
                    }
                }
            }
        }

        // What no pool has: a table's own id, a number past the last pool, a negative one.
        Assert.False(PoolNumber.TryDecode(48_211, out _));
        Assert.False(PoolNumber.TryDecode(TableWire.FirstPoolNumber - 1, out _));
        Assert.False(PoolNumber.TryDecode(new PoolNumber(4_095, 63, 15, true).Encode() + 1, out _));
        Assert.False(PoolNumber.TryDecode(-1, out _));
        Assert.False(PoolNumber.TryDecode(long.MaxValue, out _));
        Assert.Throws<InvalidOperationException>(() => new PoolNumber(4_096, 0, 2, false).Encode());
        Assert.Equal(TableWire.FirstPoolNumber + 2_120, new PoolNumber(GameId: 1, StakeIndex: 2, Seats: 4, CreateNew: false).Encode());
    }
}
