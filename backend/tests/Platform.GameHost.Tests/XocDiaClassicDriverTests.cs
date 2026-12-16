using Games.XocDia;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.XocDia;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.XocDia;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The classic game's round driver over the real store: the family's driver — whose rules Tứ Linh's driver tests prove — over
/// game 9's six tables. Each table's rounds are opened at its stake's minimum and paid to the coin, under game 9's own lease and
/// none of Tứ Linh's; and while game 9's switch is closed, as V027 brought it in, no table opens a round. Real time on short
/// schedules, waits with room.
/// </summary>
public sealed class XocDiaClassicDriverTests(PostgresFixture fixture)
{
    private const int Even = 2;
    private const int Odd = 5;

    /// <summary>About three seconds a round: 0.3 shaking, 1.5 betting, 0.2 locked, 0.5 revealing, 0.4 finish.</summary>
    private static readonly XocDiaSevenGatesOptions Short = XocDiaClassicHosting.Options with
    {
        Schedule = new RoundSchedule(
            shaking: TimeSpan.FromMilliseconds(300),
            betting: TimeSpan.FromMilliseconds(1_500),
            locked: TimeSpan.FromMilliseconds(200),
            revealing: TimeSpan.FromMilliseconds(500),
            finish: TimeSpan.FromMilliseconds(400)),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_table_plays_its_rounds_at_its_stake_under_game_9s_own_lease_and_a_bet_is_paid_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, Short, "host-a");

        // The 5K table: Chẵn and Lẻ, 10,000 each — exactly one of them wins, whatever the coins: 10,000 back as 19,800.
        var round = await RoundAsync(world, 2, r => r.Status == XocDiaRoundStatus.Open && DateTimeOffset.UtcNow >= r.Times.BettingStarts);
        var request = XocDiaWorld.Request(player, (Even, 10_000), (Odd, 10_000));
        var outcome = await world.BetAsync(round.Id, Ct, request);
        Assert.Equal(XocDiaBetFate.Taken, outcome.Answers[request.RequestId].Fate);

        var settled = await RoundAsync(world, round.Id, r => r.Status == XocDiaRoundStatus.Settled);
        Assert.Equal(100_000 - 20_000 + 19_800, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.True(settled.SettledAt >= settled.Times.Settles, "settled before the bowl was opened, on the database's clock");

        for (short table = 0; table < XocDiaWorld.ClassicRooms; table++)
        {
            var second = await RoundAsync(world, table, r => r.Gn >= 2);
            Assert.Equal(XocDiaClassicWire.Stakes[table], second.MinimumStake);
        }

        Assert.Equal("host-a", await db.ScalarAsync<string>("SELECT coalesce(holder_host, '') FROM game.lease WHERE game_id = 9"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 14"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.xocdia_round WHERE game_id <> 9"));
    }

    [Fact]
    public async Task While_game_9s_switch_is_closed_no_table_opens_a_round_and_each_does_once_it_is_opened()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new XocDiaRoundStore(db.App, db.Ledger, TimeProvider.System, XocDiaClassicHosting.Options.GameId, (short)XocDiaClassicHosting.Options.Tables.Count);
        await using var driver = new XocDiaSevenGatesDriver(
            store, Short, new CryptoRandomSource(), TimeProvider.System, XocDiaMetrics.Unread, new RoundDriverHarness.DriverLog("host-a"), "host-a",
            RoundDriverHarness.Fast, new GameSwitchStore(db.App));
        await driver.StartAsync(Ct);

        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        for (short table = 0; table < XocDiaWorld.ClassicRooms; table++)
        {
            Assert.Null(await store.ReadLatestRoundAsync(table, Ct));
        }

        // Opened as an operator opens it.
        var world = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        for (short table = 0; table < XocDiaWorld.ClassicRooms; table++)
        {
            Assert.Equal(1, (await RoundAsync(world, table, _ => true)).Gn);
        }
    }

    [Fact]
    public void A_round_opens_its_bowl_half_a_second_after_the_betting_and_lasts_31_s_tu_linh_keeping_its_own()
    {
        var times = XocDiaClassicHosting.Options.Schedule.TimesFrom(DateTimeOffset.UnixEpoch);
        Assert.Equal(TimeSpan.FromSeconds(3), times.BettingStarts - times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(20), times.Closes - times.BettingStarts);
        // The one 907 goes at the settlement: 0.5 s after the client's bar runs out (owner, 2026-10-17).
        Assert.Equal(TimeSpan.FromMilliseconds(500), times.Settles - times.Closes);
        Assert.Equal(TimeSpan.FromSeconds(31), times.Ends - times.Opens);
        Assert.Same(XocDiaSevenGatesOptions.Rounds, XocDiaClassicHosting.Options.Schedule);
        Assert.Equal(TimeSpan.FromSeconds(33), RoundSchedule.Default.TimesFrom(DateTimeOffset.UnixEpoch).Ends - DateTimeOffset.UnixEpoch);
    }

    [Fact]
    public void The_tables_are_named_and_tagged_by_their_stake_never_as_a_tu_linh_room()
    {
        Assert.Equal(
            ["table 100", "table 1K", "table 5K", "table 10K", "table 50K", "table 100K"],
            XocDiaClassicWire.Stakes.Select(XocDiaSevenGatesTables.Name));
        Assert.Equal(
            ["classic-100", "classic-1k", "classic-5k", "classic-10k", "classic-50k", "classic-100k"],
            XocDiaClassicWire.Stakes.Select(XocDiaSevenGatesTables.Tag));
    }

    private static async Task<XocDiaSevenGatesDriver> StartedAsync(XocDiaWorld world, XocDiaSevenGatesOptions options, string host)
    {
        var driver = new XocDiaSevenGatesDriver(
            world.Store, options, new CryptoRandomSource(), TimeProvider.System, XocDiaMetrics.Unread, new RoundDriverHarness.DriverLog(host), host,
            RoundDriverHarness.Fast, new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task<XocDiaRoundRecord> RoundAsync(XocDiaWorld world, short table, Func<XocDiaRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadLatestRoundAsync(table, Ct), condition, $"the newest round of table {table}");

    private static async Task<XocDiaRoundRecord> RoundAsync(XocDiaWorld world, long roundId, Func<XocDiaRoundRecord, bool> condition) =>
        await WaitAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition, $"round {roundId}");

    private static async Task<XocDiaRoundRecord> WaitAsync(Func<Task<XocDiaRoundRecord?>> read, Func<XocDiaRoundRecord, bool> condition, string what)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        XocDiaRoundRecord? last = null;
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
