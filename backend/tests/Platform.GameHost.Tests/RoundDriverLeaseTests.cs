using Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.GameHost.Tests.RoundDriverHarness;

namespace Platform.GameHost.Tests;

/// <summary>
/// The round driver and its lease when the database, or the process itself, misbehaves (docs/THIET-KE-P5.md §4.8, §6;
/// review P5.6 round 1, D-2): renewals that fail or are refused, across a round's close time. Real PostgreSQL behind a
/// hook that fails or holds chosen calls; real time. (A renewal that hangs, and its budget — D-7 — is
/// <see cref="RoundDriverClockTests"/>, on a clock the test moves.)
/// </summary>
/// <remarks>
/// The owner's rule: a round is voided when NO DRIVER WAS PRESENT at its close; a driver that held the lease closes it,
/// however late; a database that is slow or away means the round stays as it is and goes on when it returns (§6). The
/// driver used to throw its lease away itself once it had not renewed it for the self-fence — without one more try —
/// then took it back under a new epoch, as a newcomer, and voided the round it had been driving.
/// </remarks>
public sealed class RoundDriverLeaseTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Scenario A: the database is unreachable across the round's close time — for longer than the self-fence, then for
    /// longer than the lease's whole lifetime. The same process is still there when it returns and no other host took the
    /// lease: its renewal goes through (an expired lease nobody took is still its holder's), and the round is closed late
    /// and paid — under the SAME lease.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_database_away_across_the_close_time_leaves_the_round_to_be_closed_late_by_the_same_driver(bool longerThanTheLease)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var away = 0;
        var store = new HookedRounds(world.Store)
        {
            Before = (_, _) => Volatile.Read(ref away) == 1 ? throw new TimeoutException("the database is away") : Task.CompletedTask,
        };
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var driver = new RoundDriver(store, Betting(4), new SameFaces(Thirteen), TimeProvider.System, metrics, new DriverLog("host-a"), "host-a", Patient);
        await driver.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 4_000)), Ct);
        var lease = await LeaseOfAsync(driver, TimeSpan.FromSeconds(2));

        // From a second before the close: 3.5 s — past the self-fence (2 s), the lease (6 s) still good when the database
        // returns — or 8 s, past the lease's whole lifetime.
        await Task.Delay(round.ClosesAt - TimeSpan.FromSeconds(1) - DateTimeOffset.UtcNow, Ct);
        Volatile.Write(ref away, 1);
        await Task.Delay(longerThanTheLease ? Patient.Lifetime + TimeSpan.FromSeconds(2) : Patient.SelfFence + TimeSpan.FromMilliseconds(1_500), Ct);
        Volatile.Write(ref away, 0);

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Equal(Thirteen, ended.Dice);
        Assert.True(ended.ClosedAt > round.ClosesAt + TimeSpan.FromSeconds(1), "the round was to be closed late, after the outage");
        // Alone on its side, the bet is refunded by balancing, not by a void.
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
        Assert.Equal(lease.Epoch, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 100"));
        // It said once that it had stopped stepping — and never took, nor lost, a lease meanwhile.
        Assert.Equal(
            (1.0, 1.0, 0.0),
            (recorder.Sum("taixiu.lease", "lapsed"), recorder.Sum("taixiu.lease", "acquired"), recorder.Sum("taixiu.lease", "lost")));
    }

    /// <summary>
    /// The one way a driver gives its lease up: the database refuses the renewal — the row names another holder. It stops
    /// driving and says so; the round goes on under the host that took the lease.
    /// </summary>
    [Fact]
    public async Task A_driver_whose_lease_was_taken_by_another_host_stops_driving_and_the_round_goes_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var first = await StartedAsync(world, "host-a", Betting(6), metrics);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        var held = await LeaseOfAsync(first, TimeSpan.FromSeconds(2));
        await using var second = await StartedAsync(world, "host-b", Betting(6));

        // The lease is made free under the first driver's feet (as a draining holder's offer would): the second takes it.
        Assert.True(await world.Store.OfferLeaseAsync(held, Ct));
        var taken = await LeaseOfAsync(second, TimeSpan.FromSeconds(2));

        Assert.Equal(held.Epoch + 1, taken.Epoch);
        // Until it has SAID so: the driver drops the lease first and counts it after — a wait on the lease alone could end
        // between the two, and find nothing counted yet.
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct))
        {
            timeout.CancelAfter(Fast.Renew * 4);
            while (recorder.Sum("taixiu.lease", "lost") < 1)
            {
                await Task.Delay(20, timeout.Token);
            }
        }

        Assert.Equal(1, recorder.Sum("taixiu.lease", "lost"));
        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Null(first.Lease);
    }

    /// <summary>
    /// Scenario B: the process itself does not run for a while across the close time (a long pause, a frozen container)
    /// and the database is fine. Its two loops wake together; which runs first is the scheduler's choice, and it used to
    /// choose the round's fate: the lease's keeper first, and the lease was dropped untried and the round voided; the
    /// stepper first, and the round was closed late. Both orders now end the same way — closed late, same lease — because
    /// the stepper takes no step until a renewal has succeeded, and the keeper only gives up a lease the database says is gone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_process_that_did_not_run_across_the_close_time_closes_the_round_late_whichever_loop_wakes_first(bool reversed)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var clock = new StallableClock();
        var store = new HookedRounds(world.Store);
        await using var driver = new RoundDriver(store, Betting(3), new SameFaces(Thirteen), clock, TaiXiuMetrics.Unread, new DriverLog("host-a"), "host-a", Patient);
        await driver.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        var lease = await LeaseOfAsync(driver, TimeSpan.FromSeconds(2));

        // Nothing of the process runs from 1.2 s before the close to 1.6 s after it: 2.8 s — past the self-fence (2 s), the
        // lease (6 s) still good on waking.
        await Task.Delay(round.ClosesAt - TimeSpan.FromMilliseconds(1_200) - DateTimeOffset.UtcNow, Ct);
        clock.Stall();
        await Task.Delay(round.ClosesAt + TimeSpan.FromMilliseconds(1_600) - DateTimeOffset.UtcNow, Ct);
        var before = store.Calls.Count;
        var woken = clock.Resume();
        // The driver's two loops, each asleep in its one wait: were it anything else, this test would not be freezing them.
        Assert.Equal(2, woken.Count);
        if (reversed)
        {
            woken.Reverse();
        }

        foreach (var wake in woken)
        {
            wake();
            await Task.Delay(TimeSpan.FromMilliseconds(400), Ct);
        }

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.True(ended.ClosedAt > round.ClosesAt + TimeSpan.FromMilliseconds(1_500), "the round was to be closed late, after the pause");
        Assert.Equal(lease.Epoch, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 100"));
        // Whichever loop woke first, the first thing the driver asked the database was to renew its lease: no step went
        // out on a lease it had not been able to confirm for longer than the self-fence.
        Assert.Equal(StoreCall.RenewLease, store.Calls.Skip(before).First());
    }
}
