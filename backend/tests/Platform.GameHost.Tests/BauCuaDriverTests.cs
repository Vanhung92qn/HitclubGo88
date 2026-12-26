using Games.BauCua;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Platform.Core.Time;
using Platform.GameHost.Games.BauCua;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bau Cua's round driver over the real store (docs/THIET-KE-BAU-CUA.md §4.6): it draws and opens a round, closes it at its
/// time, settles it after the result phase — paying what the bets won — and opens the next once it has ended; it waits while
/// the game's switch is closed; with nobody to take its lease at a stop it ends the round. Real time on short schedules.
/// </summary>
public sealed class BauCuaDriverTests(PostgresFixture fixture)
{
    /// <summary>A round of about 3.4 s: 0.5 start, 1.5 betting, 0.3 lock, 0.6 result, 0.5 finish.</summary>
    private static readonly BauCuaOptions Short = new(
        BauCuaFourReelsOptions.GameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromMilliseconds(1_500),
            locked: TimeSpan.FromMilliseconds(300),
            reveal: TimeSpan.FromMilliseconds(600),
            finish: TimeSpan.FromMilliseconds(500)),
        1_000,
        GateLimits.Default,
        ReelLayout.Four);

    /// <summary>A round of about 14 s, 12 s of it betting.</summary>
    private static readonly BauCuaOptions LongBetting = new(
        BauCuaFourReelsOptions.GameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromSeconds(12),
            locked: TimeSpan.FromMilliseconds(300),
            reveal: TimeSpan.FromMilliseconds(600),
            finish: TimeSpan.FromMilliseconds(500)),
        1_000,
        GateLimits.Default,
        ReelLayout.Four);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_is_opened_closed_settled_and_followed_by_the_next_and_its_bets_are_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a");

        var round = await BettingAsync(world);
        var request = BauCuaWorld.Request(player, 1, ((int)Animal.Deer, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);
        Assert.Equal(BauCuaBetFate.Taken, outcome.Answers[request.RequestId].Fate);

        var settled = await RoundAsync(world, round.Id, r => r.Status == BauCuaRoundStatus.Settled);
        // What Deer won depends on the dice the driver drew: 0/2/3/4 times the stake for 0/1/2/3 matching dice.
        var expected = 100_000 - 10_000 + (10_000 * Paytable.ReturnMultiple(Animal.Deer, settled.Dice));
        Assert.Equal(expected, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.True(settled.SettledAt >= settled.Times.Settles, "settled before the result phase ended on the database's clock");

        var next = await RoundAsync(world, r => r.Gn == round.Gn + 1);
        Assert.True(next.Times.Opens >= settled.Times.Ends, "the next round opened before the last one ended");
    }

    [Fact]
    public async Task While_the_switch_is_closed_no_round_opens_and_the_first_after_it_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        var store = new BauCuaRoundStore(db.App, db.Ledger, TimeProvider.System, BauCuaFourReelsOptions.GameId, layout: ReelLayout.Four);
        await using var driver = new BauCuaDriver(
            store, Short, new CryptoRandomSource(), TimeProvider.System, BauCuaMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a",
            RoundDriverHarness.Fast, switches);
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Null(await store.ReadLatestRoundAsync(Ct));

        Assert.NotNull(await switches.SetAsync(BauCuaFourReelsOptions.GameId, open: true, "the tests", null, Ct));
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        Assert.Equal(1, (await RoundAsync(world, r => true)).Gn);
    }

    [Fact]
    public async Task A_stop_with_nobody_to_take_the_lease_leaves_no_round_live()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a");
        var round = await BettingAsync(world);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, ((int)Animal.Deer, 10_000)));

        using var drainTime = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        drainTime.CancelAfter(TimeSpan.FromSeconds(30));
        await driver.DrainAsync(drainTime.Token);

        var ended = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.NotNull(ended);
        Assert.True(ended.Status is BauCuaRoundStatus.Settled or BauCuaRoundStatus.Voided, $"left {ended.Status}");
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        var latest = await world.Store.ReadLatestRoundAsync(Ct);
        Assert.False(latest!.IsLive, $"round #{latest.Gn} left {latest.Status}");
    }

    /// <summary>
    /// A deploy (docs/HOP-DONG-DUAL.md L5): the draining host offers its lease, the other colour takes it, and the round goes
    /// on under it to its settlement — its bets paid. A drain never refunds a round another host can play.
    /// </summary>
    [Fact]
    public async Task A_drain_with_another_host_running_hands_its_round_over_and_the_round_is_settled_never_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        // Long enough betting: a drain never offers its lease in the last BauCuaDriver.HandOverGuard (5 s) of it.
        await using var blue = await StartedAsync(world, "host-blue", LongBetting);
        var round = await BettingAsync(world);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, ((int)Animal.Deer, 10_000)));
        await using var green = await StartedAsync(world, "host-green", LongBetting);

        await blue.DrainAsync(Ct);

        var ended = await RoundAsync(world, round.Id, r => r.Status is BauCuaRoundStatus.Settled or BauCuaRoundStatus.Voided);
        Assert.Equal(BauCuaRoundStatus.Settled, ended.Status);
        Assert.Equal(100_000 - 10_000 + (10_000 * Paytable.ReturnMultiple(Animal.Deer, ended.Dice)), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal("host-green", await db.ScalarAsync<string>($"SELECT holder_host FROM game.lease WHERE game_id = {BauCuaFourReelsOptions.GameId}"));
    }

    /// <summary>
    /// A stop asked twice — a test host's disposal does: one drain, the second call waits for the first's — never a second
    /// hand-over racing the first's end of the round, nor one reading a database the host has let go.
    /// </summary>
    [Fact]
    public async Task A_drain_asked_twice_drains_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var log = new RoundDriverHarness.DriverLog("host-a");
        await using var driver = await StartedAsync(world, "host-a", log: log);
        await RoundAsync(world, r => r.Status == BauCuaRoundStatus.Open);

        var first = driver.DrainAsync(Ct);
        var second = driver.DrainAsync(Ct);
        await Task.WhenAll(first, second);

        Assert.Same(first, second);
        Assert.Single(log.Records, record => record.Message.Contains("drain done", StringComparison.Ordinal));
    }

    /// <summary>
    /// A virtual table that is on and has not begun the round — this host has not told it — cannot say who holds the gate: the round closes
    /// plainly, its ask left for a close that can say, and the player on the gate alone is not given the whole pool.
    /// </summary>
    [Fact]
    public async Task A_close_whose_virtual_table_cannot_say_decides_no_ask_and_the_round_goes_on()
    {
        const short game = BauCuaFourReelsOptions.GameId;
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct, game, ReelLayout.Four);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        using var gate = new DatabaseGate(RealtimeMetrics.Unread, TimeProvider.System);
        var bots = new ConfigurationBuilder().AddInMemoryCollection([new("Bots:Enabled", "true")]).Build();
        var crowd = new BauCuaCrowd(Short, BauCuaBotOptions.FromConfiguration(bots, "Bots"), CrowdUses.None, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId));
        var jackpot = new BauCuaJackpot(
            game, asked: true, (On: true, Off: null), new JackpotStore(db.App), new DatabaseWork(db.Ledger, TimeProvider.System, gate),
            new BauCuaVirtualTable(crowd), TimeProvider.System, NullLogger<BauCuaJackpot>.Instance);
        var log = new RoundDriverHarness.DriverLog("host-a");
        await using var driver = await StartedAsync(world, "host-a", log: log, jackpot: jackpot);

        var round = await BettingAsync(world);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, ((int)Animal.Crab, 10_000)));
        Assert.True((await new BauCuaJackpotAsker(db.App, [game], [game]).AskAsync(game, (int)Animal.Crab, "owner", null, Ct)).Stands);

        var settled = await RoundAsync(world, round.Id, r => r.Status == BauCuaRoundStatus.Settled);
        Assert.Equal(100_000 - 10_000 + (10_000 * Paytable.ReturnMultiple(Animal.Crab, settled.Dice)), await world.BalanceAsync(player.Main, Ct));
        Assert.Equal("1", await db.ScalarAsync<string>($"SELECT string_agg(status::text, ',') FROM game.jackpot_pop WHERE round_id = {round.Id}"));
        Assert.Contains(log.Records, record => record.Message.Contains("closes without its jackpot", StringComparison.Ordinal));
    }

    private static async Task<BauCuaDriver> StartedAsync(
        BauCuaWorld world, string host, BauCuaOptions? options = null, RoundDriverHarness.DriverLog? log = null, BauCuaJackpot? jackpot = null)
    {
        var driver = new BauCuaDriver(
            world.Store, options ?? Short, new CryptoRandomSource(), TimeProvider.System, BauCuaMetrics.Unread, log ?? new RoundDriverHarness.DriverLog(host), host,
            RoundDriverHarness.Fast, new GameSwitchStore(world.Db.App), jackpot);
        await driver.StartAsync(Ct);
        return driver;
    }

    /// <summary>
    /// The newest round once its betting has begun on the DATABASE's clock — the store takes or refuses a bet by
    /// <c>clock_timestamp()</c>, not by this machine's clock. Waiting on this machine's alone sent bets a few milliseconds early
    /// whenever the container's clock lagged it: refused, now and then.
    /// </summary>
    private static async Task<BauCuaRoundRecord> BettingAsync(BauCuaWorld world)
    {
        var round = await RoundAsync(world, r => r.Status == BauCuaRoundStatus.Open && DateTimeOffset.UtcNow >= r.Times.Betting);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!await world.Db.ScalarAsync<bool>(
            $"SELECT clock_timestamp() >= to_timestamp({round.Times.Betting.ToUnixTimeMilliseconds()} / 1000.0)"))
        {
            await Task.Delay(20, timeout.Token);
        }

        return round;
    }

    private static Task<BauCuaRoundRecord> RoundAsync(BauCuaWorld world, Func<BauCuaRoundRecord, bool> condition) =>
        WaitAsync(() => world.Store.ReadLatestRoundAsync(Ct), condition, "the newest round");

    private static Task<BauCuaRoundRecord> RoundAsync(BauCuaWorld world, long roundId, Func<BauCuaRoundRecord, bool> condition) =>
        WaitAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition, $"round {roundId}");

    private static async Task<BauCuaRoundRecord> WaitAsync(Func<Task<BauCuaRoundRecord?>> read, Func<BauCuaRoundRecord, bool> condition, string what)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        BauCuaRoundRecord? last = null;
        try
        {
            while (true)
            {
                last = await read();
                if (last is { } round && condition(round))
                {
                    return round;
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException($"{what} never got there. Last read: {last}" + Environment.NewLine + "Drivers:" + Environment.NewLine + RoundDriverHarness.DriverLog.Lines);
        }
    }
}
