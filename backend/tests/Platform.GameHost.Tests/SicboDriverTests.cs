using Games.Sicbo;
using Platform.GameHost.Games.Sicbo;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Sicbo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo's round driver over the real store (docs/THIET-KE-SICBO.md §4.6): it draws and opens a round, closes it at its time,
/// settles it at phase 4 — paying what the bets won — and opens the next once it has ended; it waits while the game's switch
/// is closed; with nobody to take its lease at a stop it ends the round. Real time on short schedules, waits with room.
/// </summary>
public sealed class SicboDriverTests(PostgresFixture fixture)
{
    /// <summary>A round of about four seconds: 0.5 start, 1.5 betting, 0.3 lock, 0.6 result (1 with a bonus), 0.5 finish.</summary>
    private static readonly SicboVariant Short = new(
        SicboVariants.TaiPhuGameId,
        new RoundSchedule(
            start: TimeSpan.FromMilliseconds(500),
            betting: TimeSpan.FromMilliseconds(1_500),
            declaredBetting: TimeSpan.FromMilliseconds(1_500),
            locked: TimeSpan.FromMilliseconds(300),
            declaredLocked: TimeSpan.FromMilliseconds(300),
            reveal: TimeSpan.FromMilliseconds(600),
            revealWithBonus: TimeSpan.FromSeconds(1),
            finish: TimeSpan.FromMilliseconds(500)),
        1_000,
        GateLimits.Measured,
        BonusOdds.Never);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_is_opened_closed_settled_and_followed_by_the_next_and_its_bets_are_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a");

        var round = await RoundAsync(world, r => r.Status == SicboRoundStatus.Open);
        await RoundDriverHarness.ReachedAsync(db, round.Times.Betting);
        // Every even gate is on one side of 4–10 or 11–17 — bet both Tài and Xỉu: one wins unless the dice are a triple.
        var request = SicboWorld.Request(player, 1, (3, 10_000), (4, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);
        Assert.Equal(SicboBetFate.Taken, outcome.Answers[request.RequestId].Fate);

        var settled = await RoundAsync(world, round.Id, r => r.Status == SicboRoundStatus.Settled);
        var expected = 100_000 - 20_000 + (settled.Draw.Dice.IsTriple ? 0 : 20_000);
        Assert.Equal(expected, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.True(settled.SettledAt >= settled.Times.Settles, "settled before phase 4 on the database's clock");

        var next = await RoundAsync(world, r => r.Gn == round.Gn + 1);
        Assert.True(next.Times.Opens >= settled.Times.Ends, "the next round opened before the last one ended");
        Assert.Equal(next.Draw.Md5, Commitment.Md5Of(next.Draw.KeyR, next.Draw.Key));
    }

    [Fact]
    public async Task While_the_switch_is_closed_no_round_opens_and_the_first_after_it_does()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var switches = new GameSwitchStore(db.App);
        var store = new SicboRoundStore(db.App, db.Ledger, TimeProvider.System, SicboVariants.TaiPhuGameId);
        await using var driver = new SicboDriver(
            store, Short, new CryptoRandomSource(), TimeProvider.System, SicboMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a",
            RoundDriverHarness.Fast, switches);
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Null(await store.ReadLatestRoundAsync(Ct));

        Assert.NotNull(await switches.SetAsync(SicboVariants.TaiPhuGameId, open: true, "the tests", null, Ct));
        var world = await SicboWorld.CreateAsync(db, Ct);
        Assert.Equal(1, (await RoundAsync(world, r => true)).Gn);
    }

    [Fact]
    public async Task A_stop_with_nobody_to_take_the_lease_leaves_no_round_live()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a");
        var round = await RoundAsync(world, r => r.Status == SicboRoundStatus.Open);
        await RoundDriverHarness.ReachedAsync(db, round.Times.Betting);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (3, 10_000)));

        using var drainTime = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        drainTime.CancelAfter(TimeSpan.FromSeconds(30));
        await driver.DrainAsync(drainTime.Token);

        var ended = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.NotNull(ended);
        Assert.True(ended.Status is SicboRoundStatus.Settled or SicboRoundStatus.Voided, $"left {ended.Status}");
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        var latest = await world.Store.ReadLatestRoundAsync(Ct);
        Assert.False(latest!.IsLive, $"round #{latest.Gn} left {latest.Status}");
    }

    private static async Task<SicboDriver> StartedAsync(SicboWorld world, string host)
    {
        var driver = new SicboDriver(
            world.Store, Short, new CryptoRandomSource(), TimeProvider.System, SicboMetrics.Unread, new RoundDriverHarness.DriverLog(host), host,
            RoundDriverHarness.Fast, new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task<SicboRoundRecord> RoundAsync(SicboWorld world, Func<SicboRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadLatestRoundAsync(Ct), condition, "the newest round");

    private static async Task<SicboRoundRecord> RoundAsync(SicboWorld world, long roundId, Func<SicboRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition, $"round {roundId}");

    private static async Task<SicboRoundRecord> WaitAsync(Func<Task<SicboRoundRecord?>> read, Func<SicboRoundRecord, bool> condition, string what)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        SicboRoundRecord? last = null;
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
