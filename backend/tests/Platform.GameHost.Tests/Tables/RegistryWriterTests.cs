using Platform.GameHost.Realtime;
using Platform.GameHost.Tables;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The host's registry writer (docs/THIET-KE-P6.md §5.8, §5.13; check V35): what the tables did in memory is written
/// at least once, in the order it was handed over, and NEVER dropped — a statement the database did not answer is sent
/// again after a pause that grows, with everything behind it waiting its turn; a look for a row that may exist follows
/// the garbage rule and is asked again until it has an answer; a report is recorded. Each test takes the writer's passes
/// by hand (<c>WorkAsync</c>) on a clock the test moves; the last ones run its loop.
/// </summary>
public sealed class RegistryWriterTests
{
    private static readonly TablePolicy Policy = TablePolicy.Default;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A writer over the fake store, with a memory the test writes: what holds which row.</summary>
    private sealed class Stage
    {
        public Stage()
        {
            Store = new FakeTableStore(Time);
            Writer = new RegistryWriter(Store, row => Held.GetValueOrDefault(row.Id, RowHeld.No), RetryJitter.None, Time, Policy, TableMetrics.Unread, Log);
            Table = Store.OpenTable(TableWorld.Host, LowCardPays.Id, 100, 4);
        }

        public StagedClock Time { get; } = new(new DateTimeOffset(2026, 10, 10, 9, 0, 0, TimeSpan.Zero));

        public FakeTableStore Store { get; }

        public RecordingLogger Log { get; } = new();

        public RegistryWriter Writer { get; }

        public Dictionary<long, RowHeld> Held { get; } = [];

        public long Table { get; }

        /// <summary>An open row at the stage's table: a seat somebody sat on.</summary>
        public long Row(int place, long player)
        {
            Store.Fund(player, 1_000_000);
            return Store.LeaveRow(new SeatKey(Table, place, player));
        }

        public IEnumerable<string> Statements => Store.Calls.Select(call => $"{call.What} {call.Request}");
    }

    // ---- In order, at least once, never dropped.

    [Fact]
    public async Task What_is_handed_over_is_written_in_the_order_of_the_hand_over_a_tables_seats_before_its_own_row()
    {
        var stage = new Stage();
        var (first, second) = (stage.Row(0, 1001), stage.Row(1, 1002));

        stage.Writer.SeatEnded(first);
        stage.Writer.SeatEnded(second);
        stage.Writer.TableClosed(stage.Table);
        Assert.Equal(3, stage.Writer.Queued);
        Assert.True(stage.Store.TableIsOpen(stage.Table));

        Assert.Null(await stage.Writer.WorkAsync(Ct));

        Assert.Equal([$"end seat {first}", $"end seat {second}", $"close table {stage.Table}"], stage.Statements);
        Assert.Equal(0, stage.Store.OpenSeats);
        Assert.False(stage.Store.TableIsOpen(stage.Table));
        Assert.Equal(0, stage.Writer.Queued);
        Assert.Empty(stage.Log.Lines);
    }

    [Fact]
    public async Task A_statement_the_database_did_not_answer_is_sent_again_after_a_pause_that_doubles_and_nothing_behind_it_overtakes_it()
    {
        var stage = new Stage();
        var row = stage.Row(0, 1001);
        stage.Store.RegistryUnavailable = true;
        stage.Writer.SeatEnded(row);
        stage.Writer.TableClosed(stage.Table);

        // The first attempt is not answered. It is tried again after 200 ms, 400 ms, 800 ms … and never sooner; the
        // table's own row, handed over after its seat's, waits behind it.
        var pauses = new List<TimeSpan>();
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            var again = Assert.NotNull(await stage.Writer.WorkAsync(Ct));
            pauses.Add(again);
            Assert.Equal(attempt, stage.Store.Calls.Count);

            // A pass before the pause is over sends nothing.
            stage.Time.Advance(again - TimeSpan.FromMilliseconds(1));
            Assert.Equal(TimeSpan.FromMilliseconds(1), await stage.Writer.WorkAsync(Ct));
            Assert.Equal(attempt, stage.Store.Calls.Count);
            stage.Time.Advance(TimeSpan.FromMilliseconds(1));
        }

        Assert.Equal(
            [TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(800), TimeSpan.FromMilliseconds(1_600), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)],
            pauses);
        Assert.All(stage.Store.Calls, call => Assert.Equal("end seat", call.What));
        Assert.True(stage.Store.TableIsOpen(stage.Table));
        Assert.Equal(2, stage.Writer.Queued);

        // An operator reads it at its first, second and fourth attempt — not at every one.
        Assert.Equal(3, stage.Log.Lines.Count(line => line.Line.Contains("has no answer", StringComparison.Ordinal)));

        // The database is back: both are written, in their order. Nothing was dropped.
        stage.Store.RegistryUnavailable = false;
        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.Equal(0, stage.Store.OpenSeats);
        Assert.False(stage.Store.TableIsOpen(stage.Table));
        Assert.Equal(["end seat", "close table"], stage.Store.Calls.TakeLast(2).Select(call => call.What));
        Assert.Equal(0, stage.Writer.Queued);

        // The pauses were THAT statement's: the next one that gets no answer begins with the first pause again.
        stage.Store.RegistryFails("end seat");
        stage.Writer.SeatEnded(stage.Row(1, 1002));
        Assert.Equal(Policy.RegistryRetryFirst, await stage.Writer.WorkAsync(Ct));
    }

    [Fact]
    public async Task What_a_stopping_host_waits_for_is_everything_that_was_handed_over_not_the_first_statement_of_it()
    {
        var stage = new Stage();
        var (first, second) = (stage.Row(0, 1001), stage.Row(1, 1002));
        Assert.True(stage.Writer.WhenWrittenAsync(Ct).IsCompleted);

        stage.Writer.SeatEnded(first);
        stage.Writer.SeatEnded(second);
        stage.Writer.TableClosed(stage.Table);
        stage.Store.RegistryFails("close table");

        // Two of the three are written; the third got no answer: not "written".
        var again = Assert.NotNull(await stage.Writer.WorkAsync(Ct));
        Assert.Equal(1, stage.Writer.Queued);
        Assert.False(stage.Writer.WhenWrittenAsync(Ct).IsCompleted);

        stage.Time.Advance(again);
        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.True(stage.Writer.WhenWrittenAsync(Ct).IsCompleted);
        Assert.False(stage.Store.TableIsOpen(stage.Table));
    }

    [Theory]
    [InlineData("end seat")]
    [InlineData("close table")]
    public async Task One_statement_that_fails_once_is_sent_again_and_the_rest_follow(string failing)
    {
        var stage = new Stage();
        var row = stage.Row(0, 1001);
        stage.Store.RegistryFails(failing);
        stage.Writer.SeatEnded(row);
        stage.Writer.TableClosed(stage.Table);

        var again = Assert.NotNull(await stage.Writer.WorkAsync(Ct));
        stage.Time.Advance(again);
        Assert.Null(await stage.Writer.WorkAsync(Ct));

        Assert.Equal(0, stage.Store.OpenSeats);
        Assert.False(stage.Store.TableIsOpen(stage.Table));
        Assert.Equal(3, stage.Store.Calls.Count);
    }

    [Fact]
    public async Task A_row_that_is_ended_already_and_a_table_that_is_closed_already_are_done()
    {
        var stage = new Stage();
        var row = stage.Row(0, 1001);
        await stage.Store.EndSeatAsync(row, Ct);
        await stage.Store.CloseTableAsync(stage.Table, Ct);

        // "At least once" means twice, sometimes: the second time changes nothing and is not tried a third.
        stage.Writer.SeatEnded(row);
        stage.Writer.TableClosed(stage.Table);

        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.Equal(0, stage.Writer.Queued);
    }

    // ---- The look (review FC2-1): the garbage rule, and never dropped.

    [Fact]
    public async Task A_look_ends_the_row_it_finds_by_the_rows_id_when_memory_holds_nothing_of_it()
    {
        var stage = new Stage();
        var row = stage.Row(1, 1002);

        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));
        Assert.Null(await stage.Writer.WorkAsync(Ct));

        Assert.Equal(["standing 1002", $"end seat {row}"], stage.Statements);
        Assert.False(stage.Store.HasOpenSeat(1002));
        Assert.Equal((0, 0), (stage.Writer.Queued, stage.Writer.Looking));
    }

    [Fact]
    public async Task A_look_never_ends_a_row_a_seat_keeps_the_player_sat_down_again_and_the_look_is_over()
    {
        var stage = new Stage();
        var row = stage.Row(1, 1002);
        stage.Held[row] = RowHeld.BySeat;

        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));
        Assert.Null(await stage.Writer.WorkAsync(Ct));

        Assert.Equal(["standing 1002"], stage.Statements);
        Assert.True(stage.Store.HasOpenSeat(1002));
        Assert.Equal(0, stage.Writer.Looking);
    }

    [Fact]
    public async Task A_look_never_ends_a_row_that_is_not_this_hosts_to_judge()
    {
        var stage = new Stage();
        var row = stage.Row(1, 1002);
        stage.Held[row] = RowHeld.NotOurs;

        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));
        Assert.Null(await stage.Writer.WorkAsync(Ct));

        Assert.Equal(["standing 1002"], stage.Statements);
        Assert.True(stage.Store.HasOpenSeat(1002));
        Assert.Equal(0, stage.Writer.Looking);
    }

    [Fact]
    public async Task A_look_that_meets_a_reservation_is_asked_again_until_the_reservation_is_gone_and_then_ends_the_row()
    {
        var stage = new Stage();
        var row = stage.Row(1, 1002);
        stage.Held[row] = RowHeld.ByReservation;
        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));

        // Not garbage YET: nothing is ended, and the look is kept — asked again after 1 s, 2 s, 4 s, then every 5 s.
        var pauses = new List<TimeSpan>();
        for (var pass = 0; pass < 5; pass++)
        {
            var again = Assert.NotNull(await stage.Writer.WorkAsync(Ct));
            pauses.Add(again);
            Assert.True(stage.Store.HasOpenSeat(1002));
            Assert.Equal(1, stage.Writer.Looking);
            stage.Time.Advance(again);
        }

        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5)], pauses);
        Assert.All(stage.Store.Calls, call => Assert.Equal("standing", call.What));

        // The table took the release: now nothing holds the row.
        stage.Held.Remove(row);
        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.False(stage.Store.HasOpenSeat(1002));
        Assert.Equal(0, stage.Writer.Looking);
    }

    [Fact]
    public async Task A_look_that_finds_no_row_yet_is_kept_for_as_long_as_the_insert_may_still_commit()
    {
        var stage = new Stage();
        stage.Store.Fund(1002, 1_000_000);
        var key = new SeatKey(stage.Table, 1, 1002);
        stage.Writer.SeatMayExist(key);

        // The read is answered before the INSERT whose answer was lost has committed: "no open row" is no answer yet.
        Assert.NotNull(await stage.Writer.WorkAsync(Ct));
        Assert.Equal(1, stage.Writer.Looking);

        // Ten seconds on the INSERT commits after all. The look, still asked, finds its row and ends it.
        stage.Time.Advance(TimeSpan.FromSeconds(10));
        var row = stage.Store.LeaveRow(key);
        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.Contains($"end seat {row}", stage.Statements);
        Assert.False(stage.Store.HasOpenSeat(1002));
        Assert.Equal(0, stage.Writer.Looking);
    }

    [Fact]
    public async Task A_look_that_found_no_row_is_over_only_once_no_attempt_of_the_insert_can_still_commit()
    {
        var stage = new Stage();
        stage.Store.Fund(1002, 1_000_000);
        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));

        // Kept through the whole of the store's bound for one attempt...
        var waited = TimeSpan.Zero;
        while (await stage.Writer.WorkAsync(Ct) is { } again)
        {
            Assert.True(waited < Policy.SeatInsertMayCommitFor, "The look was kept past the bound.");
            Assert.Equal(1, stage.Writer.Looking);
            stage.Time.Advance(again);
            waited += again;
        }

        // ...and over exactly then: nothing was there to end.
        Assert.Equal(Policy.SeatInsertMayCommitFor, waited);
        Assert.Equal(0, stage.Writer.Looking);
        Assert.All(stage.Store.Calls, call => Assert.Equal("standing", call.What));
    }

    [Fact]
    public async Task A_row_of_that_player_at_ANOTHER_table_is_not_the_looks_to_end()
    {
        var stage = new Stage();
        var elsewhere = stage.Store.OpenTable(TableWorld.Host, LowCardPays.Id, 100, 4);
        stage.Store.Fund(1002, 1_000_000);
        stage.Store.LeaveRow(new SeatKey(elsewhere, 0, 1002));

        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));
        Assert.NotNull(await stage.Writer.WorkAsync(Ct));

        Assert.True(stage.Store.HasOpenSeat(1002));
        Assert.DoesNotContain(stage.Store.Calls, call => call.What == "end seat");
    }

    [Fact]
    public async Task A_look_the_database_did_not_answer_is_asked_again_for_its_read_and_for_its_ending()
    {
        var stage = new Stage();
        var row = stage.Row(1, 1002);
        stage.Store.RegistryFails("standing");
        stage.Store.RegistryFails("end seat");
        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));

        // The read gets no answer; then the read is answered and the ending is not; then both are.
        for (var pass = 0; pass < 2; pass++)
        {
            var again = Assert.NotNull(await stage.Writer.WorkAsync(Ct));
            Assert.True(stage.Store.HasOpenSeat(1002));
            stage.Time.Advance(again);
        }

        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.False(stage.Store.HasOpenSeat(1002));
        Assert.Equal(["standing 1002", "standing 1002", $"end seat {row}", "standing 1002", $"end seat {row}"], stage.Statements);
    }

    [Fact]
    public async Task A_look_that_waits_holds_up_nothing_that_was_handed_over_after_it()
    {
        var stage = new Stage();
        var (reserved, left) = (stage.Row(1, 1002), stage.Row(2, 1003));
        stage.Held[reserved] = RowHeld.ByReservation;

        stage.Writer.SeatMayExist(new SeatKey(stage.Table, 1, 1002));
        stage.Writer.SeatEnded(left);
        Assert.NotNull(await stage.Writer.WorkAsync(Ct));

        Assert.False(stage.Store.HasOpenSeat(1003));
        Assert.True(stage.Store.HasOpenSeat(1002));
        Assert.Equal((0, 1), (stage.Writer.Queued, stage.Writer.Looking));
    }

    // ---- A report.

    [Fact]
    public async Task A_report_is_recorded_and_sent_again_until_the_database_answers()
    {
        var stage = new Stage();
        var report = new TableReport(stage.Table, 7_001, 1002, [new SeatKey(stage.Table, 0, 1001), new SeatKey(stage.Table, 1, 1002)]);
        stage.Store.RegistryFails("report", times: 2);

        stage.Writer.Reported(report);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            stage.Time.Advance(Assert.NotNull(await stage.Writer.WorkAsync(Ct)));
        }

        Assert.Null(await stage.Writer.WorkAsync(Ct));
        Assert.Same(report, Assert.Single(stage.Store.Reports));
        Assert.Equal(3, stage.Store.Calls.Count(call => call.What == "report"));
    }

    // ---- The loop, and what a stopping host waits for.

    [Fact]
    public async Task The_loop_writes_what_is_handed_over_sleeps_through_the_pause_of_a_statement_that_got_no_answer_and_says_when_all_is_written()
    {
        var stage = new Stage();
        using var stop = new CancellationTokenSource();
        var row = stage.Row(0, 1001);
        var loop = stage.Writer.RunAsync(stop.Token);
        Assert.True(stage.Writer.WhenWrittenAsync(Ct).IsCompleted);

        // The database is away: the loop tries once, and sleeps on the clock for its pause.
        stage.Store.RegistryUnavailable = true;
        stage.Writer.SeatEnded(row);
        stage.Writer.TableClosed(stage.Table);
        var written = stage.Writer.WhenWrittenAsync(Ct);
        await stage.Time.AsleepAsync(1, describe: () => "The writer's loop never slept through its pause.");
        Assert.Single(stage.Store.Calls);
        Assert.False(written.IsCompleted);

        // It is back before the pause ends: the loop wakes at its time, and writes both.
        stage.Store.RegistryUnavailable = false;
        stage.Time.Advance(Policy.RegistryRetryFirst);
        await written;
        Assert.Equal(0, stage.Store.OpenSeats);
        Assert.False(stage.Store.TableIsOpen(stage.Table));

        await stop.CancelAsync();
        await loop;
    }

    /// <summary>
    /// A pause that ends a part of a millisecond off: the loop sleeps through it once, never less, and writes at its end. A delay
    /// on a TimeProvider counts whole milliseconds, cut down: a pause under a millisecond was no sleep at all, and one of 5.7 ms
    /// a sleep of 5 that woke the loop before the pause ended — the loop then went round, sending nothing, until the clock
    /// moved on. A jittered pause, as production's, nearly always ends on a part of a millisecond.
    /// </summary>
    [Theory]
    [InlineData(5_000)]
    [InlineData(57_000)]
    public async Task The_loop_sleeps_through_a_pause_a_part_of_a_millisecond_long_once_never_less(long ticks)
    {
        var stage = new Stage();
        var pause = TimeSpan.FromTicks(ticks);
        var writer = new RegistryWriter(stage.Store, _ => RowHeld.No, RetryJitter.None, stage.Time, Policy with { RegistryRetryFirst = pause }, TableMetrics.Unread, stage.Log);
        var row = stage.Row(0, 1001);
        stage.Store.RegistryUnavailable = true;
        writer.SeatEnded(row);
        var written = writer.WhenWrittenAsync(Ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        // On the pool: a loop that never sleeps would hold the test's own thread.
        var loop = Task.Run(() => writer.RunAsync(stop.Token), Ct);
        try
        {
            await stage.Time.AsleepAsync(1, describe: () => $"The writer's loop never slept through a pause of {pause.TotalMilliseconds} ms ({stage.Store.Calls.Count} statement(s) sent).");
            Assert.True(stage.Time.LastDue >= pause, $"The loop slept {stage.Time.LastDue.TotalMilliseconds} ms through a pause of {pause.TotalMilliseconds} ms.");
            Assert.True(stage.Time.LastDue - pause < TimeSpan.FromMilliseconds(1), $"The loop slept {stage.Time.LastDue.TotalMilliseconds} ms through a pause of {pause.TotalMilliseconds} ms.");
            Assert.Single(stage.Store.Calls);

            stage.Store.RegistryUnavailable = false;
            stage.Time.Advance(stage.Time.LastDue);
            await written;
            Assert.Equal(2, stage.Store.Calls.Count);
            Assert.Equal(1, stage.Time.Woken);
        }
        finally
        {
            await stop.CancelAsync();
            await loop;
        }
    }

    [Fact]
    public async Task A_loop_that_ends_on_a_fault_says_so_once_and_lets_the_fault_go_on_to_whoever_supervises_it()
    {
        var stage = new Stage();
        var writer = new RegistryWriter(new BrokenRegistry(), _ => RowHeld.No, RetryJitter.None, stage.Time, Policy, TableMetrics.Unread, stage.Log);
        writer.SeatEnded(17);

        // (Bounded: a loop that did not end on the fault is this test's failure, said in seconds — not a run that hangs.)
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.RunAsync(Ct).WaitAsync(TimeSpan.FromSeconds(20), Ct));

        var line = Assert.Single(stage.Log.Errors);
        Assert.Contains("registry writer", line, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), line, StringComparison.Ordinal);
    }

    /// <summary>A registry that THROWS where its contract says it answers: the one way the writer's loop can end.</summary>
    private sealed class BrokenRegistry : ISeatRegistry
    {
        public Task<StoreAnswer<bool>> EndSeatAsync(long seatRowId, CancellationToken cancellationToken) => throw new InvalidOperationException("the registry threw");

        public Task<TableOpening> OpenTableAsync(SlotClaim claim, int gameId, long stake, int seats, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Seating> SeatAsync(SlotClaim claim, SeatKey seat, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StoreAnswer<bool>> CloseTableAsync(long tableId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StoreAnswer<long>> RecordReportAsync(TableReport report, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StoreAnswer<PlayerStanding>> ReadStandingAsync(long playerId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StoreAnswer<int>> MarkNoticesShownAsync(System.Collections.Immutable.ImmutableArray<long> noticeIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StoreAnswer<System.Collections.Immutable.ImmutableArray<PoolCount>>> ReadPoolsAsync(int gameId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<StoreAnswer<System.Collections.Immutable.ImmutableArray<TableCount>>> ReadTablesAsync(int gameId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
