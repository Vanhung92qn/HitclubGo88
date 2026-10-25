using Games.TaiXiu;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.GameHost.Tests.RoundDriverHarness;

namespace Platform.GameHost.Tests;

/// <summary>
/// The round driver's drain when the database misbehaves in the middle of it (docs/THIET-KE-P5.md §4.8 "Xả"; review P5.6
/// round 1, D-1): a deploy must not void a round, and a game that stops must not leave one live, because ONE query of
/// the drain failed. Real PostgreSQL behind a hook that fails chosen calls; real time.
/// </summary>
/// <remarks>
/// The drain used to stop both of the driver's loops first and then run its statements once, with no retry: any failure
/// left the lease neither offered nor renewed, and the round to whatever became of the lease.
/// </remarks>
public sealed class RoundDriverDrainTests(PostgresFixture fixture)
{
    /// <summary>
    /// Production's lifetime (10 s) with fast polls: a drain 8 s before a round's close is outside the 5 s it never hands
    /// over in, and inside what is left of the lease — where a lease left to lapse ends AFTER the close.
    /// </summary>
    private static readonly LeaseTiming LongLease = new(
        Lifetime: TimeSpan.FromSeconds(10), Renew: TimeSpan.FromMilliseconds(500), Acquire: TimeSpan.FromMilliseconds(200), SelfFence: TimeSpan.FromSeconds(6));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A deploy: blue drains with green healthy and asking, and the drain's first read fails once. The read is asked
    /// again, the lease offered, green takes it within a poll or two and plays the round out. Aborted at that read, the
    /// drain left the lease un-offered and un-renewed: green got it only when it lapsed — after the close — and, having
    /// not been there, refunded a round that a deploy must never void.
    /// </summary>
    [Fact]
    public async Task A_drain_whose_first_read_fails_still_hands_the_round_over_and_it_is_played()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var failing = 0;
        var faulty = FailingOnce(world, StoreCall.ReadLatestRound, () => Volatile.Read(ref failing) == 1 && Interlocked.Exchange(ref failing, 0) == 1);
        await using var blue = new RoundDriver(faulty, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-blue"), "host-blue", LongLease);
        await blue.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await using var green = new RoundDriver(world.Store, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-green"), "host-green", LongLease);
        await green.StartAsync(Ct);

        await Task.Delay(round.ClosesAt - TimeSpan.FromSeconds(8) - DateTimeOffset.UtcNow, Ct);
        Volatile.Write(ref failing, 1);
        var fault = await Record.ExceptionAsync(() => blue.DrainAsync(Ct));
        var handedOverAt = DateTimeOffset.UtcNow;
        var holder = await db.ScalarAsync<string>("SELECT holder_host FROM game.lease WHERE game_id = 100");

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(40));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Null(fault);
        Assert.Equal(0, failing);
        // Handed over when the drain returned — a failed read and a retry later, not a lease's lifetime later.
        Assert.Equal("host-green", holder);
        Assert.True(handedOverAt < round.ClosesAt - TimeSpan.FromSeconds(4), $"handed over {round.ClosesAt - handedOverAt} before the close");
    }

    /// <summary>
    /// The hand-over of a deploy on PRODUCTION's timings, not the tests' faster ones: the new colour asks for the lease
    /// once a second (<see cref="LeaseTiming.Production"/>), and the old one waits <see cref="RoundDriver.HandOverWait"/>
    /// (3 s) for it before it ends the round itself — which would be a round voided by a deploy. Drained at the worst
    /// moment, right after green asked and was refused, so that the whole second to its next ask is waited: the lease is
    /// green's a little over a second later (measured 1.0–1.1 s on 2026-10-10), with two more asks to spare inside the
    /// wait, and the round is played out.
    /// </summary>
    [Fact]
    public async Task A_hand_over_on_production_timings_is_taken_within_the_wait_and_the_round_is_played()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var log = new DriverLog("host-blue");
        await using var blue = new RoundDriver(world.Store, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-blue", LeaseTiming.Production);
        await blue.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        TaskCompletionSource? asked = null;
        var asking = new HookedRounds(world.Store)
        {
            Before = (call, _) =>
            {
                if (call == StoreCall.TryAcquireLease)
                {
                    Volatile.Read(ref asked)?.TrySetResult();
                }

                return Task.CompletedTask;
            },
        };
        await using var green = new RoundDriver(asking, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-green"), "host-green", LeaseTiming.Production);
        await green.StartAsync(Ct);

        // Outside the last 5 s of betting, in which a drain closes the round itself before it hands over.
        await Task.Delay(round.ClosesAt - TimeSpan.FromSeconds(9) - DateTimeOffset.UtcNow, Ct);
        var justAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref asked, justAsked);
        await justAsked.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        // That ask is answered ("held by another") before the offer below: green's next one is a second away.
        await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        var draining = System.Diagnostics.Stopwatch.StartNew();
        await blue.DrainAsync(Ct);
        var drained = draining.Elapsed;
        var holder = await db.ScalarAsync<string>("SELECT holder_host FROM game.lease WHERE game_id = 100");

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(40));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Equal("host-green", holder);
        Assert.True(drained < RoundDriver.HandOverWait, $"the hand-over took {drained} of the {RoundDriver.HandOverWait} the old colour waits");
        Assert.Contains(log.Records, l => l.Message.Contains("lease epoch 1 handed over to another host", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Records, l => l.Message.Contains("nobody took", StringComparison.Ordinal));
    }

    /// <summary>
    /// A deploy that meets an outage across a close (review P5.6 round 2, D2-2), on PostgreSQL with the new colour
    /// running: blue is told to stop seven seconds before the close and may hand the round over — and from its offer on
    /// the database answers neither colour, until a second after the close time (eight seconds: shorter than the lease).
    /// Blue was there at the close and its lease is good: it closes the round, late, and the round is paid — whoever
    /// settles it. The offer used to be asked again, alone, until it went through, a second after the close, with the
    /// round still open: the round was refunded, by green as "nobody was there" or by blue as "nobody took it".
    /// </summary>
    /// <remarks>
    /// Every wait here is a least time (until an instant has passed), and what is asserted is how the round ENDED — not
    /// which colour settled it, which is green's quickness against the three seconds blue waits for it.
    /// <para>
    /// The outage begins BEFORE blue's first offer reaches the database (the hook fails the call ahead of the store):
    /// across the close the lease is held and NOT on offer, and green is refused for that — not by the bar on an offered
    /// lease (the store's NoCloseOverdue), which this test would pass without (review P5.6 round 3, D3-7). The offer
    /// that IS on the row when the close time passes is played, with a driver, by
    /// <see cref="RoundDriverDrainDecisionTests.An_offer_on_the_row_across_the_close_bars_the_successor_until_the_old_colour_has_closed_the_round"/>,
    /// and in the database by the store's own tests of that bar.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task A_deploy_that_meets_an_outage_across_the_close_ends_with_the_round_closed_late_and_paid_not_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var away = 0;
        var over = 0;
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Unless(bool begins)
        {
            // The outage begins under blue's first offer, once; it ends when the test says so.
            if (begins && Volatile.Read(ref over) == 0 && Interlocked.Exchange(ref away, 1) == 0)
            {
                began.TrySetResult();
            }

            return Volatile.Read(ref away) == 1 ? throw new TimeoutException("the database is away") : Task.CompletedTask;
        }

        var log = new DriverLog("host-blue");
        var blueStore = new HookedRounds(world.Store) { Before = (call, _) => Unless(begins: call == StoreCall.OfferLease) };
        var greenStore = new HookedRounds(world.Store) { Before = (_, _) => Unless(begins: false) };
        await using var blue = new RoundDriver(blueStore, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-blue", LongLease);
        await blue.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000)), Ct);
        await using var green = new RoundDriver(greenStore, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-green"), "host-green", LongLease);
        await green.StartAsync(Ct);

        await Task.Delay(round.ClosesAt - TimeSpan.FromSeconds(7) - DateTimeOffset.UtcNow, Ct);
        var draining = blue.DrainAsync(Ct);
        await began.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var back = round.ClosesAt + TimeSpan.FromSeconds(1) - DateTimeOffset.UtcNow;
        await Task.Delay(back > TimeSpan.Zero ? back : TimeSpan.Zero, Ct);
        Volatile.Write(ref over, 1);
        Volatile.Write(ref away, 0);
        await draining;

        var ended = await RoundAsync(world, round.Id, r => r.Status is RoundStatus.Settled or RoundStatus.Voided, TimeSpan.FromSeconds(40));
        Assert.Equal(RoundStatus.Settled, ended.Status);
        Assert.Equal(Thirteen, ended.Dice);
        Assert.True(ended.ClosedAt >= round.ClosesAt + TimeSpan.FromSeconds(1), $"closed {ended.ClosedAt - round.ClosesAt} after its close time: the round was to be closed late, after the outage");
        // Paid, not refunded: the stake back and the stake won, less the 2% rake on it.
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(tai.Main, Ct));
        Assert.DoesNotContain(log.Records, l => l.Level >= LogLevel.Error || l.Message.Contains("could not be closed", StringComparison.Ordinal));
    }

    /// <summary>
    /// The game stops for good, and one of the renewals that watch for a successor fails. That says nothing about a
    /// successor: the watch goes on, nobody takes the lease, and the open round is refunded before the drain returns
    /// (V7). Aborted there, the drain skipped the refund and left the round open with the host gone.
    /// </summary>
    [Fact]
    public async Task A_drain_with_nobody_to_take_over_still_refunds_the_round_when_a_renewal_fails_meanwhile()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var offered = 0;
        var failing = 1;
        var faulty = new HookedRounds(world.Store);
        faulty.Before = (call, _) =>
        {
            // The first renewal after the offer went through.
            if (call == StoreCall.RenewLease && Volatile.Read(ref offered) == 1 && Interlocked.Exchange(ref failing, 0) == 1)
            {
                throw new TimeoutException("one query that failed");
            }

            if (call == StoreCall.OfferLease)
            {
                Volatile.Write(ref offered, 1);
            }

            return Task.CompletedTask;
        };
        await using var only = new RoundDriver(faulty, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-a"), "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Xiu, 3_000)), Ct);

        var fault = await Record.ExceptionAsync(() => only.DrainAsync(Ct));

        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Null(fault);
        Assert.Equal(0, failing);
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
        Assert.Equal(0, await db.ScalarAsync<long>("SELECT count(*) FROM game.round WHERE status IN (1, 2, 5)"));
    }

    /// <summary>
    /// A drain inside the last seconds of betting closes the round itself, at its close time — and the close fails once.
    /// It is asked again: the round is closed, and, with nobody to take over, settled before the drain returns. Aborted
    /// there, the drain left the round open past its close, for whoever came next to refund.
    /// </summary>
    [Fact]
    public async Task A_drain_in_the_last_seconds_of_betting_still_closes_the_round_when_the_close_fails_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var failing = 1;
        var faulty = FailingOnce(world, StoreCall.Close, () => Interlocked.Exchange(ref failing, 0) == 1);
        await using var only = new RoundDriver(faulty, Betting(3), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-a"), "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        var fault = await Record.ExceptionAsync(() => only.DrainAsync(Ct));

        var ended = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(RoundStatus.Settled, ended!.Status);
        Assert.Null(fault);
        Assert.Equal(0, failing);
        Assert.Equal(Thirteen, ended.Dice);
    }

    /// <summary>
    /// The lease is kept alive THROUGH the drain: a drain that waits for a round's close for longer than the lease lasts
    /// (4.8 s for a 4 s lease) still holds it when the time comes, closes the round and settles it. With the keeper
    /// stopped at the start of the drain, the drain lived on what was left of the lease: it lapsed during the wait, every
    /// statement after it was refused, and the round stayed open with the host gone.
    /// </summary>
    [Fact]
    public async Task A_drain_that_waits_for_the_close_longer_than_its_lease_lasts_still_holds_the_lease_and_closes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        await using var only = await StartedAsync(world, "host-a", Betting(8));
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        var lease = await LeaseOfAsync(only, TimeSpan.FromSeconds(2));
        await Task.Delay(round.ClosesAt - TimeSpan.FromMilliseconds(4_800) - DateTimeOffset.UtcNow, Ct);

        await only.DrainAsync(Ct);

        var ended = await world.Store.ReadRoundAsync(round.Id, Ct);
        Assert.Equal(RoundStatus.Settled, ended!.Status);
        Assert.Equal(lease.Epoch, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 100"));
    }

    /// <summary>
    /// The settlement of a game that stops answers "outcome not known" — its COMMIT was sent and nothing came back. It is a
    /// money step with its own key: sent again, it is applied once, and the drain returns with the round settled.
    /// </summary>
    [Fact]
    public async Task A_drain_whose_settlement_has_no_known_outcome_sends_it_again_and_the_round_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var unknown = 1;
        var faulty = new HookedRounds(world.Store)
        {
            Before = (call, _) => call == StoreCall.Settle && Interlocked.Exchange(ref unknown, 0) == 1
                ? throw new LedgerOutcomeUnknownException(IdempotencyKey.From("tx:settle:unknown"), new TimeoutException("no answer to COMMIT"))
                : Task.CompletedTask,
        };
        await using var only = new RoundDriver(faulty, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-a"), "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await BetThenCloseSoonAsync(world, round, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000));
        await RoundAsync(world, round.Id, r => r.Status == RoundStatus.Closed, TimeSpan.FromSeconds(10));

        var fault = await Record.ExceptionAsync(() => only.DrainAsync(Ct));

        Assert.Equal(RoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Null(fault);
        Assert.Equal(0, unknown);
        Assert.Equal(10_000 - 5_000 + 9_900, await world.BalanceAsync(tai.Main, Ct));
        Assert.Equal(1, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE kind = {(short)TransactionKind.Settle}"));
    }

    /// <summary>
    /// The game stops while the lease has LAPSED and nobody took it — its renewals were failing. An expired lease cannot be
    /// offered, and it lets no transition through; it is still this driver's: one renewal makes it good again, and the
    /// round is refunded before the drain returns. Without that renewal the drain "ended the round" with a lease the
    /// database refused, statement after statement, and left it open.
    /// </summary>
    /// <remarks>
    /// Renewals get through again from the moment the host is told to stop. (They used to be let through at the drain's
    /// OFFER: the drain no longer offers a lease it has not first been answered is its own — review P5.6 round 2 — so
    /// that would wait for ever. Here the keeper may be the one whose renewal lands first; that the DRAIN renews before
    /// it offers is RoundDriverDrainDecisionTests', with no keeper.)
    /// </remarks>
    [Fact]
    public async Task A_drain_whose_lease_had_lapsed_untaken_renews_it_and_still_ends_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var bettor = await world.PlayerAsync(10_000, Ct);
        var renewing = 1;
        var faulty = new HookedRounds(world.Store)
        {
            Before = (call, _) => call == StoreCall.RenewLease && Volatile.Read(ref renewing) == 0
                ? throw new TimeoutException("renewals do not get through")
                : Task.CompletedTask,
        };
        await using var only = new RoundDriver(faulty, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, new DriverLog("host-a"), "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(bettor, Side.Tai, 4_000)), Ct);
        var lease = await LeaseOfAsync(only, TimeSpan.FromSeconds(2));
        Volatile.Write(ref renewing, 0);
        await Task.Delay(Fast.Lifetime + TimeSpan.FromSeconds(1), Ct);
        Assert.True(await db.ScalarAsync<bool>("SELECT expires_at < clock_timestamp() FROM game.lease WHERE game_id = 100"), "the lease was to have lapsed");

        Volatile.Write(ref renewing, 1);
        await only.DrainAsync(Ct);

        Assert.Equal(RoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(10_000, await world.BalanceAsync(bettor.Main, Ct));
        Assert.Equal(lease.Epoch, await db.ScalarAsync<long>("SELECT epoch FROM game.lease WHERE game_id = 100"));
    }

    // ---- What a drain says at its end (review P5.6 round 1, D-6) ----
    //
    // These lines are what an operator reads after a deploy, or a stop, that did not go as planned. Each drain of a host
    // that was driving ends with ONE line that says how the round was left — an Error when it is still live with nobody
    // driving it — and never says "nobody took the lease" of a lease somebody took.

    /// <summary>A deploy: the lease was offered and taken. One line says so; the last says what the round was when it left.</summary>
    [Fact]
    public async Task A_drain_that_handed_its_round_over_says_so_and_how_the_round_was_left()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var log = new DriverLog("host-drained");
        await using var blue = new RoundDriver(world.Store, Betting(12), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-blue", Fast);
        await blue.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await using var green = await StartedAsync(world, "host-green", Betting(12));

        await blue.DrainAsync(Ct);

        var lines = log.Records;
        Assert.Single(lines, l => l.Level == LogLevel.Information && l.Message.Contains("handed over to another host", StringComparison.Ordinal));
        // The ONE line of the drain's end — not "the driver's last line": whichever of its two loops learns first that the
        // lease is gone drops it and says so after, and when that is the keeper its line can follow this one.
        var done = Assert.Single(lines, l => l.Message.Contains("drain done", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, done.Level);
        Assert.Contains($"drain done: lease epoch 1 is another host's now; round #{round.Sid} was Open", done.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, l => l.Level >= LogLevel.Error || l.Message.Contains("nobody took", StringComparison.Ordinal));
    }

    /// <summary>A stop for good: nobody took the lease, the round was refunded. The last line says no round is left live.</summary>
    [Fact]
    public async Task A_drain_with_nobody_to_take_over_ends_by_saying_how_it_left_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var log = new DriverLog("host-drained");
        await using var only = new RoundDriver(world.Store, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        await only.DrainAsync(Ct);

        var lines = log.Records;
        Assert.Single(lines, l => l.Level == LogLevel.Warning && l.Message.Contains("nobody took lease epoch 1", StringComparison.Ordinal));
        var last = lines[^1];
        Assert.Equal(LogLevel.Information, last.Level);
        Assert.Contains($"drain done: round #{round.Sid} is Voided; no round is left live", last.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, l => l.Level >= LogLevel.Error);
    }

    /// <summary>
    /// The lease was taken from under the driver before its drain could offer it (it had lapsed while the database was
    /// away, and another host took it). The drain does not say "nobody took it" and "ending the round" — it ends nothing,
    /// every statement of it would be refused: it says the lease was taken, and that the round is the new holder's.
    /// </summary>
    [Fact]
    public async Task A_drain_whose_lease_was_taken_without_an_offer_says_it_was_taken_not_that_nobody_took_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var log = new DriverLog("host-drained");
        await using var first = new RoundDriver(world.Store, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-a", Fast);
        await first.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        var held = await LeaseOfAsync(first, TimeSpan.FromSeconds(2));
        // Another host takes the lease (the test makes it free as an expiry would, and takes it as host-b).
        Assert.True(await world.Store.OfferLeaseAsync(held, Ct));
        await world.LeaseAsync("host-b", Ct);

        await first.DrainAsync(Ct);

        var lines = log.Records;
        Assert.Single(lines, l => l.Level == LogLevel.Warning && l.Message.Contains("lease epoch 1 was taken by another host", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Message.Contains("nobody took", StringComparison.Ordinal) || l.Message.Contains("handed over", StringComparison.Ordinal));
        // The one line of the drain's end; the keeper's "was taken", when it is the keeper that says it, can follow it.
        var done = Assert.Single(lines, l => l.Message.Contains("drain done", StringComparison.Ordinal));
        Assert.Contains($"drain done: lease epoch 1 is another host's now; round #{round.Sid} was Open", done.Message, StringComparison.Ordinal);
        Assert.Equal(RoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// A drain that could not end its round says so as an ERROR: here the settlement meets the escrow brake (an outcome
    /// rewritten behind its back), the drain fails with it — and its last line names the round still closed, the winners
    /// unpaid, with the host about to exit. Silent before: only successes were logged.
    /// </summary>
    [Fact]
    public async Task A_drain_that_leaves_its_round_live_says_so_as_an_error()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var tai = await world.PlayerAsync(10_000, Ct);
        var xiu = await world.PlayerAsync(10_000, Ct);
        var log = new DriverLog("host-drained");
        await using var only = new RoundDriver(world.Store, Betting(30), new SameFaces(Thirteen), TimeProvider.System, TaiXiuMetrics.Unread, log, "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });
        await BetThenCloseSoonAsync(world, round, TaiXiuWorld.Bet(tai, Side.Tai, 5_000), TaiXiuWorld.Bet(xiu, Side.Xiu, 5_000));
        await RoundAsync(world, round.Id, r => r.Status == RoundStatus.Closed, TimeSpan.FromSeconds(10));
        await RewriteAsOwnerAsync(db, $"UPDATE game.round_player SET payout = payout + 1 WHERE round_id = {round.Id} AND player_id = {tai.Id}");

        await Assert.ThrowsAsync<EscrowMismatchException>(() => only.DrainAsync(Ct));

        var last = log.Records[^1];
        Assert.Equal(LogLevel.Error, last.Level);
        Assert.Contains($"drain done with round #{round.Sid} still Closed", last.Message, StringComparison.Ordinal);
        Assert.Equal(RoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The drain's own close of a round in its last seconds is refused for the whole of the guard — the database does not
    /// find the round due: this host's clock runs twelve seconds ahead of it. The drain gives that up and says it did,
    /// instead of going on in silence with a round open past its close (by its own clock); nobody takes the lease, and
    /// the round — four seconds short of its close on the database's clock — is refunded.
    /// </summary>
    /// <remarks>
    /// The refusals are the database's own, of a host whose clock is ahead. They used to be made by a hook that refused
    /// every close of a round the database DID hold due — a state in which, since the freeze of a stop carries its own
    /// condition (review P5.6 round 3, D3-2), nothing applies and a drain rightly asks until its time is up.
    /// </remarks>
    [Fact]
    public async Task A_drain_that_gave_up_closing_a_round_in_its_last_seconds_says_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var log = new DriverLog("host-drained");
        var ahead = new SkewedClock(TimeSpan.FromSeconds(12));
        await using var only = new RoundDriver(world.Store, Betting(14), new SameFaces(Thirteen), ahead, TaiXiuMetrics.Unread, log, "host-a", Fast);
        await only.StartAsync(Ct);
        var round = await RoundAsync(world, r => r is { Sid: 1, Status: RoundStatus.Open });

        await only.DrainAsync(Ct);

        var lines = log.Records;
        Assert.Single(lines, l => l.Level == LogLevel.Warning && l.Message.Contains($"round #{round.Sid} could not be closed", StringComparison.Ordinal));
        Assert.Contains($"drain done: round #{round.Sid} is Voided; no round is left live", lines[^1].Message, StringComparison.Ordinal);
    }

    /// <summary>Rewrites a row as the owner with the triggers off: the one way to a state the database otherwise refuses.</summary>
    private static async Task RewriteAsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var command = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }

    /// <summary>The real store, failing <paramref name="call"/> with a timeout each time <paramref name="now"/> says so.</summary>
    private static HookedRounds FailingOnce(TaiXiuWorld world, StoreCall call, Func<bool> now) => new(world.Store)
    {
        Before = (made, _) => made == call && now() ? throw new TimeoutException("one query that failed") : Task.CompletedTask,
    };
}
