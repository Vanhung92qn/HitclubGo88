using Microsoft.Extensions.Logging;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Persistence;
using Games.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// WHEN the round driver does what it does — its lease's keeper and its schedule — on a clock the test moves in step
/// with it (<see cref="DriverStage"/>): each assertion is the instant, on the driver's own clock, of a call it made or a
/// line it wrote. What the same code does against PostgreSQL, in real time, is <see cref="RoundDriverTests"/> and
/// <see cref="RoundDriverLeaseTests"/>; what was a margin of real time there is an equality here (review P5.6 round 2,
/// M2-7 and D2-7).
/// </summary>
public sealed class RoundDriverClockTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// One renewal is given a renewal period (review P5.6 round 1, D-7). A renewal that does not come back — and whose
    /// token ends it, as a live server's cancellation does — is given up when its budget is spent, and the keeper is
    /// back on its own clock: asleep a period, then the next attempt. Production's timings, to the instant: asked at 2 s
    /// and given up at 4; asked at 6 and given up at 8, where the keeper sees its self-fence (6 s) passed and says so;
    /// asked at 10 — the database answers again — and renewed, under the same epoch.
    /// </summary>
    /// <remarks>
    /// What ends a renewal here is its token, at once. Npgsql ends a command that way only while the server answers; on
    /// a connection that died without a reset the attempt lasts its own timeouts instead — measured, and written at
    /// <see cref="LeaseTiming.RenewBudget"/>. This test is of the keeper's clock, not of the driver.
    /// </remarks>
    [Fact]
    public Task A_renewal_that_never_answers_is_given_up_after_its_budget_and_tried_again_a_period_later() => OffContext(async () =>
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var stage = await DriverStage.DrivingAsync(
            game => game.ShowOpen(TimeSpan.FromSeconds(40), DriverStage.Parameters), LeaseTiming.Production, metrics);
        var taken = stage.Clock.GetUtcNow();
        var epoch = stage.Driver.Lease!.Epoch;
        var hanging = true;
        stage.Game.Hangs = call => call == StoreCall.RenewLease && hanging;

        // Nine seconds without an answer: past the self-fence (6 s), inside the lease's lifetime (10 s).
        await stage.RunForAsync(TimeSpan.FromSeconds(9));
        hanging = false;
        await stage.RunUntilAsync(() => stage.Log.Lines.Any(l => l.Message.Contains("renewed again", StringComparison.Ordinal)), "the lease is renewed again");

        (TimeSpan At, bool Answered)[] asked = [(Seconds(2), false), (Seconds(6), false), (Seconds(10), true)];
        Assert.Equal(asked, stage.Game.Calls.Where(c => c.Call == StoreCall.RenewLease).Select(c => (c.At - taken, c.Answered)));
        var fenced = Assert.Single(stage.Log.Lines, l => l.Message.Contains("not renewed for", StringComparison.Ordinal));
        Assert.Equal(Seconds(8), fenced.At - taken);
        var resumed = Assert.Single(stage.Log.Lines, l => l.Message.Contains("renewed again", StringComparison.Ordinal));
        Assert.Equal(Seconds(10), resumed.At - taken);
        // No step went out between the self-fence and the renewal that lifted it.
        Assert.DoesNotContain(
            stage.Game.Calls,
            c => c.Call is not (StoreCall.RenewLease or StoreCall.TryAcquireLease) && c.At - taken >= LeaseTiming.Production.SelfFence && c.At - taken < Seconds(10));
        Assert.Equal(epoch, stage.Driver.Lease?.Epoch);
        Assert.Equal(epoch, stage.Game.Epoch);
        Assert.Equal((1.0, 0.0), (recorder.Sum("taixiu.lease", "lapsed"), recorder.Sum("taixiu.lease", "lost")));
    });

    // ---- An acquisition applied and not heard of (review P5.6 round 4, D4-1) ----

    /// <summary>
    /// A driver takes the lease half a second before its round has to close — the database applies it — and never
    /// hears the answer: a COMMIT that stalls past the statement's two seconds, an answer lost on the wire. It asks
    /// again a second later, PAST the close time. The row already names this very holder, unexpired: the lease keeps
    /// the time it was first taken, the driver was there, and it closes the round — late — and plays it. The second ask
    /// used to stamp the lease anew, after the close time: "no driver was present", and a colour switch that lost a
    /// few seconds of the database refunded a round it should have closed. The epoch still moves: the process never
    /// heard of the first one.
    /// </summary>
    [Fact]
    public Task A_driver_whose_acquisition_was_applied_and_not_heard_of_asks_again_and_closes_the_round_it_was_there_for() => OffContext(async () =>
    {
        var lost = 0;
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.ShowOpen(TimeSpan.FromMilliseconds(500), DriverStage.Parameters);
            game.AnswerLost = call => call == StoreCall.TryAcquireLease && Interlocked.Exchange(ref lost, 1) == 0;
        });

        // The driver sleeps again: whatever it did on having the lease at last — in that same instant — is behind it.
        var asks = stage.Game.Calls.Where(c => c.Call == StoreCall.TryAcquireLease).ToList();
        var first = asks[0].At;
        (TimeSpan At, bool Answered, bool Applied)[] asked = [(Seconds(0), false, true), (Seconds(1), true, true)];
        Assert.Equal(asked, asks.Select(c => (c.At - first, c.Answered, c.Applied)));
        Assert.Equal((2, 2), (stage.Game.Epoch, stage.Driver.Lease!.Epoch));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.FreezeMissedClose && c.Applied);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Message.Contains("frozen to be refunded", StringComparison.Ordinal));
        // Closed a second after the ask that was not heard of — half a second late — and played to its end.
        var closed = Assert.Single(stage.Game.Calls, c => c.Call == StoreCall.Close && c.Applied);
        Assert.Equal(Seconds(1), closed.At - first);
        Assert.Equal((1, RoundStatus.Closed), (stage.Game.Round!.Sid, stage.Game.Round.Status));
        await stage.RunUntilAsync(() => stage.Game.Round!.Status != RoundStatus.Closed, "the round has ended");
        Assert.Equal((1, RoundStatus.Settled), (stage.Game.Round!.Sid, stage.Game.Round.Status));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Applied && c.Call is StoreCall.FreezeMissedClose or StoreCall.FreezeForVoid or StoreCall.Void);
    });

    /// <summary>
    /// The other side of D4-1: a RESTARTED container. The process that held the lease in this container died with its
    /// round open; the new process — the same host name, another holder id — gets no answer to its first ask and takes
    /// the lease a second later, past the round's close time, the old lease still unexpired. It was not there: the
    /// lease is stamped anew, and the round is refunded, never played late (the owner's E7). The stamp is kept for the
    /// holder id the row names, never for the host name.
    /// </summary>
    [Fact]
    public Task A_restarted_container_that_takes_its_lease_back_past_a_close_was_not_there_and_refunds_the_round() => OffContext(async () =>
    {
        var asked = 0;
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.ShowOpen(TimeSpan.FromMilliseconds(500), DriverStage.Parameters);
            // The process that died: the stage's own host name, a holder id of its own, its lease good for ten seconds yet.
            Assert.NotNull(game.AskAs("host-blue"));
            game.Unanswered = call => call == StoreCall.TryAcquireLease && Interlocked.Exchange(ref asked, 1) == 0;
        });

        var asks = stage.Game.Calls.Where(c => c.Call == StoreCall.TryAcquireLease).ToList();
        (TimeSpan At, bool Answered, bool Applied)[] expected = [(Seconds(0), false, false), (Seconds(1), true, true)];
        Assert.Equal(expected, asks.Select(c => (c.At - asks[0].At, c.Answered, c.Applied)));
        Assert.Equal(2, stage.Game.Epoch);
        Assert.Contains(stage.Game.Calls, c => c.Call == StoreCall.FreezeMissedClose && c.Applied);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.Close && c.Applied);
        Assert.Contains(stage.Log.Lines, l => l.Message.Contains("round #1 was still open past its close with no driver to close it", StringComparison.Ordinal));
    });

    /// <summary>
    /// And the third (review P5.6 round 5, D5-3 — REVERSED from round 4 by the lead's ruling): the acquisition that was
    /// not heard of, on a lease that then EXPIRED before its holder could ask again — the database gave no answer for
    /// longer than the lease's lifetime. Nobody else took the lease meanwhile: the row still names this holder, which
    /// keeps its stamp and — eleven seconds late — closes the round it was there for, and plays it. Exactly what the
    /// same process does in the same outage when its first answer WAS heard: its renewal revives the lapsed lease under
    /// the same stamp (<see cref="Two_dead_connections_in_a_row_let_the_lease_run_out_and_the_driver_that_was_there_goes_on_when_a_renewal_answers"/>).
    /// One answer lost no longer decides between a round played and a round refunded.
    /// </summary>
    [Fact]
    public Task A_driver_whose_unheard_lease_ran_out_before_it_could_ask_again_still_closes_the_round_it_was_there_for() => OffContext(async () =>
    {
        var asked = 0;
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.ShowOpen(TimeSpan.FromMilliseconds(500), DriverStage.Parameters);
            // The first ask is applied and its answer lost; the ten after it, a second apart, get no answer at all.
            game.Unanswered = call => call == StoreCall.TryAcquireLease && Interlocked.Increment(ref asked) is > 1 and <= 11;
            game.AnswerLost = call => call == StoreCall.TryAcquireLease && Volatile.Read(ref asked) == 1;
        });

        var asks = stage.Game.Calls.Where(c => c.Call == StoreCall.TryAcquireLease).ToList();
        Assert.Equal(12, asks.Count);
        Assert.Equal((Seconds(0), false, true), (asks[0].At - asks[0].At, asks[0].Answered, asks[0].Applied));
        Assert.All(asks.Skip(1).Take(10), c => Assert.False(c.Answered || c.Applied));
        // Eleven seconds after the ask that was applied: its lease ran out a second ago (a lifetime of ten).
        Assert.Equal((Seconds(11), true, true), (asks[11].At - asks[0].At, asks[11].Answered, asks[11].Applied));
        Assert.Equal(2, stage.Game.Epoch);
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.FreezeMissedClose && c.Applied);
        var closed = Assert.Single(stage.Game.Calls, c => c.Call == StoreCall.Close && c.Applied);
        Assert.Equal(Seconds(11), closed.At - asks[0].At);
        Assert.Equal((1, RoundStatus.Closed), (stage.Game.Round!.Sid, stage.Game.Round.Status));
    });

    // ---- The operator's switch: a closed game is waited for, not spun on (C-2, docs/THIET-KE-P5.md §4.14) ----

    /// <summary>
    /// The game's switch is closed and no round is live. The driver holds the lease and asks to open a round ONCE A
    /// SECOND — to the instant, on its own clock: three small statements a turn (the round, the opening the database
    /// refuses, the switch), not ten turns a second for as long as an operator leaves the game closed. It says so once,
    /// with who closed it and why. Opened again, the game has its round at the next ask, and one line says it goes on.
    /// </summary>
    [Fact]
    public Task A_driver_whose_game_is_closed_asks_once_a_second_says_so_once_and_goes_on_when_it_is_opened() => OffContext(async () =>
    {
        var closed = new GameSwitchRow(TaiXiuClassicGame.GameId, false, new DateTimeOffset(2026, 10, 10, 11, 0, 0, TimeSpan.Zero), "ops-hung", "bảo trì");
        // Production's timings: the lease is kept alive beside the wait, for as long as the game is closed.
        await using var stage = await DriverStage.DrivingAsync(game => game.Switch = closed, LeaseTiming.Production);
        var taken = stage.Clock.GetUtcNow();

        await stage.RunForAsync(Seconds(10));

        // Asked at once, then every second: eleven asks in ten seconds, each refused, each followed by one read of the switch.
        var asks = stage.Game.Calls.Where(c => c.Call == StoreCall.Open).ToList();
        Assert.Equal(Enumerable.Range(0, 11).Select(Seconds), asks.Select(c => c.At - taken));
        Assert.All(asks, c => Assert.False(c.Applied));
        Assert.Equal(11, stage.Game.Calls.Count(c => c.Call == StoreCall.ReadSwitch));
        Assert.Equal(11, stage.Game.Calls.Count(c => c.Call == StoreCall.ReadLatestRound));
        Assert.Null(stage.Game.Round);
        var paused = Assert.Single(stage.Log.Lines, l => l.Message.Contains("paused", StringComparison.Ordinal));
        Assert.Equal((LogLevel.Information, TimeSpan.Zero), (paused.Level, paused.At - taken));
        Assert.Contains("closed by ops-hung at 2026-10-10T11:00:00.0000000+00:00 (bảo trì)", paused.Message, StringComparison.Ordinal);
        Assert.NotNull(stage.Driver.Lease);

        stage.Game.Switch = closed with { Open = true };
        await stage.RunUntilAsync(() => stage.Game.Round is not null, "a round opens");

        // At the next ask: within the second.
        Assert.Equal(taken + Seconds(11), stage.Game.Round!.OpensAt);
        var goesOn = Assert.Single(stage.Log.Lines, l => l.Message.Contains("is open again; the game goes on with round #1", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, goesOn.Level);
        Assert.Single(stage.Log.Lines, l => l.Message.Contains("paused", StringComparison.Ordinal));
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning);
        // The lease was this driver's all along: kept alive every two seconds, never lapsed, never taken again.
        Assert.Equal(1, stage.Game.Epoch);
    });

    /// <summary>
    /// Closing a game never voids: the round that is open when the switch is closed is closed at its time and settled
    /// nine seconds later, like any round. Only then — its paying time over, the next round refused — does the driver
    /// say the game is paused.
    /// </summary>
    [Fact]
    public Task A_round_open_when_the_game_is_closed_is_played_to_its_end_and_only_then_is_the_game_paused() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(Seconds(5), DriverStage.Parameters), LeaseTiming.Production);
        var round = stage.Game.Round!;
        stage.Game.Switch = stage.Game.Switch! with { Open = false, ChangedBy = "ops-hung" };

        await stage.RunUntilAsync(() => stage.Log.Lines.Any(l => l.Message.Contains("paused", StringComparison.Ordinal)), "the game is paused");

        var ended = stage.Game.Round!;
        Assert.Equal((round.Id, RoundStatus.Settled), (ended.Id, ended.Status));
        Assert.Equal(round.ClosesAt, ended.ClosedAt);
        Assert.Equal(round.ClosesAt + RoundDriver.SettleDelay, ended.SettledAt);
        // Nothing frozen, nothing refunded (the freeze of a missed close is asked before every close, and refused).
        Assert.DoesNotContain(stage.Game.Calls, c => c.Applied && c.Call is (StoreCall.FreezeForVoid or StoreCall.FreezeMissedClose or StoreCall.Void));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call is StoreCall.FreezeForVoid or StoreCall.Void);
        // Paused when the next round was due and refused: the last one's close + its paying time.
        var paused = Assert.Single(stage.Log.Lines, l => l.Message.Contains("paused", StringComparison.Ordinal));
        Assert.Equal(round.ClosesAt + DriverStage.Parameters.Paying, paused.At);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Level >= LogLevel.Warning);
    });

    /// <summary>A game without a switch row opens no round either — a broken deploy, not an operator's choice: an Error, once.</summary>
    [Fact]
    public Task A_driver_whose_game_has_no_switch_says_so_as_an_error_once_and_waits_the_same_way() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.Switch = null);
        var taken = stage.Clock.GetUtcNow();

        await stage.RunForAsync(Seconds(3));

        Assert.Equal(Enumerable.Range(0, 4).Select(Seconds), stage.Game.Calls.Where(c => c.Call == StoreCall.Open).Select(c => c.At - taken));
        var said = Assert.Single(stage.Log.Lines, l => l.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Error, said.Level);
        Assert.Contains("game 100 has no row in game.game_switch", said.Message, StringComparison.Ordinal);
    });

    /// <summary>
    /// An opening refused for another reason — here the database's clock is behind, and does not hold the paying time
    /// over yet — is asked again at once, as before: the switch is read, found open, and the wait is the short one.
    /// </summary>
    [Fact]
    public Task An_opening_refused_while_the_game_is_open_is_asked_again_at_once_not_a_second_later() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game =>
        {
            game.DatabaseAhead = TimeSpan.FromMilliseconds(-300);
            // Closed and settled; its paying time is over by this host's clock — which runs 0.3 s ahead of the database's.
            var ended = game.ShowClosed(DriverStage.Parameters.Paying - TimeSpan.FromMilliseconds(300), DriverStage.Parameters);
            game.Show(ended with { Status = RoundStatus.Settled, SettledAt = ended.ClosedAt + RoundDriver.SettleDelay });
        });
        var taken = stage.Clock.GetUtcNow();

        await stage.RunUntilAsync(() => stage.Game.Round!.Status == RoundStatus.Open, "the next round opens");

        var asks = stage.Game.Calls.Where(c => c.Call == StoreCall.Open).Select(c => c.At - taken).ToList();
        // Every tenth of a second until the database's clock got there: 0, 0.1, 0.2 refused, 0.3 applied.
        Assert.Equal(Enumerable.Range(0, 4).Select(i => TimeSpan.FromMilliseconds(100 * i)), asks);
        Assert.DoesNotContain(stage.Log.Lines, l => l.Message.Contains("paused", StringComparison.Ordinal) || l.Message.Contains("open again", StringComparison.Ordinal));
    });

    /// <summary>
    /// What a lease statement costs on a connection that died without a reset is its own command timeout and then the
    /// pool's connect timeout — Npgsql's cancel request, on a new connection (review P5.6 round 3, D3-1; measured:
    /// DeadConnectionMeasurements). The numbers live in three places; this holds them together, as the KEEPER lives
    /// them (review P5.6 round 4, D4-2): its attempt is sent a renewal period after the last answer, so it comes back
    /// failed 2 + 5 = 7 s after that answer — PAST the self-fence (6 s): one dead connection fences the steps — and
    /// the attempt after it goes out a period later, at 9 s, inside the lease's lifetime (10 s): it does not lapse the
    /// lease. (The statement alone, 5 s, is under the fence; the fence counts from the last ANSWER.) And a read of
    /// balances is given what the database door gives its work.
    /// </summary>
    [Fact]
    public void A_renewal_on_a_dead_connection_comes_back_past_the_self_fence_and_the_next_one_goes_out_inside_the_lifetime()
    {
        var timing = LeaseTiming.Production;
        var onADeadConnection = TaiXiuRoundStore.QuickStatement + DatabaseServiceCollectionExtensions.ConnectTimeout;

        Assert.Equal(timing.RenewBudget, TaiXiuRoundStore.QuickStatement);
        Assert.Equal(TimeSpan.FromSeconds(5), onADeadConnection);
        // From the last answer: sent a period later, back after what the dead connection costs.
        Assert.Equal(TimeSpan.FromSeconds(7), timing.Renew + onADeadConnection);
        Assert.True(timing.Renew + onADeadConnection > timing.SelfFence, "the steps ARE fenced: say so where the numbers are told if this changes");
        // The attempt after it: a period later, and the lease still has a second to run.
        Assert.Equal(TimeSpan.FromSeconds(9), timing.Renew + onADeadConnection + timing.Renew);
        Assert.True(timing.Renew + onADeadConnection + timing.Renew < timing.Lifetime);
        Assert.Equal(DatabaseWork.DatabaseBudget, Platform.Infrastructure.Ledger.PostgresLedger.BalanceRead);
    }

    /// <summary>
    /// The same arithmetic lived by the driver, to the instant, with production's timings (D4-2). The last answer is
    /// the acquisition, at 0. The keeper's renewal goes out at 2 s on a connection that died without a reset — its
    /// token ends nothing — and comes back failed 5.05 s later, at 7.05 s (Npgsql's five seconds, and a twentieth so
    /// that no two loops of this test wake in the same instant). The steps are fenced from 6 s: the round that had to
    /// close at 6.5 s waits, and the keeper says so as soon as it is back. The attempt after it goes out at 9.05 s and
    /// is answered: the steps go on, and the round is closed at 9.1 s — 2.6 s late — under the same epoch, the lease
    /// never having run out (10 s). One dead connection costs the steps three seconds and one Warning; not the lease.
    /// </summary>
    [Fact]
    public Task A_renewal_on_a_dead_connection_fences_the_steps_until_the_next_one_answers_and_the_lease_is_kept() => OffContext(async () =>
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var stage = await DriverStage.DrivingAsync(
            game => game.ShowOpen(TimeSpan.FromMilliseconds(6_500), DriverStage.Parameters), LeaseTiming.Production, metrics);
        var taken = stage.Clock.GetUtcNow();
        var epoch = stage.Driver.Lease!.Epoch;
        stage.Game.Dead = call => call == StoreCall.RenewLease;

        await stage.RunForAsync(TimeSpan.FromMilliseconds(7_050));
        stage.Game.EndTheDead();
        await stage.RunUntilAsync(() => stage.Game.Round!.Status != RoundStatus.Open, "the round is no longer open");

        (TimeSpan At, bool Answered)[] renewals = [(Seconds(2), false), (TimeSpan.FromMilliseconds(9_050), true)];
        Assert.Equal(renewals, stage.Game.Calls.Where(c => c.Call == StoreCall.RenewLease).Select(c => (c.At - taken, c.Answered)));
        var fenced = Assert.Single(stage.Log.Lines, l => l.Message.Contains("not renewed for", StringComparison.Ordinal));
        Assert.Equal((LogLevel.Warning, TimeSpan.FromMilliseconds(7_050)), (fenced.Level, fenced.At - taken));
        var resumed = Assert.Single(stage.Log.Lines, l => l.Message.Contains("renewed again", StringComparison.Ordinal));
        Assert.Equal(TimeSpan.FromMilliseconds(9_050), resumed.At - taken);
        // Fenced from six seconds after the last answer: no step went out until the renewal that lifted it.
        Assert.DoesNotContain(
            stage.Game.Calls,
            c => c.Call != StoreCall.RenewLease && c.At - taken >= LeaseTiming.Production.SelfFence && c.At - taken < TimeSpan.FromMilliseconds(9_050));
        var closed = Assert.Single(stage.Game.Calls, c => c.Call == StoreCall.Close && c.Applied);
        Assert.Equal(TimeSpan.FromMilliseconds(9_100), closed.At - taken);
        Assert.Equal((RoundStatus.Closed, epoch, epoch), (stage.Game.Round!.Status, stage.Game.Epoch, stage.Driver.Lease?.Epoch));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.FreezeMissedClose && c.Applied);
        Assert.Equal((1.0, 0.0), (recorder.Sum("taixiu.lease", "lapsed"), recorder.Sum("taixiu.lease", "lost")));
    });

    /// <summary>
    /// What ONE dead connection does not do, two in a row do (D4-2; measured: DeadConnectionMeasurements, the keeper).
    /// What kills a pooled connection without a reset usually kills them all, and where the server still takes new
    /// connections Npgsql hands the keeper the next dead one: 4.1 s each, a period apart. The renewal sent at 2 s is
    /// back at 6.15 s, the one sent at 8.15 s at 12.35 s — and the lease ran out at 10 s. The driver does not give it up:
    /// nobody took it, the renewal sent at 14.35 s is answered — on a new connection — and brings the lease back under
    /// the same epoch, and the driver that was there when the round had to close (at 6.5 s) closes it, eight seconds
    /// late, never frozen as "missed". For those eight seconds the steps were fenced and any other host could have had
    /// the lease.
    /// </summary>
    [Fact]
    public Task Two_dead_connections_in_a_row_let_the_lease_run_out_and_the_driver_that_was_there_goes_on_when_a_renewal_answers() => OffContext(async () =>
    {
        using var metrics = new TaiXiuMetrics(TestMeterFactory.Shared);
        using var recorder = new MeterRecorder(metrics.Meter);
        await using var stage = await DriverStage.DrivingAsync(
            game => game.ShowOpen(TimeSpan.FromMilliseconds(6_500), DriverStage.Parameters), LeaseTiming.Production, metrics);
        var taken = stage.Clock.GetUtcNow();
        var epoch = stage.Driver.Lease!.Epoch;
        var lifetime = LeaseTiming.Production.Lifetime;

        stage.Game.Dead = call => call == StoreCall.RenewLease;
        await stage.RunForAsync(TimeSpan.FromMilliseconds(6_150));
        stage.Game.EndTheDead();
        stage.Game.Dead = call => call == StoreCall.RenewLease;
        await stage.RunForAsync(TimeSpan.FromMilliseconds(6_200));
        // 12.35 s: the lease ran out 2.35 s ago, and nobody took it.
        stage.Game.EndTheDead();
        await stage.RunUntilAsync(() => stage.Game.Round!.Status != RoundStatus.Open, "the round is no longer open");

        (TimeSpan At, bool Answered)[] renewals =
            [(Seconds(2), false), (TimeSpan.FromMilliseconds(8_150), false), (TimeSpan.FromMilliseconds(14_350), true)];
        Assert.Equal(renewals, stage.Game.Calls.Where(c => c.Call == StoreCall.RenewLease).Select(c => (c.At - taken, c.Answered)));
        // The second came back 12.35 s after the last answer, and the third went out at 14.35 s: past the lifetime, both.
        Assert.True(renewals[2].At - Seconds(2) > lifetime);
        Assert.DoesNotContain(
            stage.Game.Calls,
            c => c.Call != StoreCall.RenewLease && c.At - taken >= LeaseTiming.Production.SelfFence && c.At - taken < renewals[2].At);
        var closed = Assert.Single(stage.Game.Calls, c => c.Call == StoreCall.Close && c.Applied);
        Assert.Equal(TimeSpan.FromMilliseconds(14_400), closed.At - taken);
        Assert.Equal((RoundStatus.Closed, epoch, epoch), (stage.Game.Round!.Status, stage.Game.Epoch, stage.Driver.Lease?.Epoch));
        Assert.DoesNotContain(stage.Game.Calls, c => c.Call == StoreCall.FreezeMissedClose && c.Applied);
        Assert.Equal((1.0, 0.0), (recorder.Sum("taixiu.lease", "lapsed"), recorder.Sum("taixiu.lease", "lost")));
    });

    // ---- The waits of a stop are bounded by what is left of the stop (review P5.6 round 3, D3-6) ----

    /// <summary>
    /// The step loop is inside a statement on a connection that died without a reset: its token ends nothing (measured:
    /// 45 s with production's connection string). The drain waits for the step loop first — a step that may still land
    /// is not something to take turns beside — but no longer than its own time: when that ends it has asked nothing,
    /// says so in its last line, and returns. It used to wait for the step loop without a bound: the drain's whole share
    /// of the stop, and the socket drain left it behind.
    /// </summary>
    [Fact]
    public Task A_drain_waits_for_a_step_inside_a_statement_that_will_not_end_no_longer_than_its_own_time() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(game => game.ShowOpen(TimeSpan.FromSeconds(2), DriverStage.Parameters));
        try
        {
            // The step loop sleeps until the close, two seconds on; the read its next turn begins with never comes back.
            stage.Game.Dead = call => call == StoreCall.ReadLatestRound;
            stage.Clock.Advance(TimeSpan.FromSeconds(2));
            await InRealTimeAsync(() => stage.Game.Calls.Any(c => c is { Call: StoreCall.ReadLatestRound, Answered: false }), "the step is inside its read");
            var before = stage.Game.Calls.Count;

            using var share = new CancellationTokenSource();
            var draining = stage.Driver.DrainAsync(share.Token);
            Assert.False(draining.IsCompleted, "The drain went on beside a step that had not ended.");
            await share.CancelAsync();
            await InRealTimeAsync(() => draining.IsCompleted, "the drain ends with its own time");

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => draining);
            // Nothing was asked beside the step that may still land.
            Assert.Equal(before, stage.Game.Calls.Count);
            var last = stage.Log.Lines[^1];
            Assert.Equal(LogLevel.Error, last.Level);
            Assert.Contains("how the round was left could not be read: the drain ran out of its time; the drain last read nothing", last.Message, StringComparison.Ordinal);
        }
        finally
        {
            stage.Game.EndTheDead();
        }
    });

    /// <summary>
    /// The drain did its work — the round handed over — while the lease's keeper is inside a renewal that will not end.
    /// The drain's last wait, for the keeper, is bounded by the drain's time too, and nothing is thrown for a keeper
    /// left behind: the drain's work was done.
    /// </summary>
    [Fact]
    public Task A_drain_that_did_its_work_leaves_a_keeper_that_will_not_end_behind_when_its_time_is_up() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(
            game => game.ShowOpen(TimeSpan.FromSeconds(40), DriverStage.Parameters), LeaseTiming.Production);
        try
        {
            // The keeper's first renewal, two seconds on, is the one that never comes back; the drain's own are answered.
            var dead = 0;
            stage.Game.Dead = call => call == StoreCall.RenewLease && Interlocked.Exchange(ref dead, 1) == 0;
            stage.Clock.Advance(LeaseTiming.Production.Renew);
            await InRealTimeAsync(() => stage.Game.Calls.Any(c => c is { Call: StoreCall.RenewLease, Answered: false }), "the keeper is inside its renewal");

            using var share = new CancellationTokenSource();
            var draining = stage.Driver.DrainAsync(share.Token);
            await InRealTimeAsync(() => stage.Game.Offered, "the lease is offered");
            Assert.NotNull(stage.Game.AskAs("host-green"));
            // The drain's next turn, a poll later, is refused its renewal: handed over, the last line said — and then
            // only the keeper is waited for. The clock is moved on until that line: WHEN the drain goes to sleep after
            // its offer is not something this test can see (a count of the clock's timers cannot tell that sleep from
            // the budget of the offer itself — it took one for the other once in a few runs, moved the clock too
            // early, and the drain then slept on a clock nobody moved).
            await AdvanceUntilAsync(stage, () => stage.Log.Lines.Any(l => l.Message.Contains("drain done", StringComparison.Ordinal)), "the drain says its last line");
            Assert.False(draining.IsCompleted, "The drain did not wait for the keeper at all.");

            await share.CancelAsync();
            await InRealTimeAsync(() => draining.IsCompleted, "the drain ends with its own time");
            await draining;
            Assert.Contains("is another host's now; round #1 was Open and goes on there", stage.Log.Lines[^1].Message, StringComparison.Ordinal);
        }
        finally
        {
            stage.Game.EndTheDead();
        }
    });

    /// <summary>
    /// Disposal — after the host's own stop, with Docker's kill a few seconds away — waits for the two loops five
    /// seconds (<see cref="RoundDriver.DisposalWait"/>) and no longer, on the driver's clock, and throws nothing: a loop
    /// inside a statement that will not end is left behind, as the socket drain leaves a participant — the keeper, or
    /// the step loop. The disposal ends at the bound, to the instant. It used to wait for as long as the statement
    /// took: 45 s measured, with the container killed (exit 137) before that.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Disposal_waits_for_a_loop_inside_a_statement_that_will_not_end_no_longer_than_its_bound(bool keeper) => OffContext(async () =>
    {
        var stuck = keeper ? StoreCall.RenewLease : StoreCall.ReadLatestRound;
        await using var stage = await DriverStage.DrivingAsync(
            game => game.ShowOpen(TimeSpan.FromSeconds(40), DriverStage.Parameters), LeaseTiming.Production);
        try
        {
            // Two seconds on both loops wake: the keeper renews, the step loop reads the round. One of the two never comes
            // back. The other goes back to sleep — and only then is the clock's count of timers read: two were set since
            // the clock moved, whichever loop is the one that hangs (the budget of the keeper's renewal, and the sleep of
            // the loop that goes on: the keeper's own, or the step loop's).
            stage.Game.Dead = call => call == stuck;
            var set = stage.Clock.Set;
            stage.Clock.Advance(LeaseTiming.Production.Renew);
            await InRealTimeAsync(
                () => stage.Game.Calls.Any(c => c.Call == stuck && !c.Answered) && stage.Clock.Set == set + 2, "one loop is inside its statement, the other asleep again");

            var timers = stage.Clock.Set;
            var disposing = stage.Driver.DisposeAsync().AsTask();
            // The bound is a timer of the driver's clock, set before disposal first waits — not a wait in real time —
            // and it is five seconds.
            Assert.Equal((timers + 1, TimeSpan.FromSeconds(5)), (stage.Clock.Set, stage.Clock.LastDue));
            stage.Clock.Advance(TimeSpan.FromMilliseconds(4_999));
            Assert.False(disposing.IsCompleted, "Disposal did not wait for the loop at all.");
            stage.Clock.Advance(TimeSpan.FromMilliseconds(1));
            await InRealTimeAsync(() => disposing.IsCompleted, "disposal ends at its bound");
            await disposing;
        }
        finally
        {
            stage.Game.EndTheDead();
        }
    });

    /// <summary>
    /// The driver's side of the settlement's time (V12): a closed round is asked to settle at the instant it is due on
    /// the driver's clock — nine seconds after its close, written out — not a turn earlier and not a turn later, and the
    /// database is given the same nine seconds to hold on its own clock. (That the database holds them, and asks for no
    /// more, is the store's tests'.)
    /// </summary>
    [Fact]
    public Task A_closed_round_is_asked_to_settle_at_the_instant_it_is_due_with_the_delay_for_the_database_to_hold() => OffContext(async () =>
    {
        await using var stage = await DriverStage.DrivingAsync(
            game => game.ShowClosed(TimeSpan.FromSeconds(1), DriverStage.Parameters), LeaseTiming.Production);
        var closedAt = stage.Game.Round!.ClosedAt!.Value;

        await stage.RunUntilAsync(() => stage.Game.Round!.Status == RoundStatus.Settled, "the round is settled");

        var settle = Assert.Single(stage.Game.Calls, c => c.Call == StoreCall.Settle);
        Assert.Equal(Seconds(9), settle.At - closedAt);
        Assert.Equal(Seconds(9), settle.After);
        Assert.True(settle.Applied);
    });

    private static TimeSpan Seconds(int seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>The test's own body, off the test framework's synchronization context.</summary>
    private static Task OffContext(Func<Task> test) => Task.Run(test, Ct);

    /// <summary>A wait in real time, with patience and no meaning: until code that was given the processor has used it.</summary>
    private static Task InRealTimeAsync(Func<bool> there, string what) =>
        StagedClock.InRealTimeAsync(there, () => $"Never got to where {what}.");

    /// <summary>
    /// Moves the clock on, a twentieth of a second at a time, until <paramref name="there"/> — for a driver one of whose
    /// loops is inside a statement that will not end: the stage's own stepping waits for EVERY loop to sleep, and cannot
    /// drive it. How far the clock went says nothing here, and nothing is asserted of it.
    /// </summary>
    private static async Task AdvanceUntilAsync(DriverStage stage, Func<bool> there, string what)
    {
        var patience = System.Diagnostics.Stopwatch.StartNew();
        while (!there())
        {
            if (patience.Elapsed > TimeSpan.FromSeconds(15))
            {
                throw new Xunit.Sdk.XunitException($"Never got to where {what}.");
            }

            stage.Clock.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Delay(1, Ct);
        }
    }
}
