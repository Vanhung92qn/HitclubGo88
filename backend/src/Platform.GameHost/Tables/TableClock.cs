using System.Diagnostics;
using System.Threading.Channels;

namespace Platform.GameHost.Tables;

/// <summary>A table as the host's clock sees it.</summary>
internal interface IClockTarget
{
    /// <summary>
    /// The deadline <see cref="TableClock.Schedule"/> named <paramref name="deadline"/> has come. Any thread; never waits:
    /// a table puts it on its internal lane, which has no bound.
    /// </summary>
    void ClockDue(long deadline);

    /// <summary>Telling this table of a deadline threw: the table is faulty. The clock goes on for every other table.</summary>
    void ClockFailed(Exception fault);
}

/// <summary>
/// The clock of every table of a host (docs/THIET-KE-P6.md §5.3): one queue of deadlines and ONE loop that tells each
/// table when its deadline has come. No timer per table, no callback that runs when time is up: the only thing that
/// happens at a deadline is a message on the table's internal lane, written from a loop that is supervised and that
/// catches PER TABLE — a table whose message fails loses its own clock (and is told it is faulty), never anybody else's.
/// </summary>
/// <remarks>
/// Deadlines are measured on the process's monotonic clock (<see cref="TimeProvider.GetTimestamp"/>): a round lives in
/// one process, and a wall clock that jumps must not play anybody's turn. A process that hung for seven seconds makes
/// every running turn seven seconds longer, the same for every table. Tables come due each at its own moment, so nothing
/// here ever tells ten thousand of them at once, and no loop walks every table at a tick.
/// </remarks>
internal sealed class TableClock(TimeProvider time)
{
    private readonly Lock _lock = new();
    private readonly PriorityQueue<Deadline, long> _deadlines = new();
    private long _lastId;

    // One signal waits at most: a deadline was scheduled that is nearer than the one the loop sleeps to.
    private readonly Channel<bool> _nearer = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Deadlines under way.</summary>
    public int Pending
    {
        get
        {
            lock (_lock)
            {
                return _deadlines.Count;
            }
        }
    }

    /// <summary>
    /// <paramref name="table"/> is told once <paramref name="after"/> has passed: the id its <see cref="ClockDue"/> will
    /// carry. There is no cancelling — a table knows which of its deadlines is current, and one that is not changes
    /// nothing. Any thread.
    /// </summary>
    public long Schedule(IClockTarget table, TimeSpan after)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentOutOfRangeException.ThrowIfLessThan(after, TimeSpan.Zero);
        var at = time.GetTimestamp() + Stamps(time, after);
        long id;
        bool nearer;
        lock (_lock)
        {
            id = ++_lastId;
            nearer = !_deadlines.TryPeek(out _, out var first) || at < first;
            _deadlines.Enqueue(new Deadline(id, table), at);
        }

        if (nearer)
        {
            _nearer.Writer.TryWrite(true);
        }

        return id;
    }

    /// <summary>
    /// Tells every table whose deadline has come by now, in the order they come due, and says how many. A table whose
    /// telling throws is told it is faulty, and the rest are told all the same.
    /// </summary>
    public int FireDue()
    {
        var told = 0;
        while (true)
        {
            Deadline due;
            lock (_lock)
            {
                if (!_deadlines.TryPeek(out due!, out var at) || at > time.GetTimestamp())
                {
                    return told;
                }

                _deadlines.Dequeue();
            }

            told++;
            try
            {
                due.Table.ClockDue(due.Id);
            }
            catch (Exception fault)
            {
                Failed(due.Table, fault);
            }
        }
    }

    /// <summary>
    /// The clock's loop: asleep until the nearest deadline, or until a nearer one is scheduled. It ends only at
    /// <paramref name="stop"/>; ending before is a fault of the host (BackgroundLoops.SuperviseAsync): a host that serves
    /// sockets while its tables have no clock must not exist.
    /// </summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                FireDue();
                _nearer.Reader.TryRead(out _);
                if (UntilNearest() is not { } until)
                {
                    // Nothing is under way: asleep until something is scheduled.
                    await _nearer.Reader.WaitToReadAsync(stop);
                    continue;
                }

                using var woken = CancellationTokenSource.CreateLinkedTokenSource(stop);
                var nearer = _nearer.Reader.WaitToReadAsync(woken.Token).AsTask();
                var due = Task.Delay(WholeMilliseconds(until), time, woken.Token);
                await Task.WhenAny(nearer, due);
                await woken.CancelAsync();
                await Task.WhenAll(Ended(nearer), Ended(due));
                stop.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host ended.
        }
    }

    /// <summary>
    /// <paramref name="wait"/> rounded UP to a whole millisecond, for a delay on a <see cref="TimeProvider"/>, which counts whole
    /// milliseconds cut down: a delay of 0.5 ms is no sleep at all, and one of 5.7 ms a sleep of 5 that wakes its loop before
    /// the time it waits for, 0.7 ms left — no sleep again. Such a loop goes round doing nothing until the time has passed
    /// (measured on Linux, 300 delays each: 0.5 ms over at once 299 times, 20.7 ms over before its time 99 times; rounded up,
    /// none of 900 before its time). Never shorter than <paramref name="wait"/>; at most a millisecond longer; zero stays zero.
    /// </summary>
    /// <param name="wait">At least zero: both callers clamp a time already past to zero. A negative one would round towards zero,
    /// and the division would no longer round up.</param>
    internal static TimeSpan WholeMilliseconds(TimeSpan wait)
    {
        Debug.Assert(wait >= TimeSpan.Zero, "A wait is never negative: its callers clamp a time already past to zero.");
        return TimeSpan.FromTicks((wait.Ticks + TimeSpan.TicksPerMillisecond - 1) / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond);
    }

    /// <summary><paramref name="span"/> in units of <paramref name="time"/>'s timestamps, to the unit: no rounding moves a deadline.</summary>
    public static long Stamps(TimeProvider time, TimeSpan span)
    {
        ArgumentNullException.ThrowIfNull(time);
        return (long)((Int128)span.Ticks * time.TimestampFrequency / TimeSpan.TicksPerSecond);
    }

    private TimeSpan? UntilNearest()
    {
        lock (_lock)
        {
            if (!_deadlines.TryPeek(out _, out var at))
            {
                return null;
            }

            var left = time.GetElapsedTime(time.GetTimestamp(), at);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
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

    private static void Failed(IClockTarget table, Exception fault)
    {
        try
        {
            table.ClockFailed(fault);
        }
        catch (Exception)
        {
            // A table that cannot even be told it is faulty: its host's supervision of its loop is what is left.
        }
    }

    private readonly record struct Deadline(long Id, IClockTarget Table);
}
