using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Live;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// A live game's round driver on real PostgreSQL (docs/THIET-KE-LIVE.md §5.7): with its lease it opens our round on the Dealer's,
/// closes it once its close has come, settles it on the Dealer's result — each by itself, turn after turn —, and its drain hands the
/// lease over and voids nothing. And the timing it lays rounds with, from <c>Live:Betting</c>, overridable per game, refused at
/// startup when it cannot be played under.
/// </summary>
public sealed class LiveRoundDriverTests(PostgresFixture fixture)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_its_lease_the_driver_opens_closes_and_settles_a_round_by_itself_and_its_drain_hands_the_lease_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = new LiveRoundDriver(
            world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production);
        var loops = driver.Start();

        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var round = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 7, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        var request = LiveWorld.Request(alice, (LiveWorld.A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await world.BetAsync(round!.Id, Ct, request)).Answers[request.RequestId].Fate);

        // Its close has come: closed by the driver. Then the Dealer's result: settled by the driver.
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        await world.DealerResultAsync(7, "A", Ct);
        driver.Wake();
        await UntilAsync(() => world.Store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Settled });
        Assert.Equal(100_000 - 10_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));

        await driver.DrainAsync(Ct);

        Assert.True(await db.ScalarAsync<bool>($"SELECT offered FROM game.lease WHERE game_id = {LiveWorld.GameId}"));
        Assert.All(loops, loop => Assert.True(loop.IsCompleted));
        Assert.Equal("3", await world.RoundAsync(round.Id, "status"));
    }

    /// <summary>
    /// A jackpot game's driver (§5.14): it keeps what the table showed of its guests in the close, and decides a pop — paying the
    /// players — BEFORE the round's settlement, by itself.
    /// </summary>
    [Fact]
    public async Task A_jackpot_games_driver_keeps_the_guests_at_close_and_pays_the_pop_before_it_settles()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(327, open: true, "the tests", "open for the tests", Ct));
        var catalog = new LiveWorld.TestCatalog(new JackpotRules());
        var store = new LiveBetStore(db.App, db.Ledger, catalog, TimeProvider.System);
        var mirror = new LiveRoundStore(db.App);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = new LiveRoundDriver(
            store, 327, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production,
            new LiveJackpotStore(db.App, db.Ledger, catalog), new Guests());
        driver.Start();

        await using (var open = db.Admin.CreateCommand(
            "INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet) VALUES (327, 8, 1, clock_timestamp(), clock_timestamp() + interval '1 minute', 60)"))
        {
            await open.ExecuteNonQueryAsync(Ct);
        }

        await mirror.RecordJackpotAsync(327, 8, new LiveJackpotSighting(Amount: 1_000_000), Ct);
        driver.Wake();
        var round = await UntilAsync(() => store.ReadRoundOfSessionAsync(327, 8, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        var request = LiveWorld.Request(alice, (LiveWorld.A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await store.PostBetBatchAsync(LiveWorld.Batch(round!.Id, request), Ct)).Answers[request.RequestId].Fate);

        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM game.live_guest_stake WHERE round_id = {round.Id}"));
        await mirror.RecordJackpotAsync(327, 8, new LiveJackpotSighting(AmountAtResult: 1_000_000, Raw: "3,3"), Ct);
        // The Dealer's table itself says it popped (the mirror's is_jackpot): a pop needs it (live-core-8).
        await mirror.SettleAsync(327, 8, "A", null, null, "3,3", true, DateTimeOffset.UtcNow, Ct);
        driver.Wake();
        await UntilAsync(() => store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Settled });

        // Half the jackpot (10 000 of 20 000 on A, the guest's the other half), then A's 1.95.
        Assert.Equal(100_000 - 10_000 + 500_000 + 19_500, await world.BalanceAsync(alice.Main, Ct));
        Assert.True(await db.ScalarAsync<bool>(
            $"SELECT p.decided_at < r.settled_at FROM game.live_jackpot_pop AS p JOIN game.live_bet_round AS r ON r.id = p.round_id WHERE p.round_id = {round.Id}"));
        await driver.DrainAsync(Ct);
    }

    /// <summary>Tài Xỉu C5 Jackpot 327 by the tests' rules: LiveWorld's gates and returns, the jackpot popping on the winning gate for "3,3".</summary>
    private sealed class JackpotRules : Platform.Core.Live.ILiveRules, Platform.Core.Live.ILiveJackpotRules
    {
        private readonly LiveWorld.TestRules _rules = new(0, 327);

        public short GameId => 327;

        public IReadOnlyList<short> Gates => _rules.Gates;

        public Platform.Core.Live.LiveStakeLimits Limits => _rules.Limits;

        public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => _rules.ExclusiveGates;

        public int RakeBp => 0;

        public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => _rules.Returns(resultRaw);

        public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw) =>
            jackpotRaw == "3,3" && resultRaw == "A" ? [LiveWorld.A] : [];

        public string GateWords(short gate) => _rules.GateWords(gate);

        public string ResultWords(string resultRaw) => resultRaw;
    }

    /// <summary>The table of 327 as the tests see it: one guest on A at every close.</summary>
    private sealed class Guests : ILiveShownStakes
    {
        public short GameId => 327;

        public IReadOnlyList<LiveShownStake>? AtClose(long sessionId) => [new(3, "khach3", LiveWorld.A, 10_000)];
    }

    /// <summary>
    /// A host that lets the drivers go before its drain runs — the test host's teardown, seen as "Drain participant LiveRoundDrivers
    /// failed" (ObjectDisposedException) after the merge of d1ffaadf: the drain after the disposal throws nothing. The shape of BanCaDesks.
    /// </summary>
    [Fact]
    public async Task Drained_after_they_were_disposed_the_drivers_throw_nothing()
    {
        var drivers = new LiveRoundDrivers([]);
        await drivers.StartAsync(Ct);
        await drivers.DisposeAsync();

        await drivers.DrainAsync(Ct);
        await drivers.DisposeAsync();
    }

    [Fact]
    public async Task A_second_host_drives_nothing_while_the_first_holds_the_lease_and_takes_over_once_it_is_handed_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        await using var first = new LiveRoundDriver(world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production);
        await using var second = new LiveRoundDriver(world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-b", LeaseTiming.Production);
        first.Start();
        await UntilAsync(() => Task.FromResult(first.Lease), lease => lease is not null);
        second.Start();
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Null(second.Lease);

        await first.DrainAsync(Ct);

        var taken = await UntilAsync(() => Task.FromResult(second.Lease), lease => lease is not null);
        Assert.True(taken!.Epoch > 1);
        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        second.Wake();
        await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 7, Ct), r => r is { Status: LiveBetRoundStatus.Open });
    }

    [Fact]
    public void The_round_timing_is_the_owners_by_default_and_a_game_may_have_its_own()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["Live:Betting:Games:321:CloseMargin"] = "00:00:05",
            ["Live:Betting:Games:321:VoidAfter"] = "00:15:00",
        });

        Assert.Equal(new LiveRoundTiming(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(10)), options.TimingOf(322));
        Assert.Equal(new LiveRoundTiming(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(15)), options.TimingOf(321));
    }

    [Theory]
    [InlineData("Live:Betting:CloseMargin", "-00:00:01")]
    [InlineData("Live:Betting:LeastWindow", "00:00:00")]
    [InlineData("Live:Betting:Games:324:VoidAfter", "00:00:30")]
    [InlineData("Live:Betting:Games:324:VoidAfter", "00:31:00")]
    [InlineData("Live:Betting:Games:316:CloseMargin", "00:00:03")]
    public void A_timing_that_cannot_be_played_under_stops_the_host_at_startup(string key, string value)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Bind(new Dictionary<string, string?> { [key] = value }));

        Assert.Contains("Live:Betting", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review of C2.6: a round whose settlement fails every time — here a win that would carry its player's main account past what the
    /// client counts exactly — is left where it stands, and holds none of its game's other rounds: the next Dealer round is still opened,
    /// closed and settled by the driver.
    /// </summary>
    [Fact]
    public async Task A_round_whose_settlement_fails_every_time_holds_none_of_its_games_other_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var rich = await world.Players.PlayerAsync(Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount - 9_000, Ct);
        await using var driver = new LiveRoundDriver(
            world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, NullLogger.Instance, "host-a", LeaseTiming.Production);
        var loops = driver.Start();

        await world.DealerOpensAsync(1, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var stuck = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 1, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        var request = LiveWorld.Request(rich, (LiveWorld.A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await world.BetAsync(stuck!.Id, Ct, request)).Answers[request.RequestId].Fate);
        await world.ShiftAsync(stuck.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(stuck.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        // 19,500 back would take the account 500 past 2^53 - 1: its settlement fails, every turn.
        await world.DealerResultAsync(1, "A", Ct);

        await world.DealerOpensAsync(2, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var next = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 2, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        await world.ShiftAsync(next!.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(next.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        await world.DealerResultAsync(2, "B", Ct);
        driver.Wake();
        await UntilAsync(() => world.Store.ReadRoundAsync(next.Id, Ct), r => r is { Status: LiveBetRoundStatus.Settled });

        await driver.DrainAsync(Ct);

        Assert.All(loops, loop => Assert.True(loop.IsCompleted));
        Assert.Equal("2", await world.RoundAsync(stuck.Id, "status"));
        Assert.Equal(Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount - 19_000, await world.BalanceAsync(rich.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(stuck.Id, Ct));
    }

    private static LiveBettingOptions Bind(Dictionary<string, string?> values) =>
        LiveBettingOptions.Bind(new ConfigurationBuilder().AddInMemoryCollection(values).Build());

    /// <summary>
    /// A result the game's rules cannot read (live-core-12): the round is frozen and refunded as before, and the game's diagnosis of the
    /// string is logged with its code — after the freeze, which stands even when the diagnosis throws.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unreadable_result_is_refunded_and_logged_with_the_games_diagnosis(bool diagnosisThrows)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await LiveWorld.CreateAsync(db, Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var log = new ListLogger();
        await using var driver = new LiveRoundDriver(
            world.Store, LiveWorld.GameId, LiveWorld.Timing, TimeProvider.System, log, "host-a", LeaseTiming.Production,
            diagnosis: new ZDiagnosis(diagnosisThrows));
        var loops = driver.Start();

        await world.DealerOpensAsync(7, TimeSpan.FromMinutes(1), Ct);
        driver.Wake();
        var round = await UntilAsync(() => world.Store.ReadRoundOfSessionAsync(LiveWorld.GameId, 7, Ct), r => r is { Status: LiveBetRoundStatus.Open });
        var request = LiveWorld.Request(alice, (LiveWorld.A, 10_000));
        Assert.Equal(LiveBetFate.Taken, (await world.BetAsync(round!.Id, Ct, request)).Answers[request.RequestId].Fate);
        await world.ShiftAsync(round.Id, TimeSpan.FromMinutes(2), Ct);
        await UntilAsync(() => world.Store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Closed });
        await world.DealerResultAsync(7, "Z", Ct);
        driver.Wake();
        await UntilAsync(() => world.Store.ReadRoundAsync(round.Id, Ct), r => r is { Status: LiveBetRoundStatus.Voided });
        await driver.DrainAsync(Ct);

        Assert.All(loops, loop => Assert.True(loop.IsCompleted));
        Assert.Equal("3", await world.RoundAsync(round.Id, "void_reason"));
        Assert.Equal(100_000, await world.BalanceAsync(alice.Main, Ct));
        if (diagnosisThrows)
        {
            Assert.Contains(log.Lines, line => line.Level == LogLevel.Error && line.Text.Contains("diagnosis of round", StringComparison.Ordinal));
        }
        else
        {
            var told = Assert.Single(log.Lines, line => line.Text.Contains("does not read:", StringComparison.Ordinal));
            Assert.Equal(LogLevel.Warning, told.Level);
            Assert.Contains("z-unknown (Z)", told.Text, StringComparison.Ordinal);
        }
    }

    private static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        for (var waited = TimeSpan.Zero; ; waited += TimeSpan.FromMilliseconds(100))
        {
            var value = await read();
            if (done(value))
            {
                return value;
            }

            Assert.True(waited < Patience, $"Waited {Patience}: still {value}.");
            await Task.Delay(TimeSpan.FromMilliseconds(100), Ct);
        }
    }

    /// <summary>A game's diagnosis that names every result "z-unknown" — or throws.</summary>
    private sealed class ZDiagnosis(bool throws) : ILiveResultDiagnosis
    {
        public LiveResultProblem? Diagnose(string resultRaw) =>
            throws ? throw new InvalidOperationException("a diagnosis that fails") : new LiveResultProblem("z-unknown", "Kết quả lạ", resultRaw);
    }

    /// <summary>Every line logged, as formatted.</summary>
    private sealed class ListLogger : ILogger
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Text)> _lines = new();

        public IReadOnlyList<(LogLevel Level, string Text)> Lines => [.. _lines];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            _lines.Enqueue((logLevel, formatter(state, exception)));
    }
}
