using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// What the round driver's test classes share: lease timings, drivers started over the real store, waits on a round's
/// status, the drivers' log (shown when a wait fails), and clocks that run ahead or stand still. Several classes, so that
/// they run side by side: each test plays rounds in real time.
/// </summary>
internal static class RoundDriverHarness
{
    /// <summary>
    /// Shorter than production (10 s, 2 s, 1 s, 6 s), with the same proportions — and room for a database reached through a
    /// tunnel while other test classes load it: a 2 s lease lapsed under a void that took longer, and the driver's own
    /// fence refused it again and again (correctly).
    /// </summary>
    public static readonly LeaseTiming Fast = new(
        Lifetime: TimeSpan.FromSeconds(4), Renew: TimeSpan.FromMilliseconds(500), Acquire: TimeSpan.FromMilliseconds(200), SelfFence: TimeSpan.FromSeconds(3));

    /// <summary>
    /// For what a driver does when it cannot renew: a self-fence (2 s) and a lifetime (6 s) far enough apart, and from the
    /// renewal period, for an outage to be placed surely past the one and short of the other, or past both.
    /// </summary>
    public static readonly LeaseTiming Patient = new(
        Lifetime: TimeSpan.FromSeconds(6), Renew: TimeSpan.FromMilliseconds(500), Acquire: TimeSpan.FromMilliseconds(200), SelfFence: TimeSpan.FromSeconds(2));

    public static readonly Dice Thirteen = new(2, 5, 6);

    /// <summary>Rounds that take bets for <paramref name="seconds"/>, with the shortest paying time a host starts with.</summary>
    public static RoundParameters Betting(int seconds) =>
        new(TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(TaiXiuOptions.MinimumPayingSeconds), 200, 1_000);

    /// <summary>
    /// Places bets in a round that still has time, checks they were all taken, then brings the round's close a second
    /// away. For a test that needs a round WITH BETS to close soon: placed inside a betting time of a second, the batch
    /// lost its race with the close once (2026-10-10, a machine running the whole suite) — refused, unnoticed, and the
    /// round was paid with nobody in it.
    /// </summary>
    public static async Task BetThenCloseSoonAsync(TaiXiuWorld world, RoundRecord round, params BetRequest[] bets)
    {
        var outcome = await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, bets), Ct);
        Assert.Equal(bets.Length, outcome.Taken.Count);
        await world.CloseInAsync(round.Id, TimeSpan.FromSeconds(1), Ct);
    }

    /// <summary>
    /// Waits until the DATABASE's clock is at <paramref name="moment"/>: a store takes or refuses a bet by <c>clock_timestamp()</c>. The
    /// clock of a container on a development machine saws from 0.8 s ahead of the machine's to 0.5 s behind it every half minute
    /// (measured 2026-12-27), so a bet sent on the machine's clock was now and then refused as early.
    /// </summary>
    public static async Task ReachedAsync(TestDatabase db, DateTimeOffset moment)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!await db.ScalarAsync<bool>($"SELECT clock_timestamp() >= to_timestamp({moment.ToUnixTimeMilliseconds()} / 1000.0)"))
        {
            await Task.Delay(20, timeout.Token);
        }
    }

    public static async Task<RoundDriver> StartedAsync(TaiXiuWorld world, string host, RoundParameters parameters, TaiXiuMetrics? metrics = null)
    {
        var driver = new RoundDriver(world.Store, parameters, new SameFaces(Thirteen), TimeProvider.System, metrics ?? TaiXiuMetrics.Unread, new DriverLog(host), host, Fast);
        await driver.StartAsync(Ct);
        return driver;
    }

    /// <summary>
    /// The game's newest round once <paramref name="condition"/> holds for it. Out of patience, the failure tells what the
    /// drivers of the test logged and the round as last read.
    /// </summary>
    public static async Task<RoundRecord> RoundAsync(TaiXiuWorld world, Func<RoundRecord, bool> condition, TimeSpan? patience = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience ?? TimeSpan.FromSeconds(10));
        RoundRecord? last = null;
        try
        {
            while (true)
            {
                last = await world.Store.ReadLatestRoundAsync(timeout.Token);
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"The round never got there. Last read: {last}\nDrivers:\n{DriverLog.Lines}");
        }
    }

    /// <summary>
    /// Round <paramref name="roundId"/> once <paramref name="condition"/> holds for it — read by its id: a driver opens the
    /// next round right after settling or voiding one, and a wait on the NEWEST round then never sees the one it waits for
    /// (the flaky failures of 2026-10-09: the driver had settled or voided the round; the test was looking elsewhere).
    /// </summary>
    public static async Task<RoundRecord> RoundAsync(TaiXiuWorld world, long roundId, Func<RoundRecord, bool> condition, TimeSpan? patience = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience ?? TimeSpan.FromSeconds(10));
        RoundRecord? last = null;
        try
        {
            while (true)
            {
                last = await world.Store.ReadRoundAsync(roundId, timeout.Token);
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"Round {roundId} never got there. Last read: {last}" + Environment.NewLine + "Drivers:" + Environment.NewLine + DriverLog.Lines);
        }
    }

    public static async Task<TaiXiuLease> LeaseOfAsync(RoundDriver driver, TimeSpan patience)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience);
        while (true)
        {
            if (driver.Lease is { } lease)
            {
                return lease;
            }

            await Task.Delay(20, timeout.Token);
        }
    }

    public static Task<string?> LeaseHostAsync(TestDatabase db) =>
        db.ScalarAsync<string?>("SELECT holder_host FROM game.lease WHERE game_id = 100");

    /// <summary>What the test's drivers logged, in order, with the time and the driver's host: shown when a wait fails.</summary>
    public sealed class DriverLog(string host) : ILogger
    {
        private static readonly System.Collections.Concurrent.ConcurrentQueue<string> Written = new();
        private readonly System.Collections.Concurrent.ConcurrentQueue<(LogLevel Level, string Message)> _own = new();

        public static string Lines => string.Join('\n', Written);

        /// <summary>This driver's own lines, in order: for the tests of what a driver says.</summary>
        public IReadOnlyList<(LogLevel Level, string Message)> Records => [.. _own];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var text = formatter(state, exception);
            _own.Enqueue((logLevel, text));
            Written.Enqueue($"{DateTimeOffset.UtcNow:HH:mm:ss.fff} {host} {logLevel}: {text}{(exception is null ? "" : " — " + exception.GetType().Name + ": " + exception.Message)}");
        }
    }

    /// <summary>
    /// The system clock with timers a test can freeze: while stalled no timer of this provider fires — a process that
    /// does not run while the world's clock goes on. <see cref="Resume"/> ends the stall and hands back the timers that
    /// came due during it, in the order they did, for the test to fire in the order it wants.
    /// </summary>
    public sealed class StallableClock : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<Action> _due = [];
        private bool _stalled;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(
                fired =>
                {
                    lock (_gate)
                    {
                        if (_stalled)
                        {
                            _due.Add(() => callback(fired));
                            return;
                        }
                    }

                    callback(fired);
                },
                state,
                dueTime,
                period);

        public void Stall()
        {
            lock (_gate)
            {
                _stalled = true;
            }
        }

        public List<Action> Resume()
        {
            lock (_gate)
            {
                _stalled = false;
                var due = _due.ToList();
                _due.Clear();
                return due;
            }
        }
    }

    /// <summary>The system clock moved by a fixed amount: its timers and elapsed times are the system's.</summary>
    public sealed class SkewedClock(TimeSpan ahead) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + ahead;
    }

    /// <summary>The same faces every roll: the tests know who wins.</summary>
    public sealed class SameFaces(Dice dice) : IDieSource
    {
        private int _next;

        public int NextFace() => (_next++ % 3) switch
        {
            0 => dice.First,
            1 => dice.Second,
            _ => dice.Third,
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}
