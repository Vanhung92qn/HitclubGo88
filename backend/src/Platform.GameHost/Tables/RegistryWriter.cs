using System.Threading.Channels;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Tables;

namespace Platform.GameHost.Tables;

/// <summary>
/// The host's REGISTRY WRITER (docs/THIET-KE-P6.md §5.8, §5.13): what the tables have ALREADY done in memory — a seat
/// given up, a table closed, a report answered — written to the database, and the looks for seat rows that may exist.
/// A table hands its work over and goes on: no round ever waits for any of this.
/// </summary>
/// <remarks>
/// <para><b>At least once, in the order of the hand-over, never dropped.</b> One loop writes one statement at a time, the
/// oldest first: a table hands over its seats before its own row, so its row is closed after its last seat's. A
/// statement the database did not answer is sent again — the same statement — after a pause that doubles and is spread
/// (<see cref="TablePolicy.RegistryRetryFirst"/>), and everything handed over after it waits behind it: the database
/// that did not answer one would not answer the next. Every statement is idempotent by what it names (a seat ROW's id,
/// a table's id), so "again" is safe however late; a report sent again may be recorded twice, which is accepted.</para>
/// <para><b>The look</b> (<see cref="IRegistryWrites.SeatMayExist"/>; review FC2-1) is not a statement of that order: it
/// has no row id to name, and its answer may not exist yet. Each look is asked by itself — it holds up nothing behind
/// it — and is asked AGAIN until it has an answer; the garbage rule, and no other, decides what it may end
/// (<see cref="TableDirectory.HeldAs"/>).</para>
/// <para>Any thread may hand work over; only the loop writes. The loop ends at its token — or on a fault, which it
/// reports once and passes on: whoever supervises it stops the host (step P6.6), never a host whose seats are given up
/// in memory and stay taken in the database for good.</para>
/// </remarks>
/// <param name="held">What the host's memory holds of a seat row: <see cref="TableDirectory.HeldAs"/>.</param>
internal sealed class RegistryWriter(
    ISeatRegistry registry,
    Func<SeatRow, RowHeld> held,
    RetryJitter jitter,
    TimeProvider time,
    TablePolicy policy,
    TableMetrics metrics,
    ILogger logger) : IRegistryWrites
{
    private readonly Channel<Work> _handed = Channel.CreateUnbounded<Work>(new UnboundedChannelOptions { SingleReader = true });

    // One signal waits at most: something was handed over since the loop last looked.
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    private readonly Lock _lock = new();
    private TaskCompletionSource _written = Done();
    private int _queued;
    private int _looking;

    // The loop's own: the statement it is on, when it may be sent again, and the looks that have no answer yet.
    private readonly List<Look> _looks = [];
    private Work? _head;
    private int _attempts;
    private long _headDueAt;
    private TimeSpan _pause = policy.RegistryRetryFirst;

    /// <summary>Handed over and not yet written, in the order of the hand-over. Any thread.</summary>
    public int Queued => Volatile.Read(ref _queued);

    /// <summary>Looks that have no answer yet. Any thread.</summary>
    public int Looking => Volatile.Read(ref _looking);

    public void SeatEnded(long seatRowId) => Hand(new Work.EndSeat(seatRowId));

    public void SeatMayExist(SeatKey seat) => Hand(new Work.Search(seat, time.GetTimestamp()));

    public void TableClosed(long tableId) => Hand(new Work.CloseTable(tableId));

    public void Reported(TableReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        Hand(new Work.Record(report));
    }

    /// <summary>
    /// Completes once everything handed over SO FAR is written: what a stopping host waits for, within its time, after
    /// its tables have closed. Looks are not waited for: one that has no answer when the host ends is the next start's
    /// sweep (every seat row of an earlier epoch is ended there).
    /// </summary>
    public Task WhenWrittenAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            return _written.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>The writer's loop: a pass whenever something is handed over or something that waits is due. Ends at <paramref name="stop"/>.</summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                _wake.Reader.TryRead(out _);
                if (await WorkAsync(stop) is not { } again)
                {
                    await _wake.Reader.WaitToReadAsync(stop);
                    continue;
                }

                using var woken = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var handed = _wake.Reader.WaitToReadAsync(woken.Token).AsTask();
                var due = Task.Delay(TableClock.WholeMilliseconds(again), time, woken.Token);
                await Task.WhenAny(handed, due);
                await woken.CancelAsync();
                await Task.WhenAll(Ended(handed), Ended(due));
                stop.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
        catch (Exception fault)
        {
            TableLog.RegistryWriterStopped(logger, TableLog.Describe(fault));
            throw;
        }
    }

    /// <summary>
    /// ONE pass: every statement that can be written now is written, in order, up to the first the database does not
    /// answer; then every look that is due is asked. Says how long until something of it is due again — or null when
    /// nothing waits. The loop's body; tests take passes by hand.
    /// </summary>
    internal async ValueTask<TimeSpan?> WorkAsync(CancellationToken stop)
    {
        while (_head is not null || _handed.Reader.TryRead(out _head))
        {
            if (_head is Work.Search search)
            {
                // A look is not of the order: it stands aside, and what was handed over after it goes on.
                _looks.Add(new Look(search.Seat, search.HandedAt) { DueAt = time.GetTimestamp(), Pause = policy.LookAgainFirst });
                Interlocked.Increment(ref _looking);
                Written();
                continue;
            }

            if (_headDueAt > time.GetTimestamp())
            {
                break;
            }

            if (await WriteAsync(_head, stop))
            {
                Written();
                continue;
            }

            stop.ThrowIfCancellationRequested();
            metrics.RegistryResend(_head.What);
            if (int.IsPow2(++_attempts))
            {
                TableLog.RegistryResent(logger, _head.What, _head.Id, _attempts);
            }

            _headDueAt = time.GetTimestamp() + TableClock.Stamps(time, jitter.Spread(_pause));
            _pause = _pause * 2 < policy.RegistryRetryMost ? _pause * 2 : policy.RegistryRetryMost;
            break;
        }

        foreach (var look in _looks.ToArray())
        {
            if (look.DueAt <= time.GetTimestamp() && await AskAsync(look, stop))
            {
                _looks.Remove(look);
                Interlocked.Decrement(ref _looking);
                metrics.RegistryPending(-1);
            }
        }

        long? nearest = _head is null ? null : _headDueAt;
        foreach (var look in _looks)
        {
            nearest = nearest is { } so && so <= look.DueAt ? so : look.DueAt;
        }

        if (nearest is not { } due)
        {
            return null;
        }

        var left = time.GetElapsedTime(time.GetTimestamp(), due);
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private void Hand(Work work)
    {
        lock (_lock)
        {
            if (_queued++ == 0)
            {
                _written = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        metrics.RegistryPending(1);
        _handed.Writer.TryWrite(work);
        _wake.Writer.TryWrite(true);
    }

    /// <summary>The statement the loop was on is done: the next one is the head, with a fresh pause.</summary>
    private void Written()
    {
        var search = _head is Work.Search;
        _head = null;
        _attempts = 0;
        _headDueAt = 0;
        _pause = policy.RegistryRetryFirst;
        if (!search)
        {
            metrics.RegistryPending(-1);
        }

        TaskCompletionSource? empty = null;
        lock (_lock)
        {
            if (--_queued == 0)
            {
                empty = _written;
            }
        }

        empty?.TrySetResult();
    }

    /// <summary>One statement, sent once. True when the database answered — whatever it answered: "it was not open" is done too.</summary>
    private async ValueTask<bool> WriteAsync(Work work, CancellationToken stop) => work switch
    {
        Work.EndSeat end => await registry.EndSeatAsync(end.SeatRowId, stop) is StoreAnswer<bool>.Done,
        Work.CloseTable close => await registry.CloseTableAsync(close.TableId, stop) is StoreAnswer<bool>.Done,
        Work.Record record => await registry.RecordReportAsync(record.Report, stop) is StoreAnswer<long>.Done,
        _ => throw new InvalidOperationException($"Work of an unknown kind: {work.GetType().Name}."),
    };

    /// <summary>
    /// ONE pass of a look, in this order (<see cref="IRegistryWrites.SeatMayExist"/>): the player's open row is READ; then
    /// memory is asked about THAT row; the row is ended, by its id, only when nothing holds it. True when the look has
    /// its answer; otherwise it says when it is asked again.
    /// </summary>
    private async ValueTask<bool> AskAsync(Look look, CancellationToken stop)
    {
        var over = false;
        TimeSpan? most = null;
        if (await registry.ReadStandingAsync(look.Seat.PlayerId, stop) is StoreAnswer<PlayerStanding>.Done { Value: var standing })
        {
            if (standing.Seat is not { } row || row.Key.TableId != look.Seat.TableId)
            {
                // No open row at that table. An attempt of the INSERT may still commit: "no row" is an answer only once
                // none can — and the look is asked exactly then, not a pause later.
                var left = policy.SeatInsertMayCommitFor - time.GetElapsedTime(look.HandedAt);
                over = left <= TimeSpan.Zero;
                most = left;
            }
            else
            {
                switch (held(row))
                {
                    case RowHeld.BySeat:
                        // The player's one open row is a sitting: nothing is left to find.
                        over = true;
                        break;
                    case RowHeld.NotOurs:
                        // Not this host's to end (another epoch of its slot): nothing of this look's is left to find.
                        over = true;
                        break;
                    case RowHeld.ByReservation:
                        // Being written, or left by a join whose release its table has not taken yet: not garbage NOW.
                        break;
                    default:
                        over = await registry.EndSeatAsync(row.Id, stop) is StoreAnswer<bool>.Done;
                        if (over)
                        {
                            TableLog.SeatRowFound(logger, row.Key.TableId, row.Key.PlayerId, row.Id);
                        }

                        break;
                }
            }
        }

        if (over)
        {
            return true;
        }

        stop.ThrowIfCancellationRequested();
        var pause = jitter.Spread(look.Pause);
        look.DueAt = time.GetTimestamp() + TableClock.Stamps(time, most is { } bound && bound < pause ? bound : pause);
        look.Pause = look.Pause * 2 < policy.LookAgainMost ? look.Pause * 2 : policy.LookAgainMost;
        return false;
    }

    private static TaskCompletionSource Done()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        done.SetResult();
        return done;
    }

    /// <summary>One of the loop's two waits, over: come due, or cancelled because the other came first.</summary>
    private static async Task Ended(Task wait)
    {
        try
        {
            await wait;
        }
        catch (OperationCanceledException)
        {
            // The other wait came first.
        }
    }

    /// <summary>Something handed over: what, and the id an operator's line names it by.</summary>
    private abstract record Work(string What, long Id)
    {
        public sealed record EndSeat(long SeatRowId) : Work("the end of a seat row", SeatRowId);

        public sealed record CloseTable(long TableId) : Work("the closing of a table's row", TableId);

        public sealed record Record(TableReport Report) : Work("a report", Report.TableId);

        public sealed record Search(SeatKey Seat, long HandedAt) : Work("a look", Seat.TableId);
    }

    /// <summary>A look that has no answer yet: where to look, when it was handed over, and when it is asked again.</summary>
    private sealed class Look(SeatKey seat, long handedAt)
    {
        public SeatKey Seat { get; } = seat;

        public long HandedAt { get; } = handedAt;

        public long DueAt { get; set; }

        public TimeSpan Pause { get; set; }
    }
}
