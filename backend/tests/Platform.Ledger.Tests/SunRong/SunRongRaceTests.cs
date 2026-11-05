using Games.SunRong;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.SunRong;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.SunRong;

/// <summary>
/// The races of Sun Rồng's money path, real ones, on real PostgreSQL: bets against the close, a player's requests against each
/// other and against the cap, one request sent many times at once, a session killed in the middle of a bet or a settlement and
/// then the same key. After each: every request has one fate, the escrow holds exactly the bets, and the books balance
/// (docs/THIET-KE-SUN-RONG.md §6, §8).
/// </summary>
public sealed class SunRongRaceTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Bets_racing_the_close_are_in_the_round_or_refused_and_none_is_written_after_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 8; i++)
        {
            players.Add(await world.Players.PlayerAsync(1_000_000, Ct));
        }

        var (taken, refused) = (0, 0);
        for (var attempt = 0; attempt < 40 && (attempt < 6 || taken == 0 || refused == 0); attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);
            // A little before the close: how far varies by attempt, for a machine shared with other work moves the moment they meet.
            var ahead = TimeSpan.FromMilliseconds(5 + ((attempt % 8) * 10));
            await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Betting - ahead, Ct);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var close = Task.Run(
                async () =>
                {
                    await start.Task;
                    while (!(await world.Store.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Green), SunRongWorld.Schedule, Ct)).Closed)
                    {
                        await Task.Delay(1, Ct);
                    }
                },
                Ct);
            var bets = players.Select(p => Task.Run(
                async () =>
                {
                    await start.Task;
                    return await world.Store.PlaceBetAsync(SunRongWorld.Bet(p, round, (Gem.Red, 10_000), (Gem.Green, 1_000)), Ct);
                },
                Ct)).ToList();
            start.SetResult();
            var outcomes = await Task.WhenAll(bets);
            await close;

            long staked = 0;
            for (var i = 0; i < players.Count; i++)
            {
                Assert.Contains(outcomes[i].Refusal, new BetRefusal?[] { null, BetRefusal.BettingClosed });
                staked += outcomes[i].Taken ? 11_000 : 0;
                taken += outcomes[i].Taken ? 1 : 0;
                refused += outcomes[i].Taken ? 0 : 1;
            }

            Assert.Equal(staked, await world.EscrowAsync(round.Id, Ct) ?? 0);
            Assert.Equal(staked / 11_000 * 2, (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Count);
            Assert.Equal(0, await db.ScalarAsync<long>(
                $"SELECT count(*) FROM game.sunrong_bet AS b JOIN game.sunrong_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND (b.placed_at >= r.closes_at OR b.placed_at > r.closed_at)"));
            await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin + SunRongWorld.Schedule.Result, Ct);
            Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
            Assert.Equal(0, await world.EscrowAsync(round.Id, Ct) ?? 0);
        }

        // The race was run: it went both ways, or it proved nothing.
        Assert.True(taken > 0, $"taken {taken}, refused {refused}");
        Assert.True(refused > 0, $"taken {taken}, refused {refused}");
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>M6 under a race: two requests of one player at once read what it holds under its wallet's lock, in turn.</summary>
    [Fact]
    public async Task Two_requests_of_one_player_at_once_never_pass_the_cap_together()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(2_000_000_000, Ct);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var round = await world.OpenAsync(lease, Ct);

            var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(
                () => world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Red, 60_000_000)), Ct), Ct)));

            Assert.Single(outcomes, o => o.Taken);
            Assert.Single(outcomes, o => o.Refusal == BetRefusal.OverLimit);
            Assert.Equal(60_000_000, await world.EscrowAsync(round.Id, Ct));
            await world.CloseAndSettleAsync(lease, round.Id, SunRongWorld.On(Gem.White), Ct);
            await world.ShiftAsync(round.Id, SunRongWorld.Schedule.Result, Ct);
        }

        Assert.Equal(2_000_000_000 - (5 * 60_000_000), await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task One_request_sent_many_times_at_once_is_taken_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var request = SunRongWorld.Bet(player, round, (Gem.Blue, 9_000), (Gem.Yellow, 1_000));

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => world.Store.PlaceBetAsync(request, Ct), Ct)));

        Assert.All(outcomes, o => Assert.True(o.Taken));
        Assert.Single(outcomes, o => !o.AlreadyTaken);
        Assert.All(outcomes, o => Assert.Equal([(1, 1_000L), (5, 9_000L)], SunRongWorld.Sorted(o.Holding)));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
    }

    public static TheoryData<LedgerFaultPoint> EveryFaultPoint => new(Enum.GetValues<LedgerFaultPoint>());

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_in_a_bet_applies_nothing_and_the_same_request_again_applies_it_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var request = SunRongWorld.Bet(player, round, (Gem.Red, 7_000), (Gem.Purple, 3_000));
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.PlaceBetAsync(request, Ct));
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct) ?? 0);
        Assert.Empty(await world.Store.ReadRoundBetsAsync(round.Id, Ct));

        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.True(again.Taken && !again.AlreadyTaken);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
    }

    [Theory]
    [MemberData(nameof(EveryFaultPoint))]
    public async Task A_session_killed_in_the_settlement_applies_nothing_and_the_next_attempt_settles_once(LedgerFaultPoint point)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SunRongWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(SunRongWorld.Bet(player, round, (Gem.Pink, 1_000), (Gem.Blue, 2_000)), Ct);
        await world.CloseAsync(lease, round.Id, SunRongWorld.On(Gem.Pink), Ct);
        await world.ShiftAsync(round.Id, RoundSchedule.LongestSpin, Ct);
        var fault = new OneShotFault(point, async (connection, ct) => await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct));
        db.Ledger.FaultInjector = fault.InjectAsync;

        await Assert.ThrowsAnyAsync<Exception>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(fault.Fired, $"The ledger never reached {point}.");
        db.Ledger.FaultInjector = null;
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(SunRongRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.All(await world.Store.ReadPositionsAsync(round.Id, Ct), p => Assert.Null(p.Returned));

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // Pink returns 36 x the stake.
        Assert.Equal(97_000 + 36_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        await world.AssertBooksBalanceAsync();
    }
}
