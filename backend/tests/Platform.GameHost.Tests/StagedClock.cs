using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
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

    /// <summary>
    /// The gate of FakeTimeProvider's waker (Microsoft.Extensions.TimeProvider.Testing, pinned at 10.10.0 in Directory.Packages.props):
    /// private, read by reflection — nothing else shows it. StagedClockTests holds that it is still there, an int.
    /// </summary>
    /// <remarks>
    /// FakeTimeProvider fires a due timer's callback INLINE, on the thread that moves the clock (Advance) or sets a timer (CreateTimer,
    /// Change) — the host's threads set timers all the time. One waker at a time: the first in takes this gate and fires what is due,
    /// any other returns at once; the gate opens again only when its holder finds nothing due, and an exception out of a callback
    /// leaves it shut (no finally). So an Advance that meets the gate held fires nothing itself. In about one run in ten of a long table
    /// test (Catte's) the tables' deadlines then stayed overdue — the gate shut, no callback of the clock running, nothing firing them —
    /// and the round never went on. Source: github.com/dotnet/extensions, src/Libraries/Microsoft.Extensions.TimeProvider.Testing
    /// (FakeTimeProvider.WakeWaiters, Timer.Change).
    /// </remarks>
    internal static readonly FieldInfo? WakeGate = typeof(FakeTimeProvider).GetField("_wakeWaitersGate", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly ConcurrentDictionary<long, Firing> _firing = new();
    private long _firings;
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

    /// <summary>Whether a waker holds the fake clock's gate (<see cref="WakeGate"/>) right now: a callback of this clock is being fired.</summary>
    public bool Waking => WakeGate is { } gate
        ? (int)gate.GetValue(this)! != 0
        : throw new Xunit.Sdk.XunitException("FakeTimeProvider has no field _wakeWaitersGate any more: a step cannot tell whether its Advance would fire anything (see StagedClock.WakeGate).");

    /// <summary>
    /// Set to be told of each sleep on this clock as it begins, on the flow that sleeps (Tables.SliceBudgets): what it returns is
    /// disposed when the sleep is over. Null by default.
    /// </summary>
    public Func<IDisposable?>? SleepWithin { get; set; }

    /// <summary>
    /// Set to count every BUDGET made on this clock — a CancellationTokenSource's timer — by the platform frames that made it, and
    /// whether a counting view of the clock made it (<see cref="Counted"/>): a maker nobody counts shows up here. Null by default.
    /// </summary>
    public ConcurrentDictionary<string, long>? BudgetMakers { get; set; }

    [ThreadStatic]
    private static bool t_counted;

    /// <summary>While the returned scope lasts, a budget made on this thread is one a counting view of the clock made.</summary>
    public static IDisposable Counted()
    {
        t_counted = true;
        return new CountedScope();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (state is CancellationTokenSource && BudgetMakers is { } makers)
        {
            var maker = string.Concat(
                t_counted ? "counted     " : "not counted ",
                dueTime > TimeSpan.Zero && dueTime < NeverDue ? "" : "(armed later) ",
                Maker(new StackTrace(1, false)));
            makers.AddOrUpdate(maker, 1, (_, count) => count + 1);
        }

        var timer = base.CreateTimer(Watched(callback, dueTime), state, dueTime, period);
        Interlocked.Exchange(ref _lastDue, dueTime.Ticks);
        Interlocked.Increment(ref _set);

        // A delay's timer carries the delay itself — a Task — as its state; a CancellationTokenSource's carries the source.
        if (dueTime >= NeverDue || state is not Task)
        {
            return timer;
        }

        Interlocked.Increment(ref _asleep);
        return new Sleep(timer, this, SleepWithin?.Invoke());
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

    /// <summary>
    /// The clock moved on by <paramref name="by"/> once no waker holds its gate (<see cref="Waking"/>): the Advance itself then fires what
    /// it made due, before it returns. In real time, 15 s at the most: past it a failure that names the callback holding the gate, or
    /// that none is running — never a step that moves on and fires nothing.
    /// </summary>
    public async Task AdvanceAsync(TimeSpan by)
    {
        await InRealTimeAsync(() => !Waking, () => $"The fake clock's gate stayed shut for 15 s of real time: an Advance would fire nothing. {Holders()}");
        Advance(by);
    }

    /// <summary>Until <paramref name="loops"/> loops sleep on this clock, or <paramref name="done"/>.</summary>
    public Task AsleepAsync(int loops, Func<bool>? done = null, Func<string>? describe = null) =>
        InRealTimeAsync(
            () => Asleep == loops || done?.Invoke() == true,
            () => $"Never got to where {loops} loop(s) wait for the clock ({Asleep} asleep).{Environment.NewLine}{describe?.Invoke()}");

    // The platform's frames that made a budget, innermost first (an async method's state machine named as its method): for a
    // report of who makes budgets, never to decide anything — an inlined frame renames its maker.
    private static string Maker(StackTrace trace)
    {
        var frames = new List<string>();
        foreach (var frame in trace.GetFrames())
        {
            if (frame.GetMethod() is not { DeclaringType: { } type } method)
            {
                continue;
            }

            var owner = type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false) && type.DeclaringType is { } outer ? outer : type;
            if (owner.Namespace is not { } space || !space.StartsWith("Platform.", StringComparison.Ordinal) || space.StartsWith("Platform.GameHost.Tests", StringComparison.Ordinal))
            {
                continue;
            }

            var line = $"{owner.Name}.{(type == owner ? method.Name : type.Name.Split('>')[0].TrimStart('<'))}";
            if (frames.Count == 0 || frames[^1] != line)
            {
                frames.Add(line);
            }

            if (frames.Count == 2)
            {
                break;
            }
        }

        return frames.Count == 0 ? "(no platform frame)" : string.Join(" < ", frames);
    }

    // The callback as the clock fires it, watched while it runs: to name the one that holds the gate (AdvanceAsync).
    private TimerCallback Watched(TimerCallback callback, TimeSpan dueTime) => state =>
    {
        var firing = Interlocked.Increment(ref _firings);
        _firing[firing] = new Firing(callback, state, dueTime, Environment.CurrentManagedThreadId, Stopwatch.GetTimestamp());
        try
        {
            callback(state);
        }
        finally
        {
            _firing.TryRemove(firing, out _);
        }
    };

    private string Holders()
    {
        var firing = _firing.Values.ToList();
        return firing.Count == 0
            ? "No callback of this clock is running: the gate was left shut."
            : "Running: " + string.Join("; ", firing.Select(one =>
                $"{one.Callback.Method.DeclaringType?.FullName}.{one.Callback.Method.Name} (state {one.State?.GetType().Name ?? "null"}, set {one.DueTime} ahead) on thread {one.Thread} for {Stopwatch.GetElapsedTime(one.Since).TotalSeconds:0.0} s"));
    }

    private readonly record struct Firing(TimerCallback Callback, object? State, TimeSpan DueTime, int Thread, long Since);

    private sealed class CountedScope : IDisposable
    {
        public void Dispose() => t_counted = false;
    }

    /// <summary>A sleep is over when its timer is disposed: a delay disposes it when it comes due and when it is cancelled.</summary>
    private sealed class Sleep(ITimer timer, StagedClock clock, IDisposable? within) : ITimer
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
                within?.Dispose();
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
