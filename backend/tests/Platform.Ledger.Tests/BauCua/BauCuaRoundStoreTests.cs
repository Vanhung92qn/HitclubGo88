using Games.BauCua;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BauCua;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.BauCua;

/// <summary>
/// Bau Cua's rounds in the database (docs/THIET-KE-BAU-CUA.md §4.3-4.6): the three animals at the open, additive bets
/// taken whole and never twice, the close, a settlement against the house to the coin, voids, and the escrow brake; on
/// real PostgreSQL, through the runtime role, every money result read back from the ledger. Expected amounts are worked
/// out by hand from the classic odds (1/2/3 matching dice -> 2x/3x/4x), never by the code under test.
/// </summary>
public sealed class BauCuaRoundStoreTests(PostgresFixture fixture)
{
    private const int Deer = (int)Animal.Deer;
    private const int Gourd = (int)Animal.Gourd;
    private const int Rooster = (int)Animal.Rooster;
    private const int Fish = (int)Animal.Fish;
    private const int Crab = (int)Animal.Crab;
    private const int Shrimp = (int)Animal.Shrimp;

    // Deer shows twice (back 3x), crab once (back 2x), the other four lose.
    private static readonly Dice DeerDeerCrab = new(Animal.Deer, Animal.Deer, Animal.Crab);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Opening ----

    [Fact]
    public async Task A_round_opens_with_its_result_and_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, DeerDeerCrab, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(BauCuaRoundStatus.Open, round.Status);
        Assert.Equal(DeerDeerCrab, round.Dice);
        // Default schedule: 1 + 20 + 2 + 8 + 2 = 33 s a round; betting one second after the open.
        Assert.Equal(TimeSpan.FromSeconds(33), round.Times.Ends - round.Times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(1), round.Times.Betting - round.Times.Opens);
        Assert.Null(await world.Store.OpenAsync(lease, RoundSchedule.Default, BauCuaWorld.MinimumStake, DeerDeerCrab, BauCuaWorld.Cells, Ct));
    }

    [Fact]
    public async Task No_round_opens_while_the_switch_is_closed_or_without_the_lease()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var strangerLease = new BauCuaLease("host-x", Guid.NewGuid(), lease.Epoch + 99);
        Assert.Null(await world.Store.OpenAsync(strangerLease, RoundSchedule.Default, BauCuaWorld.MinimumStake, DeerDeerCrab, BauCuaWorld.Cells, Ct));

        await new GameSwitchStore(db.App).SetAsync(BauCuaWorld.GameId, open: false, "the tests", "closed", Ct);
        Assert.Null(await world.Store.OpenAsync(lease, RoundSchedule.Default, BauCuaWorld.MinimumStake, DeerDeerCrab, BauCuaWorld.Cells, Ct));
    }

    // ---- Bets (additive) ----

    [Fact]
    public async Task A_request_is_taken_whole_its_money_held_in_escrow_and_answered_with_the_players_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var request = BauCuaWorld.Request(player, 1, (Deer, 10_000), (Crab, 2_000));

        var outcome = await world.BetAsync(round.Id, Ct, request);

        var answer = outcome.Answers[request.RequestId];
        Assert.Equal(BauCuaBetFate.Taken, answer.Fate);
        Assert.Equal(new Dictionary<int, long> { [Deer] = 10_000, [Crab] = 2_000 }, answer.Stakes);
        Assert.Equal(88_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(12_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(new Dictionary<int, long> { [Deer] = 10_000, [Crab] = 2_000 }, await world.Store.ReadGateTotalsAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Additive_requests_on_a_gate_stack_up_each_adding_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        // Three chips on Deer across two batches: 5,000 + 5,000, then 10,000 — Deer holds 20,000.
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 5_000)), BauCuaWorld.Request(player, 2, (Deer, 5_000)));
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 3, (Deer, 10_000)));

        Assert.Equal(new Dictionary<int, long> { [Deer] = 20_000 }, (await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct)).Stakes);
        Assert.Equal(80_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(20_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_resent_request_is_answered_from_the_round_and_never_taken_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 7, (Shrimp, 10_000)));

        // The client resends idx 7 (no answer reached it): a new request id, a new batch, the same (round, player, idx).
        var resent = BauCuaWorld.Request(player, 7, (Shrimp, 10_000));
        var again = await world.BetAsync(round.Id, Ct, resent);

        Assert.Equal(BauCuaBetFate.AlreadyTaken, again.Answers[resent.RequestId].Fate);
        Assert.Equal(new Dictionary<int, long> { [Shrimp] = 10_000 }, again.Answers[resent.RequestId].Stakes);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Refused_requests_move_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, DeerDeerCrab, Ct);
        var rich = await world.Players.PlayerAsync(50_000_000, Ct);
        var poor = await world.Players.PlayerAsync(5_000, Ct);
        var gone = await world.Players.PlayerAsync(100_000, Ct);
        await world.Players.RevokeAsync(gone.LoginId, Ct);

        // Phase 0: betting has not started.
        var early = BauCuaWorld.Request(rich, 1, (Deer, 1_000));
        Assert.Equal(BetRefusal.BettingClosed, (await world.BetAsync(round.Id, Ct, early)).Answers[early.RequestId].Refusal);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(2), Ct);
        var overLimit = BauCuaWorld.Request(rich, 2, (Deer, 100_000_001));
        var tooPoor = BauCuaWorld.Request(poor, 1, (Deer, 4_000), (Crab, 2_000));
        var ended = BauCuaWorld.Request(gone, 1, (Deer, 1_000));
        var outcome = await world.BetAsync(round.Id, Ct, overLimit, tooPoor, ended);

        Assert.Equal(BetRefusal.OverLimit, outcome.Answers[overLimit.RequestId].Refusal);
        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Answers[tooPoor.RequestId].Refusal);
        Assert.Equal(BetRefusal.SessionEnded, outcome.Answers[ended.RequestId].Refusal);
        Assert.Equal(50_000_000, await world.BalanceAsync(rich.Main, Ct));
        Assert.Equal(5_000, await world.BalanceAsync(poor.Main, Ct));
        // The escrow account is opened before the batch's transaction: it holds nothing.
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Every_answer_of_a_posted_batch_carries_the_balance_it_left_and_a_fate_read_carries_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var taken = BauCuaWorld.Request(player, 1, (Deer, 30_000));

        var posted = await world.BetAsync(round.Id, Ct, taken);
        Assert.Equal(70_000, posted.Answers[taken.RequestId].Balance);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        var read = await world.Store.ReadBetBatchFateAsync(BauCuaWorld.Batch(round.Id, taken), Ct);
        Assert.Null(read!.Answers[taken.RequestId].Balance);
        Assert.Equal(BauCuaBetFate.Taken, read.Answers[taken.RequestId].Fate);
    }

    // ---- Close, settlement, void ----

    [Fact]
    public async Task A_round_closes_only_at_its_time_and_takes_no_bet_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        Assert.False(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        var late = BauCuaWorld.Request(player, 1, (Deer, 1_000));
        Assert.Equal(BetRefusal.BettingClosed, (await world.BetAsync(round.Id, Ct, late)).Answers[late.RequestId].Refusal);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task The_settlement_pays_each_winning_stake_its_rate_and_the_house_balances_the_round_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            BauCuaWorld.Request(a, 1, (Deer, 10_000), (Gourd, 5_000)),
            BauCuaWorld.Request(b, 1, (Crab, 2_000), (Shrimp, 3_000)),
            BauCuaWorld.Request(c, 1, (Rooster, 1_000)));
        var houseBefore = await world.HouseCapitalAsync();

        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // A: Deer 10,000 x 3 = 30,000 back, Gourd lost: 100,000 - 15,000 + 30,000.
        Assert.Equal(115_000, await world.BalanceAsync(a.Main, Ct));
        // B: Crab 2,000 x 2 = 4,000 back, Shrimp lost: 100,000 - 5,000 + 4,000.
        Assert.Equal(99_000, await world.BalanceAsync(b.Main, Ct));
        // C: Rooster lost.
        Assert.Equal(99_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // Staked 21,000, paid 34,000: the house is 13,000 down.
        Assert.Equal(houseBefore - 13_000, await world.HouseCapitalAsync());
        Assert.Equal(34_000L, await db.ScalarAsync<long>($"SELECT sum(returned)::bigint FROM game.baucua_round_player WHERE round_id = {round.Id}"));
        Assert.Equal(BauCuaRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);

        // Asked again (an answer that never came back): the ledger finds the settlement's key applied — done, paid once.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(115_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(houseBefore - 13_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_round_the_house_wins_pays_the_house_and_a_round_nobody_bet_in_settles_without_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        // Gourd shows on no die: the house keeps the stake.
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Gourd, 30_000)));
        var houseBefore = await world.HouseCapitalAsync();

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(70_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(houseBefore + 30_000, await world.HouseCapitalAsync());

        // The next round opens once this one has ended; nobody bets; it settles with no ledger transaction.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var empty = await world.BettingAsync(lease, new Dice(Animal.Shrimp, Animal.Shrimp, Animal.Shrimp), Ct);
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(22), Ct);
        Assert.True(await world.Store.CloseAsync(lease, empty.Id, Ct));
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(10), Ct);
        Assert.True(await world.Store.SettleAsync(lease, empty.Id, Ct));
        Assert.Null(await world.EscrowAsync(empty.Id, Ct));
    }

    [Fact]
    public async Task A_round_frozen_before_its_close_is_refunded_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 10_000), (Crab, 5_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(BauCuaRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        // Tamper: bump the position's stake (owner, triggers off) so the positions no longer match the escrow.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bump = new NpgsqlCommand($"UPDATE game.baucua_round_player SET stake = stake + 1 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<BauCuaEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(BauCuaRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// A round's result — its three dice and 2012's four cells — changes only in its close (status 1 -> 2), whatever lays it: the
    /// drawn dice, the admin's set result, auto-lose, a pop's cells; over positions or none (V046, V640). While the round is open it
    /// never changes, and once closed never again — not at its settlement either.
    /// </summary>
    [Fact]
    public async Task A_result_changes_only_in_the_close_and_never_once_the_round_is_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Crab, 1_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(22), Ct);

        // Open: never.
        await AssertRefusedAsync(db, round.Id, "die1 = 4, die2 = 4, die3 = 4");
        await AssertRefusedAsync(db, round.Id, "reel1 = 4");

        // At its close: any result, a position in the round all the same.
        await ExecuteAsAppAsync(
            db, $"UPDATE game.baucua_round SET status = 2, closed_at = clock_timestamp(), die1 = 4, die2 = 4, die3 = 4, reel1 = 4, reel2 = 4, reel3 = 4, reel4 = 4 WHERE id = {round.Id}");
        var laid = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(
            (new Dice(Animal.Crab, Animal.Crab, Animal.Crab), (BauCuaReels?)new BauCuaReels(Animal.Crab, Animal.Crab, Animal.Crab, Animal.Crab)),
            (laid.Dice, laid.Reels));

        // Closed: never again, not at its settlement either.
        await AssertRefusedAsync(db, round.Id, "die1 = 0, die2 = 0, die3 = 0");
        await AssertRefusedAsync(db, round.Id, "status = 3, settled_at = clock_timestamp(), die1 = 0, die2 = 0, die3 = 0, reel1 = 0, reel2 = 0, reel3 = 0, reel4 = 0");
    }

    // ---- Reads ----

    /// <summary>What the table is told was bet since its last look (OTHERS_BET): the round's bets above an id, in their order.</summary>
    [Fact]
    public async Task The_bets_after_one_are_read_in_their_order_and_only_the_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BauCuaWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), DeerDeerCrab, Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 1, (Deer, 1_000)));
        var seen = await world.Store.ReadBetsAfterAsync(round.Id, 0, Ct);
        // One request on two gates is two bets; the player's next request on Deer ADDS a bet of its own.
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(other, 1, (Gourd, 4_000), (Crab, 2_000)));
        await world.BetAsync(round.Id, Ct, BauCuaWorld.Request(player, 2, (Deer, 3_000)));

        var since = await world.Store.ReadBetsAfterAsync(round.Id, seen[^1].BetId, Ct);

        Assert.Equal([(player.Id, Deer, 1_000L)], seen.Select(b => (b.PlayerId, b.GateId, b.Amount)));
        Assert.Equal([(other.Id, Gourd, 4_000L), (other.Id, Crab, 2_000L), (player.Id, Deer, 3_000L)], since.Select(b => (b.PlayerId, b.GateId, b.Amount)));
        Assert.True(since.Zip(since.Skip(1)).All(pair => pair.First.BetId < pair.Second.BetId));
        Assert.Equal(seen.Concat(since), await world.Store.ReadRoundBetsAsync(round.Id, Ct));
        Assert.Empty(await world.Store.ReadBetsAfterAsync(round.Id, since[^1].BetId, Ct));
        Assert.Empty(await world.Store.ReadBetsAfterAsync(round.Id + 1, 0, Ct));
    }

    private static async Task AssertRefusedAsync(TestDatabase db, long roundId, string set)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsAppAsync(db, $"UPDATE game.baucua_round SET {set} WHERE id = {roundId}"));
        Assert.True(refused.SqlState is "GAM01" or "GAM02", refused.SqlState);
    }

    private static async Task ExecuteAsAppAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
