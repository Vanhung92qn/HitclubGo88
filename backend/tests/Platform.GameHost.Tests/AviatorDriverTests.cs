using Games.Aviator;
using Games.Aviator.Classic;
using Games.Aviator.SunPhung;
using Platform.GameHost.Games.Aviator;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Aviator;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator's round driver over the real store (docs/THIET-KE-AVIATOR.md §8.1, §9), in real time on a short schedule: a round flies and crashes with an automatic rate
/// paid; a host killed at each phase leaves no round hanging, its bets refunded and its cash-outs kept; a lease handed over keeps the flight; a drain with nobody to
/// take it refunds what is open.
/// </summary>
public sealed class AviatorDriverTests(PostgresFixture fixture)
{
    private static readonly AviatorOptions Short = new(
        AviatorWorld.GameId,
        new RoundSchedule(
            betting: TimeSpan.FromMilliseconds(1_500),
            takeOff: TimeSpan.FromMilliseconds(300),
            crashToEnd: TimeSpan.FromMilliseconds(100),
            rest: TimeSpan.FromMilliseconds(100)),
        CrashPoint.DefaultEdgeBp,
        SunPhungRules.Version);

    /// <summary>Classic (2506) on the same short schedule, its rules as the host's options take them.</summary>
    private static readonly AviatorOptions ClassicShort = AviatorOptions.Of(AviatorVersions.ClassicGameId) with { Schedule = Short.Schedule };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_flies_crashes_where_it_was_drawn_pays_its_rate_and_the_next_opens()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", crashRate: 115);

        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 105), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000), Ct)).Refusal);

        var settled = await WaitAsync(world, r => r.Id == round.Id && r.Status == AviatorRoundStatus.Settled);
        Assert.Equal(115, settled.CrashRate);
        Assert.True(settled.SettledAt >= settled.CrashAt);

        // 1.05 paid exactly, by the beat or by the crash, the other lost; the books as they must be.
        Assert.Equal(100_000 - 20_000 + 10_500, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();

        await WaitAsync(world, r => r.Gn == round.Gn + 1);
    }

    /// <summary>🔴 The admin moves the crash down in flight: the driver settles at the new point, not at the one it read when the bird left.</summary>
    [Fact]
    public async Task A_crash_moved_down_in_flight_is_settled_at_the_new_point_on_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", crashRate: 400);

        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        var flying = await WaitAsync(world, round.Id, r => r.IsFlying);
        // Let the driver read the flight: what it keeps from that read is what the test would catch.
        await Task.Delay(300, Ct);

        var moved = await MoveAheadAsync(world, flying, leadMs: 3_000);

        var settled = await WaitForEndAsync(world, round.Id, AviatorRoundStatus.Settled);
        Assert.Equal(moved, settled.CrashRate);
        // Well below the 17 s the old point was still away, on a machine however loaded.
        Assert.InRange((settled.SettledAt!.Value - settled.CrashAt!.Value).TotalMilliseconds, 0, 5_000);
        Assert.True(settled.CrashAt < flying.CrashAt);
        Assert.Equal(100_000 - 10_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>Moved up: the old point passes and nothing happens; the beat pays the automatic rate the old point would never have reached.</summary>
    [Fact]
    public async Task A_crash_moved_up_in_flight_flies_on_past_the_old_point_and_the_beat_pays_what_it_reaches()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", crashRate: 130);

        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 135), Ct)).Refusal);
        var flying = await WaitAsync(world, round.Id, r => r.IsFlying);

        var moved = await MoveAheadAsync(world, flying, leadMs: (SunPhungRules.Curve.MsOf(130) - 300) + 2_000);

        var settled = await WaitForEndAsync(world, round.Id, AviatorRoundStatus.Settled);
        Assert.Equal(moved, settled.CrashRate);
        Assert.True(settled.CrashAt > flying.CrashAt);
        Assert.True(settled.SettledAt >= settled.CrashAt);
        Assert.Equal(100_000 - 10_000 + 13_500, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_host_killed_in_betting_has_its_round_refunded_by_the_next_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", crashRate: 500);
        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);

        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", crashRate: 500);

        await WaitForEndAsync(world, round.Id, AviatorRoundStatus.Voided);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_host_killed_in_the_take_off_has_its_round_refunded_by_the_next_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", crashRate: 500);
        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        await WaitAsync(world, r => r.Id == round.Id && r.Status == AviatorRoundStatus.Closed);

        await KillAsync(killed);
        await using var next = await StartedAsync(world, "host-b", crashRate: 500);

        await WaitForEndAsync(world, round.Id, AviatorRoundStatus.Voided);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_host_killed_in_flight_has_its_open_bets_refunded_and_its_cash_outs_kept()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var cashed = await world.Players.PlayerAsync(100_000, Ct);
        var open = await world.Players.PlayerAsync(100_000, Ct);
        var killed = await StartedAsync(world, "host-a", crashRate: 900);
        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(cashed, 1, 10_000), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(open, 1, 20_000, 8_000), Ct)).Refusal);
        await WaitAsync(world, r => r.Id == round.Id && r.IsFlying);
        var paid = await world.Store.CashOutAsync(cashed.Id, 1, Ct);
        Assert.Equal(AviatorCashOutFate.CashedOut, paid.Fate);

        await KillAsync(killed);

        // With nobody driving, the other host's sockets still cash out until the crash time: the referee is the database.
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.IsFlying);

        await using var next = await StartedAsync(world, "host-b", crashRate: 500);
        await WaitForEndAsync(world, round.Id, AviatorRoundStatus.Voided);

        Assert.Equal(100_000 - 10_000 + paid.Won, await world.BalanceAsync(cashed.Main, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(open.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        await world.AssertBooksBalanceAsync();

        // No round hangs: the game goes on.
        await WaitAsync(world, r => r.Gn == round.Gn + 1);
    }

    [Fact]
    public async Task A_drain_with_a_host_to_take_the_lease_hands_the_flight_over_and_it_lands_as_it_was_drawn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var blue = await StartedAsync(world, "host-blue", crashRate: 150);
        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        await WaitAsync(world, r => r.Id == round.Id && r.IsFlying);
        await using var green = await StartedAsync(world, "host-green", crashRate: 900);

        await blue.DrainAsync(Ct);
        await blue.DisposeAsync();

        var settled = await WaitForEndAsync(world, round.Id, AviatorRoundStatus.Settled);
        Assert.Equal(150, settled.CrashRate);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_drain_with_nobody_to_take_the_lease_refunds_what_is_in_the_air()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var driver = await StartedAsync(world, "host-a", crashRate: 9_000);
        var round = await WaitAsync(world, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
        await WaitAsync(world, r => r.Id == round.Id && r.IsFlying);

        await driver.DrainAsync(Ct);
        await driver.DisposeAsync();

        Assert.Equal(AviatorRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task No_round_opens_while_the_switch_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        await new GameSwitchStore(db.App).SetAsync(AviatorWorld.GameId, open: false, "the tests", "closed", Ct);
        await using var driver = await StartedAsync(world, "host-a", crashRate: 200);

        await Task.Delay(1_000, Ct);

        Assert.Null(await world.Store.ReadLatestRoundAsync(Ct));
    }

    /// <summary>
    /// 🔴 Classic (2506) as its migration brings it, closed, its driver running on the host: it takes and renews its lease, and that is all
    /// it writes — the opening is refused in its own statement, so no round, bet or entry.
    /// </summary>
    [Fact]
    public async Task A_closed_classic_driver_holds_its_lease_and_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, game: AviatorVersions.ClassicGameId, open: false);
        await using var driver = await StartedAsync(world, "host-a", crashRate: 200, ClassicShort);

        await Task.Delay(1_000, Ct);

        Assert.Equal("host-a", await db.ScalarAsync<string>("SELECT holder_host FROM game.lease WHERE game_id = 2506"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.aviator_round WHERE game_id = 2506"));
        Assert.Null(await world.Store.ReadLatestRoundAsync(Ct));
    }

    /// <summary>
    /// 🔴 Both versions driven at once on one database: Classic's round flies on Classic's curve (its options from the one table of versions),
    /// pays its automatic rate and adds nothing to any jackpot; Sun Phung's flies on its own.
    /// </summary>
    [Fact]
    public async Task A_classic_round_flies_on_its_own_curve_beside_sun_phungs()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var sunPhung = await AviatorWorld.CreateAsync(db, Ct);
        var classic = await AviatorWorld.CreateAsync(db, Ct, game: AviatorVersions.ClassicGameId);
        var player = await classic.Players.PlayerAsync(100_000, Ct);
        await using var sunPhungDriver = await StartedAsync(sunPhung, "host-a", crashRate: 130);
        await using var classicDriver = await StartedAsync(classic, "host-a", crashRate: 130, ClassicShort);

        var round = await WaitAsync(classic, r => r.Status == AviatorRoundStatus.Open);
        Assert.Null((await classic.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 105), Ct)).Refusal);

        var settled = await WaitAsync(classic, r => r.Id == round.Id && r.Status == AviatorRoundStatus.Settled);
        Assert.Equal(130, settled.CrashRate);
        Assert.Equal((int)ClassicRules.Curve.MsOf(130), settled.CrashMs);
        Assert.Equal(2506, await db.ScalarAsync<short>($"SELECT game_id FROM game.aviator_round WHERE id = {round.Id}"));
        Assert.Equal(100_000 - 10_000 + 10_500, await classic.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await classic.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop WHERE game_id = 2506"));
        await classic.AssertBooksBalanceAsync();

        var other = await WaitAsync(sunPhung, r => r.Status == AviatorRoundStatus.Settled);
        Assert.Equal((int)SunPhungRules.Curve.MsOf(130), other.CrashMs);
        Assert.NotEqual(other.CrashMs, settled.CrashMs);
    }

    /// <summary>The admin's move, <paramref name="leadMs"/> ahead of the bird on the database's clock; returns the crash it asked for.</summary>
    private static async Task<int> MoveAheadAsync(AviatorWorld world, AviatorRoundRecord flying, long leadMs)
    {
        var flown = await world.Db.ScalarAsync<long>($"SELECT floor(extract(epoch FROM clock_timestamp() - flying_at) * 1000)::bigint FROM game.aviator_round WHERE id = {flying.Id}");
        var rate = SunPhungRules.Curve.AtMs(flown + leadMs);
        var answer = await world.Db.ScalarAsync<string>($"SELECT game.admin_set_aviator_crash(506::smallint, {rate}, {SunPhungRules.Curve.MsOf(rate)}, 'admin:owner', NULL) ->> 'phase'");
        Assert.Equal("flight", answer);
        return rate;
    }

    /// <summary>The host dies: no drain, no hand-over, its lease left to run out.</summary>
    private static async Task KillAsync(AviatorDriver driver)
    {
        await driver.DisposeAsync();
    }

    private static async Task<AviatorDriver> StartedAsync(AviatorWorld world, string host, int crashRate, AviatorOptions? options = null)
    {
        var driver = new AviatorDriver(
            world.Store,
            options ?? Short,
            new CrashSource(crashRate),
            TimeProvider.System,
            AviatorMetrics.Unread,
            new RoundDriverHarness.DriverLog(host),
            host,
            RoundDriverHarness.Fast,
            new GameSwitchStore(world.Db.App));
        await driver.StartAsync(Ct);
        return driver;
    }

    private static async Task<AviatorRoundRecord> WaitForEndAsync(AviatorWorld world, long roundId, AviatorRoundStatus status)
    {
        var ended = await WaitAsync(world, roundId, r => r.Status is AviatorRoundStatus.Settled or AviatorRoundStatus.Voided);
        Assert.Equal(status, ended.Status);
        return ended;
    }

    private static Task<AviatorRoundRecord> WaitAsync(AviatorWorld world, long roundId, Func<AviatorRoundRecord, bool> condition) =>
        WaitOnAsync(() => world.Store.ReadRoundAsync(roundId, Ct), condition);

    private static Task<AviatorRoundRecord> WaitAsync(AviatorWorld world, Func<AviatorRoundRecord, bool> condition) =>
        WaitOnAsync(() => world.Store.ReadLatestRoundAsync(Ct), condition);

    private static async Task<AviatorRoundRecord> WaitOnAsync(Func<Task<AviatorRoundRecord?>> read, Func<AviatorRoundRecord, bool> condition)
    {
        AviatorRoundRecord? last = null;
        for (var look = 0; look < 1_200; look++)
        {
            last = await read();
            if (last is not null && condition(last))
            {
                return last;
            }

            await Task.Delay(25, Ct);
        }

        throw new InvalidOperationException($"The round did not get there: {last}.");
    }

    /// <summary>The crash point a test asks for, every other draw a real one.</summary>
    private sealed class CrashSource(int rate) : IRandomSource
    {
        private readonly CryptoRandomSource _others = new();
        private int _halves;

        public int NextBelow(int exclusiveMax)
        {
            if (exclusiveMax != 1 << 26)
            {
                return _others.NextBelow(exclusiveMax);
            }

            var (below, above) = (-1L, CrashPoint.Draws - 1);
            while (above - below > 1)
            {
                var middle = below + ((above - below) / 2);
                if (CrashPoint.FromDraw(middle, Short.EdgeBp, Short.Version.Curve.Cap) >= rate)
                {
                    above = middle;
                }
                else
                {
                    below = middle;
                }
            }

            return _halves++ % 2 == 0 ? (int)(above >> 26) : (int)(above & ((1L << 26) - 1));
        }
    }
}
