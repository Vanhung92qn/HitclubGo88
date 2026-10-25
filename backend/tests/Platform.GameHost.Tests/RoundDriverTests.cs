using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.GameHost.Tests.RoundDriverHarness;

namespace Platform.GameHost.Tests;

/// <summary>
/// The round driver on real PostgreSQL (docs/THIET-KE-P5.md §4.8, V5–V7, V10 on the driver's side): round after round on
/// schedule; the lease changing hands mid-round (a container killed — its driver stops without a word — or a host
/// draining); the recovery rules of the owner's E7; drains with and without a successor. Rounds are short (betting 1–8 s,
/// paying 10 s, the shortest a host starts with) and leases fast; real time, real database clock.
/// </summary>
public sealed class RoundDriverTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_driver_runs_round_after_round_and_each_pays_what_it_stored()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", Betting(30));

        var first = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await BetThenCloseSoonAsync(world, first, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000));
        var second = await RoundAsync(world, r => r is { Sid: 2, Status: RoundStatus.Open }, TimeSpan.FromSeconds(20));

        var settled = await world.Store.ReadRoundAsync(first.Id, Ct);
        Assert.Equal(RoundStatus.Settled, settled!.Status);
        Assert.Equal(Thirteen, settled.Dice);
        // The next round opened the paying time after the close, never earlier — the database holds it to that, to the
        // millisecond (no allowance for a host clock a little off); it settled before that.
        Assert.True(second.OpensAt >= settled.ClosedAt!.Value + settled.Parameters.Paying);
        // Not before the client reveals the dice and the narrators have told the close (§4.3, §4.7: the balance would show
        // the result first): the whole settle delay, on the database's clock.
        Assert.True(settled.SettledAt >= settled.ClosedAt!.Value + RoundDriver.SettleDelay);
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(tai.Main, Ct));
        Assert.Equal(5_000, await world.BalanceAsync(xiu.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(first.Id, Ct));
    }

    /// <summary>V5/E7: a driver killed while bets are still taken; the next takes the lease before the close and goes on.</summary>
    [Fact]
    public async Task A_round_still_taking_bets_when_its_driver_dies_goes_on_under_the_next()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var killed = await StartedAsync(world, "host-a", Betting(8));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await killed.DisposeAsync();

        await using var next = await StartedAsync(world, "host-b", Betting(8));

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Equal(round.Id, ended.Id);
        Assert.Equal("host-b", (await LeaseHostAsync(db))!);
    }

    /// <summary>V5/E7: no driver was there when betting had to close — the round is refunded whole, never played late.</summary>
    [Fact]
    public async Task A_round_whose_close_was_missed_with_no_driver_is_refunded_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var killed = await StartedAsync(world, "host-a", Betting(3));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 4_000)), Ct);
        await killed.DisposeAsync();
        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        // Past the close, and past the dead driver's lease: nobody was there when betting closed.
        var closed = round.ClosesAt - DateTimeOffset.UtcNow;
        await Task.Delay((closed > TimeSpan.Zero ? closed : TimeSpan.Zero) + Fast.Lifetime, Ct);

        await using var next = await StartedAsync(world, "host-b", Betting(3));

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Voided, ended.Status);
        Assert.Null(ended.Dice);
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>
    /// The same missed close, and the database answers the new driver's first read with an error (review P5.6 round 1,
    /// D-3) — a host coming back from an incident is where a transient error is likeliest. "Nobody was there at the close"
    /// is a fact about the round and the lease, read from the database at every turn: one failed turn does not turn it
    /// into "close it late". Decided once, in memory, right after taking the lease, it was lost with that turn — the next
    /// one rolled dice 16 s after betting closed and paid the round.
    /// </summary>
    [Fact]
    public async Task A_missed_close_is_refunded_even_when_the_new_drivers_first_turn_fails()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var killed = await StartedAsync(world, "host-a", Betting(3));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 4_000)), Ct);
        await killed.DisposeAsync();
        var closed = round.ClosesAt - DateTimeOffset.UtcNow;
        await Task.Delay((closed > TimeSpan.Zero ? closed : TimeSpan.Zero) + Fast.Lifetime, Ct);
        var failing = 1;
        var settling = new HookedRounds(world.Store)
        {
            Before = (call, _) => call == StoreCall.ReadLatestRound && Interlocked.Exchange(ref failing, 0) == 1
                ? throw new TimeoutException("the database is still settling after the incident")
                : Task.CompletedTask,
        };

        await using var next = new RoundDriver(settling, Betting(3), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-b"), "host-b", Fast);
        await next.StartAsync(Ct);

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(0, failing);
        Assert.Equal(RoundStatus.Voided, ended.Status);
        Assert.Null(ended.Dice);
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>V5/E7: the dice were drawn (the result told to players) — the next driver settles it, whatever happened.</summary>
    [Fact]
    public async Task A_closed_round_found_by_the_next_driver_is_settled_never_voided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var killed = await StartedAsync(world, "host-a", Betting(30));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await BetThenCloseSoonAsync(world, round, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000));
        await RoundAsync(world, round.Id, r => r.Status == RoundStatus.Closed, TimeSpan.FromSeconds(10));
        await killed.DisposeAsync();

        await using var next = await StartedAsync(world, "host-b", Betting(30));

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(tai.Main, Ct));
    }

    /// <summary>The driver's numbers (§4.13): the lease it took, and each transition it made, by kind.</summary>
    [Fact]
    public async Task The_driver_counts_the_lease_it_takes_and_each_transition_it_makes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var driver = await StartedAsync(world, "host-a", Betting(3), metrics);

        await RoundAsync(world, r => r is { Sid: 2, Status: RoundStatus.Open }, TimeSpan.FromSeconds(20));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (recorder.Sum("taixiu.round.transitions", "open") < 2)
        {
            await Task.Delay(20, timeout.Token);
        }

        Assert.Equal(1, recorder.Sum("taixiu.lease", "acquired"));
        Assert.Equal((2.0, 1.0, 1.0), (recorder.Sum("taixiu.round.transitions", "open"), recorder.Sum("taixiu.round.transitions", "close"), recorder.Sum("taixiu.round.transitions", "settle")));
        Assert.Equal(0, recorder.Sum("taixiu.round.transitions", "void"));
    }

    [Fact]
    public async Task A_restarted_container_takes_its_lease_back_at_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var killed = await StartedAsync(world, "host-a", Betting(30));
        await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        var before = killed.Lease!;
        await killed.DisposeAsync();

        await using var restarted = await StartedAsync(world, "host-a", Betting(30));
        var taken = await LeaseOfAsync(restarted, Fast.Lifetime / 2);

        // Well inside the old lease's lifetime, and under a new epoch: whatever the dead process meant to do is refused.
        Assert.Equal(before.Epoch + 1, taken.Epoch);
    }

    /// <summary>V10, on the driver's side: two hosts asking at once — one drives, one live round.</summary>
    [Fact]
    public async Task Two_drivers_never_drive_together()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        await using var a = await StartedAsync(world, "host-a", Betting(30));
        await using var b = await StartedAsync(world, "host-b", Betting(30));
        await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        for (var i = 0; i < 10; i++)
        {
            Assert.True(a.Lease is null || b.Lease is null, "two drivers hold the lease at once");
            await Task.Delay(Fast.Renew, Ct);
        }

        Assert.Equal(1, await db.ScalarAsync<long>("SELECT count(*) FROM game.round"));
    }

    /// <summary>V6: a deploy — the draining host hands the round over mid-betting, and it is played out, not voided.</summary>
    [Fact]
    public async Task A_draining_driver_hands_the_round_over_and_it_goes_on()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var old = await StartedAsync(world, "host-blue", Betting(12));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await using var next = await StartedAsync(world, "host-green", Betting(12));

        await old.DrainAsync(Ct);
        await old.DisposeAsync();

        Assert.NotNull(await LeaseOfAsync(next, TimeSpan.FromSeconds(2)));
        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
    }

    /// <summary>V6: inside the last seconds of betting the round is closed first, then handed over; the next only settles it.</summary>
    [Fact]
    public async Task A_drain_in_the_last_seconds_of_betting_closes_the_round_before_handing_it_over()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var old = await StartedAsync(world, "host-blue", Betting(3));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await using var next = await StartedAsync(world, "host-green", Betting(3));

        await old.DrainAsync(Ct);
        await old.DisposeAsync();

        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(30));
        Assert.Equal(RoundStatus.Settled, ended.Status);
    }

    /// <summary>V7: the game stops for good — the open round is refunded before the driver's drain returns.</summary>
    [Fact]
    public async Task A_draining_driver_with_nobody_to_take_over_refunds_the_open_round_before_it_returns()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var only = await StartedAsync(world, "host-a", Betting(30));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Xiu, 3_000)), Ct);

        await only.DrainAsync(Ct);
        await only.DisposeAsync();

        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.round WHERE status IN (1, 2, 5)"));
    }

    /// <summary>V7: a closed round is settled — never refunded — before the drain of a game that stops returns.</summary>
    [Fact]
    public async Task A_draining_driver_with_nobody_to_take_over_settles_a_closed_round_before_it_returns()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var only = await StartedAsync(world, "host-a", Betting(1));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await RoundAsync(world, round.Id, r => r.Status == RoundStatus.Closed, TimeSpan.FromSeconds(10));

        await only.DrainAsync(Ct);
        await only.DisposeAsync();

        Assert.Equal(RoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// A step slower than the lease's lifetime (a database in distress) still lands: the lease is kept alive on its own
    /// clock. Renewed only between steps, it lapsed under the slow settlement, the fence refused it, the driver took the
    /// lease again and repeated the slow step — the game stood still for as long as the database was slow.
    /// </summary>
    [Fact]
    public async Task A_step_slower_than_the_lease_still_lands_because_the_lease_is_kept_alive_meanwhile()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var slow = new HookedRounds(world.Store)
        {
            Before = (call, token) => call == StoreCall.Settle ? Task.Delay(Fast.Lifetime + TimeSpan.FromSeconds(1), token) : Task.CompletedTask,
        };
        await using var driver = new RoundDriver(slow, Betting(1), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-slow"), "host-slow", Fast);
        await driver.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        var ended = await RoundAsync(world, round.Id, r => r.Status == RoundStatus.Settled, TimeSpan.FromSeconds(30));

        Assert.Equal(round.Id, ended.Id);
    }

    /// <summary>
    /// V12 on the evidence of the first run of the REAL client on staging (2026-10-10): the client reveals the dice 6 s
    /// of animation after it RECEIVES the result — 6.2 to 6.9 s after the close, measured on two pages — and a settlement
    /// 6.5 s after the close pushed the new balance to the lobby 0.7 s BEFORE the slower page's reveal. The settlement
    /// waits 9 s. The number is written out here, not taken from the driver: a margin cut back shows. Both times are the
    /// database's own (closed_at and settled_at are its clock_timestamp()), and the bets make it a settlement that moves
    /// money — the one that pushes a balance.
    /// </summary>
    /// <remarks>
    /// Not before: that is what gives a result away. That it is not LATER either used to be asserted here as "within two
    /// seconds", in real time, on a machine running the whole suite (review P5.6 round 2, M2-7); it is now two equalities
    /// elsewhere — the driver asks at the instant the nine seconds are over
    /// (RoundDriverClockTests.A_closed_round_is_asked_to_settle_at_the_instant_it_is_due...), and the database, asked
    /// then, settles (TaiXiuRoundStoreTests.A_closed_round_is_settled_as_soon_as_the_delay_it_is_asked_with_has_passed).
    /// </remarks>
    [Fact]
    public async Task A_round_is_settled_nine_seconds_after_its_close_on_the_databases_clock_not_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        await using var driver = await StartedAsync(world, "host-a", Betting(30));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await BetThenCloseSoonAsync(world, round, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000));

        var settled = await RoundAsync(world, round.Id, r => r.Status == RoundStatus.Settled, TimeSpan.FromSeconds(25));

        var after = settled.SettledAt!.Value - settled.ClosedAt!.Value;
        var reveal = TimeSpan.FromSeconds(9);
        Assert.True(after >= reveal, $"settled {after} after the close: before the {reveal} that keep the balance behind every client's reveal");
        // Paid: the stake back and the stake won, less the 2% rake on it.
        Assert.Equal(14_900, await world.BalanceAsync(tai.Main, Ct));
    }

    /// <summary>
    /// The schedule is the DATABASE's (review P5.6 round 1, D-5 / M-7): a host whose clock runs a second ahead asks for
    /// each step a second early, and is told "not yet" — it does not settle before the client has revealed the dice, nor
    /// open the next round inside the last one's paying time. Timed on the host's clock alone, the settlement landed a
    /// second early (5.5 s after the close, when the delay was 6.5 s) and the lobby balance moved while the dice were
    /// still shaking.
    /// </summary>
    [Fact]
    public async Task A_host_whose_clock_runs_ahead_settles_and_opens_no_earlier_than_the_databases_clock_allows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var ahead = new SkewedClock(TimeSpan.FromSeconds(1));
        await using var driver = new RoundDriver(world.Store, Betting(1), new SameFaces(Thirteen), ahead, TaiXiuMetrics.Unread, new DriverLog("host-ahead"), "host-ahead", Fast);
        await driver.StartAsync(Ct);

        var first = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        var second = await RoundAsync(world, r => r is { Sid: 2, Status: RoundStatus.Open }, TimeSpan.FromSeconds(20));

        var settled = await world.Store.ReadRoundAsync(first.Id, Ct);
        Assert.Equal(RoundStatus.Settled, settled!.Status);
        Assert.True(
            settled.SettledAt >= settled.ClosedAt!.Value + RoundDriver.SettleDelay,
            $"settled {settled.SettledAt - settled.ClosedAt} after the close, before the {RoundDriver.SettleDelay} the client needs");
        Assert.True(
            second.OpensAt >= settled.ClosedAt.Value + settled.Parameters.Paying,
            $"the next round opened {second.OpensAt - settled.ClosedAt} after the close, inside the paying time of {settled.Parameters.Paying}");
    }
}
