using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using static Platform.GameHost.Tests.RoundDriverHarness;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// A round driver over <see cref="ScriptedGame"/>, holding the lease, on a clock the test moves — in step with the
/// driver: the clock moves on only once the driver's loops have gone to sleep (<see cref="QuietAsync"/>), so every call
/// of the driver happens at the instant of the game's clock its own code asked for, on any machine. For what a driver
/// DECIDES and WHEN, turn by turn — its drain, its lease's keeper, its schedule — with no real second waited and no
/// margin of real time held.
/// </summary>
internal sealed class DriverStage : IAsyncDisposable
{
    /// <summary>
    /// Production's lease, and a keeper that never has its turn (a renewal period of an hour): the lease lapses when the
    /// test's script leaves the driver without an answer for its lifetime, or says so — never on the keeper's own beat.
    /// </summary>
    public static readonly LeaseTiming NoKeeper = new(
        Lifetime: TimeSpan.FromSeconds(10), Renew: TimeSpan.FromHours(1), Acquire: TimeSpan.FromSeconds(1), SelfFence: TimeSpan.FromHours(1));

    public static readonly RoundParameters Parameters = new(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);

    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(50);

    // The driver's loops that sleep on the clock within a test: the one that steps — the step loop, then the drain — and
    // the keeper, when its period is one the test lives to see.
    private readonly int _loops;
    private Task? _draining;

    private DriverStage(LeaseTiming timing, TaiXiuMetrics metrics)
    {
        Clock = new StagedClock(new DateTimeOffset(2026, 10, 10, 12, 0, 0, TimeSpan.Zero));
        Game = new ScriptedGame(Clock);
        Log = new TimedLog(Clock);
        Driver = new RoundDriver(Game, Parameters, new SameFaces(Thirteen), Clock, metrics, Log, "host-blue", timing, (Game, TaiXiuClassicGame.GameId));
        _loops = timing.Renew < StagedClock.NeverDue ? 2 : 1;
    }

    public StagedClock Clock { get; }

    public ScriptedGame Game { get; }

    public TimedLog Log { get; }

    public RoundDriver Driver { get; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The game as <paramref name="arrange"/> leaves it, and a driver that has taken its lease.</summary>
    /// <param name="timing">The lease's timings: <see cref="NoKeeper"/> unless given.</param>
    /// <param name="metrics">The driver's numbers, when the test reads them.</param>
    public static async Task<DriverStage> DrivingAsync(Action<ScriptedGame> arrange, LeaseTiming? timing = null, TaiXiuMetrics? metrics = null)
    {
        var stage = new DriverStage(timing ?? NoKeeper, metrics ?? TaiXiuMetrics.Unread);
        arrange(stage.Game);
        await stage.Driver.StartAsync(Ct);
        await stage.RunUntilAsync(() => stage.Driver.Lease is not null, "the driver takes the lease");
        return stage;
    }

    /// <summary>
    /// The host is told to stop: the driver's drain, on its way. Returned once the step loop it stops has ended its
    /// sleep — on another thread — and the drain itself waits for the clock.
    /// </summary>
    public async Task<Task> DrainAsync(CancellationToken share = default)
    {
        var woken = Clock.Woken;
        var draining = _draining = Driver.DrainAsync(share);
        await InRealTimeAsync(() => Clock.Woken > woken || draining.IsCompleted, "the drain stops the step loop");
        await QuietAsync();
        return draining;
    }

    /// <summary>Moves the clock on, step by step, until <paramref name="there"/>: two minutes of it at most.</summary>
    public async Task RunUntilAsync(Func<bool> there, string what)
    {
        await QuietAsync();
        for (var steps = 0; !there(); steps++)
        {
            if (steps > 2_400)
            {
                throw new Xunit.Sdk.XunitException($"Never got to where {what}.{Environment.NewLine}{Describe()}");
            }

            Clock.Advance(Step);
            await QuietAsync();
        }
    }

    public async Task RunForAsync(TimeSpan time)
    {
        var until = Clock.GetUtcNow() + time;
        await RunUntilAsync(() => Clock.GetUtcNow() >= until, $"{time} have passed");
    }

    public ValueTask DisposeAsync() => Driver.DisposeAsync();

    /// <summary>
    /// Until the driver waits for the clock again: each of its loops asleep on the clock, or inside a call of the game
    /// that does not come back (the game answers every other call at once, so nothing else can keep a loop) — or the
    /// drain done. The budget of a query is neither: it runs while its loop works (StagedClock). A wait in real time,
    /// with patience and no meaning: it only keeps the clock from running ahead of a driver that has not had the
    /// processor yet.
    /// </summary>
    private Task QuietAsync() =>
        InRealTimeAsync(() => Clock.Asleep + Game.Waiting == _loops || _draining is { IsCompleted: true }, "the driver waits for the clock");

    private Task InRealTimeAsync(Func<bool> there, string what) =>
        StagedClock.InRealTimeAsync(
            there, () => $"Never got to where {what} ({Clock.Asleep} asleep, {Game.Waiting} in a call).{Environment.NewLine}{Describe()}");

    private string Describe() =>
        $"Round: {Game.Round}{Environment.NewLine}Calls:{Environment.NewLine}"
        + string.Join(Environment.NewLine, Game.Calls.TakeLast(60).Select(c => $"  {c.At:HH:mm:ss.fff} {c.Call} answered={c.Answered} applied={c.Applied}"))
        + $"{Environment.NewLine}Log:{Environment.NewLine}"
        + string.Join(Environment.NewLine, Log.Lines.Select(l => $"  {l.At:HH:mm:ss.fff} {l.Level}: {l.Message}"));
}
