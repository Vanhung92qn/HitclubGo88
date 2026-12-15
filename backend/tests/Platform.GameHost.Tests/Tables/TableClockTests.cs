using Platform.GameHost.Tables;

namespace Platform.GameHost.Tests.Tables;

/// <summary>
/// The host's clock of every table (docs/THIET-KE-P6.md §5.3): its loop sleeps until the nearest deadline. A delay on a
/// TimeProvider counts whole milliseconds, cut down: a deadline under a millisecond away was no sleep at all, and one of
/// 5.7 ms a sleep of 5 that woke the loop before it, with 0.7 left — no sleep again. The loop went round, asking for the
/// nearest deadline and telling nobody, until the clock moved past it: on this clock, which moves only when the test moves
/// it, for ever.
/// </summary>
public sealed class TableClockTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(5_000)]
    [InlineData(57_000)]
    public async Task A_deadline_a_part_of_a_millisecond_off_is_slept_for_once_never_less_and_told_once(long ticks)
    {
        var time = new StagedClock(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
        var clock = new TableClock(time);
        var table = new Table();
        var after = TimeSpan.FromTicks(ticks);
        var deadline = clock.Schedule(table, after);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        // On the pool: a loop that never sleeps would hold the test's own thread.
        var loop = Task.Run(() => clock.RunAsync(stop.Token), Ct);
        try
        {
            await time.AsleepAsync(1, describe: () => $"The clock's loop never slept for a deadline {after.TotalMilliseconds} ms off ({time.Set} timer(s) set).");
            Assert.True(time.LastDue >= after, $"The loop slept {time.LastDue.TotalMilliseconds} ms for a deadline {after.TotalMilliseconds} ms off.");
            Assert.True(time.LastDue - after < TimeSpan.FromMilliseconds(1), $"The loop slept {time.LastDue.TotalMilliseconds} ms for a deadline {after.TotalMilliseconds} ms off.");

            time.Advance(time.LastDue);
            await StagedClock.InRealTimeAsync(() => table.Told.Count == 1, () => $"The table was never told ({time.Woken} sleep(s) over).");
            Assert.Equal([deadline], table.Told);
            Assert.Equal(1, time.Woken);
            Assert.Equal(0, clock.Pending);
        }
        finally
        {
            await stop.CancelAsync();
            await loop;
        }
    }

    private sealed class Table : IClockTarget
    {
        private readonly List<long> _told = [];

        public IReadOnlyList<long> Told
        {
            get
            {
                lock (_told)
                {
                    return [.. _told];
                }
            }
        }

        public void ClockDue(long deadline)
        {
            lock (_told)
            {
                _told.Add(deadline);
            }
        }

        public void ClockFailed(Exception fault) => throw new InvalidOperationException("A table of this test is never faulty.", fault);
    }
}
