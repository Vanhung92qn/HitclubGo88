using Games.TaiXiu;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.GameHost.Tests.RoundDriverHarness;
using Platform.GameHost.Games.TaiXiu.Classic;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu's background loops — the driver's steps and its lease keeper, the round view's reads, the bet writer's batches,
/// the narrator's steps — each made to end while its host runs (review P5.6 round 1, D-4 and N-10). The host must be told at once, as P4's loops tell it
/// (<c>BackgroundLoops</c>: the service fails, the host stops and the container restarts): a loop that ended in silence
/// left a host that looked alive with the game standing still — no line, no number, and a reconciler that could stay green.
/// </summary>
/// <remarks>
/// A log line that throws stands for the fault no path of a loop expects, as in P4.6: each loop has lines outside every
/// catch of its own.
/// </remarks>
public sealed class TaiXiuLoopSupervisionTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The step loop ends: the keeper would renew the lease forever for a host that never steps, and no other host could
    /// ever take it. The host is told — and its drain, which follows, still works with the loop gone: nobody takes the
    /// lease, and the open round is refunded before the host exits.
    /// </summary>
    [Fact]
    public async Task A_driver_whose_step_loop_ends_tells_its_host_and_its_drain_still_ends_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var store = new HookedRounds(world.Store);
        var log = new LineThatThrows<RoundDriver>("the driver's turn failed");
        await using var driver = new RoundDriver(store, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-a", Fast);
        await driver.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        // A turn fails for a reason that is not the database being away, and the line about it throws.
        log.Armed = true;
        store.Before = (call, _) => call == StoreCall.ReadLatestRound ? throw new InvalidDataException("a failure nobody expected") : Task.CompletedTask;
        var fault = await FaultToldToTheHostAsync(driver);
        store.Before = (_, _) => Task.CompletedTask;

        Assert.Contains("the driver's turn failed", fault.Message, StringComparison.Ordinal);
        Assert.NotNull(driver.Lease);
        await driver.DrainAsync(Ct);
        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The keeper ends — on a line of its own that no catch of it covers, the one that says the lease was not renewed for
    /// the self-fence (the database is away here): the step loop would go on, taking leases nobody renews. The host is
    /// told; its drain and its disposal, which follow, do not fail on the loop gone — with the database back, the drain
    /// finds nobody to take the lease and refunds the open round.
    /// </summary>
    /// <remarks>
    /// Review P5.6 round 2, D2-7: this test used to arm the line "was taken by another host", which the keeper writes
    /// INSIDE its try. The keeper ended all the same — its catch wrote the thrown message, which repeats those words, and
    /// threw again — but only with the log throttle open, and it showed a fault of that line being swallowed, not told.
    /// </remarks>
    [Fact]
    public async Task A_driver_whose_lease_keeper_ends_tells_its_host()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var store = new HookedRounds(world.Store);
        var log = new LineThatThrows<RoundDriver>("not renewed for");
        await using var driver = new RoundDriver(store, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-a", Fast);
        await driver.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        // No renewal gets through: after the self-fence the keeper says so, and that line throws.
        log.Armed = true;
        store.Before = (call, _) => call == StoreCall.RenewLease ? throw new TimeoutException("the database is away") : Task.CompletedTask;
        var fault = await FaultToldToTheHostAsync(driver);
        store.Before = (_, _) => Task.CompletedTask;

        Assert.Contains("not renewed for", fault.Message, StringComparison.Ordinal);
        Assert.NotNull(driver.Lease);
        await driver.DrainAsync(Ct);
        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>The view's loop ends: every bet of this host would be judged against a round that no longer moves.</summary>
    [Fact]
    public async Task A_round_view_whose_loop_ends_tells_its_host()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var store = new HookedRounds(new NoTaiXiuRounds())
        {
            Before = (call, _) => call == StoreCall.ReadLatestRound ? throw new InvalidDataException("a failure nobody expected") : Task.CompletedTask,
        };
        var log = new LineThatThrows<TaiXiuRoundView>("Tài Xỉu's round could not be read") { Armed = true };
        await using var view = new TaiXiuRoundView(store, new DatabaseWork(new NoLedger(), TimeProvider.System, gate), TimeProvider.System, log);

        await view.StartAsync(Ct);
        var fault = await FaultToldToTheHostAsync(view);

        Assert.Contains("Tài Xỉu's round could not be read", fault.Message, StringComparison.Ordinal);
    }

    /// <summary>The writer's loop ends: every bet of this host from then on would wait in a queue nobody reads.</summary>
    [Fact]
    public async Task A_bet_writer_whose_loop_ends_tells_its_host()
    {
        var log = new LineThatThrows<BetWriter>("failed; its bets are answered busy") { Armed = true };
        await using var writer = new BetWriter(
            (_, _) => throw new InvalidDataException("a failure nobody expected"),
            (_, _) => throw new NotSupportedException("No batch of this test may be applied: none has a fate to read."),
            RetryJitter.None,
            TimeProvider.System,
            TaiXiuMetrics.Unread,
            log);
        await writer.StartAsync(Ct);

        _ = writer.PlaceAsync(1, new BetRequest(Guid.NewGuid(), 1_001, 1, Side.Tai, 1_000));
        var fault = await FaultToldToTheHostAsync(writer);

        Assert.Contains("failed; its bets are answered busy", fault.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The narrator's loop ends: every socket of this host would watch a game nobody tells any more — no new round, no
    /// result, no snapshot. The host is told; the narrator's disposal, which follows, does not fail on the loop gone.
    /// </summary>
    [Fact]
    public async Task A_narrator_whose_loop_ends_tells_its_host()
    {
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var database = new DatabaseWork(new NoLedger(), TimeProvider.System, gate);
        // A round to tell, whose results cannot be read — for a reason that is not the database being away.
        var rounds = new ScriptedRounds { HistoryFault = new InvalidDataException("a failure nobody expected") };
        var opened = DateTimeOffset.UtcNow;
        var classic = new RoundParameters(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(15), 200, 1_000);
        rounds.Show(new RoundRecord(10, 1, RoundStatus.Open, classic, opened, opened + classic.Betting, null, null, null, null, null));
        await using var view = new TaiXiuRoundView(rounds, database, TimeProvider.System, NullLogger<TaiXiuRoundView>.Instance);
        var log = new LineThatThrows<TaiXiuNarrator>("Tài Xỉu's narrator failed") { Armed = true };
        await using var narrator = new TaiXiuNarrator(
            TaiXiuClassicGame.GameId, view, rounds, new OpenGameSwitches(), new ScriptedChat(), TaiXiuClassicSunwinWire.Instance, database, RetryJitter.None, new WakePump(TimeProvider.System), TimeProvider.System,
            TaiXiuMetrics.Unread, log);

        await view.StartAsync(Ct);
        await narrator.StartAsync(Ct);
        var fault = await FaultToldToTheHostAsync(narrator);

        Assert.Contains("Tài Xỉu's narrator failed", fault.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The fault a hosted service ended with, as its host learns of it: only a <see cref="BackgroundService"/>'s end reaches
    /// the host — through its ExecuteTask, which the host awaits and stops on.
    /// </summary>
    private static async Task<Exception> FaultToldToTheHostAsync(IHostedService service)
    {
        var supervised = Assert.IsAssignableFrom<BackgroundService>(service);
        var running = supervised.ExecuteTask;
        Assert.NotNull(running);
        await Task.WhenAny(running, Task.Delay(Patience, Ct));
        Assert.True(running.IsFaulted, $"the service is {running.Status}, not failed");
        return running.Exception!.GetBaseException();
    }

    /// <summary>A log whose lines containing <paramref name="text"/> throw once armed; every other line is dropped.</summary>
    private sealed class LineThatThrows<T>(string text) : ILogger<T>
    {
        private volatile bool _armed;

        public bool Armed
        {
            get => _armed;
            set => _armed = value;
        }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            var line = formatter(state, exception);
            if (Armed && line.Contains(text, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"A log line threw: {line}");
            }
        }
    }
}
