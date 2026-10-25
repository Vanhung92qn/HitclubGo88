using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Platform.GameHost.Tests;

/// <summary>
/// A clock the test moves, that knows how many loops are asleep on it: the DELAYS under way that are due within a test
/// (Task.Delay on this clock). A delay of half an hour or more is never due, and is not counted. A test moves the clock
/// only once the loops it drives are asleep (<see cref="AsleepAsync"/>): every call of theirs then happens at the
/// instant of this clock their own code asked for, on any machine, and no assertion holds a margin of real time.
/// </summary>
/// <remarks>
/// Only delays. A timer that is the BUDGET of a query (a CancellationTokenSource on this clock) is not a loop asleep:
/// it runs while its loop works. Counted as one — as it was — the budget of a renewal the keeper was in the middle of
/// stood in for a loop that had not gone back to sleep yet; the test moved the clock, and on a machine short of
/// processors moved it by seconds before that loop ran again (a read "every three seconds" was then found twice in
/// seven, once in a few runs). A loop that waits inside a call that does not come back is counted by whoever holds
/// the call (ScriptedGame.Waiting), not here.
/// </remarks>
internal sealed class StagedClock(DateTimeOffset start) : FakeTimeProvider(start)
{
    public static readonly TimeSpan NeverDue = TimeSpan.FromMinutes(30);
    private int _asleep;
    private long _woken;
    private long _set;
    private long _lastDue;

    /// <summary>Delays under way: loops asleep.</summary>
    public int Asleep => Volatile.Read(ref _asleep);

    /// <summary>Sleeps ended so far: come due, or cancelled.</summary>
    public long Woken => Interlocked.Read(ref _woken);

    /// <summary>Timers set on this clock so far, whatever became of them: a wait that is on THIS clock adds one.</summary>
    public long Set => Interlocked.Read(ref _set);

    /// <summary>How far ahead the timer set last was due.</summary>
    public TimeSpan LastDue => new(Interlocked.Read(ref _lastDue));

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        Interlocked.Exchange(ref _lastDue, dueTime.Ticks);
        Interlocked.Increment(ref _set);

        // A delay's timer carries the delay itself — a Task — as its state; a CancellationTokenSource's carries the source.
        if (dueTime >= NeverDue || state is not Task)
        {
            return timer;
        }

        Interlocked.Increment(ref _asleep);
        return new Sleep(timer, this);
    }

    /// <summary>
    /// Until <paramref name="there"/>: a wait in real time, with patience and no meaning — it only keeps the test from
    /// moving the clock ahead of code that has not had the processor yet.
    /// </summary>
    public static async Task InRealTimeAsync(Func<bool> there, Func<string> never)
    {
        var patience = Stopwatch.StartNew();
        while (!there())
        {
            if (patience.Elapsed > TimeSpan.FromSeconds(15))
            {
                throw new Xunit.Sdk.XunitException(never());
            }

            await Task.Yield();
        }
    }

    /// <summary>Until <paramref name="loops"/> loops sleep on this clock, or <paramref name="done"/>.</summary>
    public Task AsleepAsync(int loops, Func<bool>? done = null, Func<string>? describe = null) =>
        InRealTimeAsync(
            () => Asleep == loops || done?.Invoke() == true,
            () => $"Never got to where {loops} loop(s) wait for the clock ({Asleep} asleep).{Environment.NewLine}{describe?.Invoke()}");

    /// <summary>A sleep is over when its timer is disposed: a delay disposes it when it comes due and when it is cancelled.</summary>
    private sealed class Sleep(ITimer timer, StagedClock clock) : ITimer
    {
        private int _over;

        public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

        public void Dispose()
        {
            Over();
            timer.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Over();
            return timer.DisposeAsync();
        }

        private void Over()
        {
            if (Interlocked.Exchange(ref _over, 1) == 0)
            {
                Interlocked.Decrement(ref clock._asleep);
                Interlocked.Increment(ref clock._woken);
            }
        }
    }
}

/// <summary>A log that keeps its lines, each with the clock's time when it was written.</summary>
internal sealed class TimedLog(TimeProvider clock) : ILogger
{
    private readonly ConcurrentQueue<(DateTimeOffset At, LogLevel Level, string Message)> _lines = new();

    public IReadOnlyList<(DateTimeOffset At, LogLevel Level, string Message)> Lines => [.. _lines];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        _lines.Enqueue((clock.GetUtcNow(), logLevel, formatter(state, exception)));
    }
}
