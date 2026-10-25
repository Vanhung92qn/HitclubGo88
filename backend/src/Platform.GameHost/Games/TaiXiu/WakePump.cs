using System.Threading.Channels;

namespace Platform.GameHost.Games.TaiXiu;

/// <summary>A zone as the <see cref="WakePump"/> sees it: woken when its paced turn has come.</summary>
internal interface IPacedWake
{
    /// <summary>Its turn has come: queue the zone's work now — unless it was woken meanwhile, took its turn, or left.</summary>
    void WakePaced();
}

/// <summary>
/// Wakes the zones of a narration that can wait — the totals once a second, a chat line — at a steady pace instead of all
/// at once (P5.6, add-on P-1). Telling 10,000 zones in one burst queued 10,000 work items and 10,000 socket writes in the
/// same quarter second (first V16 run on staging: the thread pool's queue at 6,813 items, a bet's confirmation at
/// 150–380 ms p99): whatever else needed the pool then — a bet batch's continuations, pongs — waited behind them. What is
/// told, its order per zone and the snapshot's version stay exactly as they were: only the moment a zone's work is queued
/// moves, by less than a second.
/// </summary>
/// <remarks>
/// Each narration's zones are due evenly over <see cref="Within"/> from the moment it was told; a tick wakes as many zones
/// as are due by then over all the narrations, in the order they began to wait. A zone waits here once at a time, so a
/// narration told while the one before is still being woken hands over only the zones already woken: the pace stays
/// about the room's size ÷ 90 a tick however many narrations follow one another.
/// One loop (<see cref="RunAsync"/>), supervised with the narrator's; it sleeps while nothing waits. No timer callback of
/// its own: the pace is a delay awaited in the loop (docs/THIET-KE-P4.md §4.5.4: a callback must never throw).
/// </remarks>
internal sealed class WakePump(TimeProvider time)
{
    /// <summary>
    /// The longest a zone waits for its paced turn: nine tenths of <see cref="TaiXiuNarrator.TotalsInterval"/>, so every
    /// zone has the totals before the next are told.
    /// </summary>
    public static readonly TimeSpan Within = TimeSpan.FromMilliseconds(900);

    /// <summary>How often the pump wakes zones: 90 times within <see cref="Within"/>.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(10);

    /// <summary>
    /// The fewest zones a tick wakes while that many wait, and the size of room that is not paced at all
    /// (<see cref="TaiXiuNarrator"/>): a small room is told at once, as before. Two pool items per zone (its turn, its send)
    /// make 128 a tick — nothing a bet's continuation waits behind. Above 64 × 90 = 5,760 zones the pace is the room ÷ 90
    /// a tick: 112 at 10,000 zones, 223 at 20,000.
    /// </summary>
    public const int Floor = 64;

    /// <summary>
    /// The ticks over which a pump that fell behind — a pause of the process, a pool too busy to run its loop — wakes the
    /// zones already past their time: a tenth of a second. Never the whole backlog in one tick: that is the burst the pump
    /// exists to avoid, at the moment the host can least take it.
    /// </summary>
    public const int CatchUpTicks = 10;

    /// <summary>The ticks of <see cref="Within"/>: 90.</summary>
    private static readonly int TicksWithin = (int)(Within / Tick);

    private readonly Lock _lock = new();

    // Under _lock: the zones in the order they began to wait; and each narration that handed some over, oldest first, from
    // its first zone until its time is over and its last zone woken.
    private readonly Queue<IPacedWake> _zones = new();
    private readonly List<Batch> _batches = [];
    private long _added;

    // One signal waits at most: the loop wakes for it and works until nothing waits.
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Zones waiting for their paced turn now.</summary>
    public int Waiting
    {
        get
        {
            lock (_lock)
            {
                return _zones.Count;
            }
        }
    }

    /// <summary>Zones ever handed to the pump.</summary>
    public long Added => Interlocked.Read(ref _added);

    /// <summary>
    /// The narrator: <paramref name="zone"/> waits for its paced turn from now, behind those waiting already, with the
    /// other zones of the same <paramref name="narration"/> (its version).
    /// </summary>
    public void Add(IPacedWake zone, long narration)
    {
        ArgumentNullException.ThrowIfNull(zone);
        bool first;
        lock (_lock)
        {
            if (_batches is not [.., { } batch] || batch.Narration != narration)
            {
                batch = new Batch(narration, time.GetTimestamp());
                _batches.Add(batch);
            }

            batch.Count++;
            first = _zones.Count == 0;
            _zones.Enqueue(zone);
            _added++;
        }

        if (first)
        {
            _signal.Writer.TryWrite(true);
        }
    }

    /// <summary>
    /// One tick: wakes the zones due now, oldest first, and says how many. Due are the zones whose place in their
    /// narration's <see cref="Within"/> has come, over every narration; <see cref="Floor"/> at the least while that many
    /// wait; and, once the pump is behind, no more than a <see cref="CatchUpTicks"/>th of what waits.
    /// </summary>
    public int WakeDue()
    {
        lock (_lock)
        {
            var waiting = _zones.Count;
            if (waiting == 0)
            {
                return 0;
            }

            var now = time.GetTimestamp();
            long scheduled = 0;
            long pace = 0;
            foreach (var batch in _batches)
            {
                // A narration woken ahead of its time (the floor) counts against the ones behind it: the sum is what is due.
                scheduled += batch.DueBy(time.GetElapsedTime(batch.Since, now)) - batch.Woken;
                pace += ((batch.Count - 1) / TicksWithin) + 1;
            }

            var most = Math.Max(Math.Max(Floor, pace), ((waiting - 1) / CatchUpTicks) + 1);
            var due = (int)Math.Min(waiting, Math.Clamp(scheduled, Floor, most));
            var serving = 0;
            for (var woken = 0; woken < due; woken++)
            {
                while (_batches[serving].Woken == _batches[serving].Count)
                {
                    serving++;
                }

                _batches[serving].Woken++;
                _zones.Dequeue().WakePaced();
            }

            // A narration is done with once its last zone was woken and its time is over: until then what it was woken
            // ahead still counts. The oldest are done first.
            var done = 0;
            while (done < _batches.Count && _batches[done].Woken == _batches[done].Count && time.GetElapsedTime(_batches[done].Since, now) >= Within)
            {
                done++;
            }

            _batches.RemoveRange(0, done);
            return due;
        }
    }

    /// <summary>
    /// The pump's loop: a tick every <see cref="Tick"/> while zones wait, asleep otherwise. Ends at <paramref name="stop"/>.
    /// A tick's wait comes BEFORE its wakes, the first included: woken as soon as the first zone waits, the zones would
    /// leave as fast as the narrator hands them over — the burst again.
    /// </summary>
    public async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (await _signal.Reader.WaitToReadAsync(stop))
            {
                _signal.Reader.TryRead(out _);
                do
                {
                    await Task.Delay(Tick, time, stop);
                    WakeDue();
                }
                while (Waiting > 0);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The narrator ended.
        }
    }

    /// <summary>The zones one narration handed over: since when, how many, and how many of them were woken.</summary>
    private sealed class Batch(long narration, long since)
    {
        public long Narration { get; } = narration;

        public long Since { get; } = since;

        public int Count { get; set; }

        public int Woken { get; set; }

        /// <summary>How many of its zones are due once it has waited <paramref name="elapsed"/>: all of them at <see cref="Within"/>.</summary>
        public long DueBy(TimeSpan elapsed) =>
            elapsed >= Within ? Count : ((Count * Math.Max(elapsed.Ticks, 0)) + Within.Ticks - 1) / Within.Ticks;
    }
}
