using Games.Aviator;
using Games.Aviator.SunPhung;
using Platform.Core.Ledger;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.Games.Aviator;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// The races of the money path, real ones, on real PostgreSQL: a cash-out against the crash, against itself, against the beat; a
/// bet against the close; a session killed mid-transaction, then the same key. After each: every bet has one fate, the books
/// balance, and the escrow is what it must be (docs/THIET-KE-AVIATOR.md §7, §10).
/// </summary>
public sealed class AviatorRaceTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cash_out_racing_the_crash_either_wins_before_it_or_finds_it_never_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var players = new List<TaiXiu.TestPlayer>();
        for (var i = 0; i < 6; i++)
        {
            players.Add(await world.Players.PlayerAsync(100_000_000, Ct));
        }

        var (cashed, lost) = (0, 0);
        for (var attempt = 0; attempt < 120 && (attempt < 12 || cashed == 0 || lost == 0); attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            foreach (var player in players)
            {
                Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct)).Refusal);
            }

            // The crash a little ahead, all the cash-outs and the driver leaving together: how far varies by attempt, for a machine
            // shared with other work moves the moment they meet.
            var crashRate = 102;
            var ahead = 10 + ((attempt % 8) * 30);
            await world.LiftAsync(lease, round.Id, crashRate, flownMs: SunPhungRules.Curve.MsOf(crashRate) - ahead, Ct);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cashOuts = players.Select(p => Task.Run(
                async () =>
                {
                    await start.Task;
                    return await world.Store.CashOutAsync(p.Id, 1, Ct);
                },
                Ct)).ToList();
            var settle = Task.Run(
                async () =>
                {
                    await start.Task;
                    while (!await world.Store.SettleAsync(lease, round.Id, Ct))
                    {
                        await Task.Delay(1, Ct);
                    }
                },
                Ct);
            start.SetResult();
            var outcomes = await Task.WhenAll(cashOuts);
            await settle;

            var rows = await world.Store.ReadRoundBetsAsync(round.Id, Ct);
            var record = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
            Assert.Equal(players.Count, rows.Count);
            foreach (var row in rows)
            {
                // One fate, and what the requester was told is it.
                var told = outcomes[players.FindIndex(p => p.Id == row.PlayerId)];
                if (row.Status == AviatorBetStatus.CashedOut)
                {
                    Assert.Equal(AviatorCashOutFate.CashedOut, told.Fate);
                    Assert.True(row.CashRate < crashRate);
                    Assert.Equal(told.Won, row.Won);
                    cashed++;
                }
                else
                {
                    Assert.Equal(AviatorBetStatus.Lost, row.Status);
                    Assert.Equal(AviatorCashOutFate.TooLate, told.Fate);
                    lost++;
                }
            }

            Assert.Equal(0, await db.ScalarAsync<long>(
                $"SELECT count(*) FROM game.aviator_bet AS b JOIN game.aviator_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND b.cashed_at >= r.crash_at"));
            Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
            Assert.True(record.SettledAt > record.CrashAt);
        }

        // The race was run: it went both ways, or it proved nothing.
        Assert.True(cashed > 0, $"cashed {cashed}, lost {lost}");
        Assert.True(lost > 0, $"cashed {cashed}, lost {lost}");
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task One_bet_cashed_out_many_times_at_once_is_paid_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 3_000, Ct);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => world.Store.CashOutAsync(player.Id, 1, Ct), Ct)));

        Assert.Single(outcomes, o => o.Fate == AviatorCashOutFate.CashedOut);
        Assert.All(outcomes, o => Assert.Contains(o.Fate, new[] { AviatorCashOutFate.CashedOut, AviatorCashOutFate.AlreadyCashedOut }));
        var paid = outcomes.Single(o => o.Fate == AviatorCashOutFate.CashedOut);
        Assert.All(outcomes, o => Assert.Equal(paid.Won, o.Won));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        Assert.Equal(90_000 + paid.Won, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_hand_and_the_beat_on_one_bet_pay_it_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 1_000, 110), Ct);
            await world.LiftAsync(lease, round.Id, 900, flownMs: 3_000, Ct);

            await Task.WhenAll(
                Task.Run(() => world.Store.CashOutAsync(player.Id, 1, Ct), Ct),
                Task.Run(() => world.Store.PayDueAutoCashOutsAsync(round.Id, Ct), Ct));

            Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
            await world.CrashAsync(lease, round.Id, Ct);
            Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(5), Ct);
        }

        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task Two_panels_cashed_out_at_once_stand_apart()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 20_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 3_000, Ct);

        var outcomes = await Task.WhenAll(
            Task.Run(() => world.Store.CashOutAsync(player.Id, 1, Ct), Ct),
            Task.Run(() => world.Store.CashOutAsync(player.Id, 2, Ct), Ct));

        Assert.All(outcomes, o => Assert.Equal(AviatorCashOutFate.CashedOut, o.Fate));
        Assert.Equal(70_000 + outcomes[0].Won + outcomes[1].Won, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(2, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        // The two answers were read under the lock, in turn: the last says the whole of it.
        Assert.Equal(await world.BalanceAsync(player.Main, Ct), Math.Max(outcomes[0].Balance!.Value, outcomes[1].Balance!.Value));
    }

    [Fact]
    public async Task A_bet_racing_the_close_is_in_the_round_or_is_refused_with_its_money_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var players = new List<TaiXiu.TestPlayer>();
        for (var i = 0; i < 5; i++)
        {
            players.Add(await world.Players.PlayerAsync(1_000_000, Ct));
        }

        var round = await world.OpenAsync(lease, Ct);
        // About 10 ms to the close.
        await world.ShiftAsync(round.Id, RoundSchedule.Default.Betting - TimeSpan.FromMilliseconds(10), Ct);
        var close = Task.Run(
            async () =>
            {
                while (!await world.Store.CloseAsync(lease, round.Id, Ct))
                {
                    await Task.Delay(1, Ct);
                }
            },
            Ct);
        var bets = await Task.WhenAll(players.Select(p => Task.Run(() => world.Store.PlaceBetAsync(AviatorWorld.Bet(p, 1, 10_000), Ct), Ct)));
        await close;

        long taken = 0;
        for (var i = 0; i < players.Count; i++)
        {
            var standing = bets[i].Refusal is null;
            taken += standing ? 10_000 : 0;
            Assert.Equal(standing ? 990_000 : 1_000_000, await world.BalanceAsync(players[i].Main, Ct));
        }

        Assert.Equal(taken, await world.EscrowAsync(round.Id, Ct) ?? 0);
        Assert.Equal(taken / 10_000, (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Count);
    }

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_in_a_cash_out_applies_nothing_and_the_next_attempt_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 900, flownMs: 3_000, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.CashOutAsync(player.Id, 1, Ct));
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        Assert.Equal(AviatorBetStatus.Open, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));

        // The rate has moved on: nothing of the dead attempt stands in its way.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(4), Ct);
        var outcome = await world.Store.CashOutAsync(player.Id, 1, Ct);

        Assert.Equal(AviatorCashOutFate.CashedOut, outcome.Fate);
        Assert.Equal(90_000 + outcome.Won, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_in_the_crash_applies_nothing_and_the_next_driver_settles_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 150), Ct);
        await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000), Ct);
        await world.LiftAsync(lease, round.Id, 200, cancellationToken: Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        Assert.Equal(20_000, await world.EscrowAsync(round.Id, Ct));
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.IsFlying);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(80_000 + 15_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
    }

    [Fact]
    public async Task Latency_of_a_cash_out_with_its_round_full_is_measured()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var players = new List<TaiXiu.TestPlayer>();
        for (var i = 0; i < 40; i++)
        {
            players.Add(await world.Players.PlayerAsync(1_000_000, Ct));
        }

        var round = await world.OpenAsync(lease, Ct);
        foreach (var player in players)
        {
            await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000), Ct);
        }

        await world.LiftAsync(lease, round.Id, 9_000, flownMs: 2_000, Ct);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var times = await Task.WhenAll(players.Select(p => Task.Run(
            async () =>
            {
                var at = clock.Elapsed;
                var outcome = await world.Store.CashOutAsync(p.Id, 1, Ct);
                Assert.Equal(AviatorCashOutFate.CashedOut, outcome.Fate);
                return (clock.Elapsed - at).TotalMilliseconds;
            },
            Ct)));
        Array.Sort(times);

        TestContext.Current.SendDiagnosticMessage($"40 cash-outs at once: p50 {times[20]:F1} ms, p95 {times[37]:F1} ms, max {times[39]:F1} ms");
        Console.WriteLine($"AVIATOR-LATENCY 40 cash-outs at once: p50 {times[20]:F1} ms, p95 {times[37]:F1} ms, max {times[39]:F1} ms");
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }
}
