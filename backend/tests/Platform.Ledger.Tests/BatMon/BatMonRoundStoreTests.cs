using System.Collections.Concurrent;
using Games.BatMon;
using Microsoft.Extensions.Logging;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Ledger;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BatMon;

/// <summary>
/// Bát Môn's rounds in the database (docs/cong/go88/HOP-DONG-BAT-MON.md §4, §5, §8): a request taken or refused whole and never twice,
/// the close that draws the X2 cells and the outcome — and the set result, the jackpot and auto-lose in it, in that order —, a settlement
/// against the house to the coin, voids, the escrow brake, a close racing requests; on real PostgreSQL, through the runtime role, every
/// money result read back from the ledger. Expected amounts are worked out by hand from the contract's table (stake × (1 + count)), never
/// by the code under test.
/// </summary>
public sealed class BatMonRoundStoreTests(PostgresFixture fixture)
{
    private const long Funds = 100_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_round_opens_with_no_draw_on_the_games_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal(1, round.Counter);
        Assert.Equal(BatMonRoundStatus.Open, round.Status);
        Assert.Null(round.Outcome);
        Assert.Null(round.Bonus);
        Assert.False(round.Steered || round.Jackpot);
        Assert.Equal(TimeSpan.FromSeconds(22), round.ClosesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(25), round.SettlesAt - round.OpensAt);
        Assert.Equal(TimeSpan.FromSeconds(43), round.EndsAt - round.OpensAt);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        Assert.Equal(round, await world.Store.ReadLatestRoundAsync(Ct));
    }

    [Fact]
    public async Task A_closed_switch_or_a_lease_not_held_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await new GameSwitchStore(db.App).SetAsync(BatMonWorld.GameId, open: false, "the tests", "closed", Ct);

        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await new GameSwitchStore(db.App).SetAsync(BatMonWorld.GameId, open: true, "the tests", "open", Ct);
        Assert.Null(await world.Store.OpenAsync(lease with { Epoch = lease.Epoch + 1 }, Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, Ct));
    }

    /// <summary>The next sid is the last + 1 (the client's "Đặt lại" needs it), and only once the last round is done and its end has come.</summary>
    [Fact]
    public async Task The_next_round_is_numbered_one_more_and_opens_only_once_the_last_is_settled_and_its_end_has_come()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var first = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, first.Id, Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));
        await world.SettleAsync(lease, first.Id, Ct);
        Assert.Null(await world.Store.OpenAsync(lease, Ct));

        await world.ShiftAsync(first.Id, TimeSpan.FromSeconds(18), Ct);
        var second = await world.OpenAsync(lease, Ct);

        Assert.Equal(first.Counter + 1, second.Counter);
    }

    /// <summary>
    /// The X2 cells and the outcome exist from the close on, never before: one cell on each wheel each, the outcome never the jackpot's
    /// pattern without a pop, and the round's end where it was.
    /// </summary>
    [Fact]
    public async Task The_close_draws_the_X2_cells_and_a_fair_outcome_only_at_its_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.False((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
        var open = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Null(open.Outcome);
        Assert.Null(open.Bonus);

        var close = await world.CloseAsync(lease, round.Id, Ct);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;

        Assert.Equal(BatMonRoundStatus.Closed, closed.Status);
        Assert.Equal(close.Outcome, closed.Outcome);
        Assert.Equal(close.Bonus, closed.Bonus);
        Assert.False(closed.Outcome!.IsJackpotPattern);
        Assert.Equal(4, closed.Bonus!.Cells.Count);
        Assert.Null(close.Lever);
        Assert.Null(close.Jackpot);
        Assert.False(closed.Steered || closed.Jackpot);
        Assert.Equal(TimeSpan.FromSeconds(43), closed.EndsAt - closed.OpensAt);
        Assert.False((await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed);
    }

    /// <summary>
    /// Outcome gates [1, 1, 2, 3], X2 on gate 1 of wheel 0 and gate 0 of the others. A: 10,000 on gate 1 — wheel 0 on its X2 cell counts 2,
    /// wheel 1 counts 1: × (1 + 3) = 40,000 —, 5,000 on gate 5 — no wheel: 0. B: 3,000 on gate 2 — wheel 2, no X2: × 2 = 6,000. Staked
    /// 18,000, paid 46,000: the house pays 28,000.
    /// </summary>
    [Fact]
    public async Task Bets_return_their_stake_times_one_plus_the_count_to_the_coin_and_the_round_balances()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (1, 10_000), (5, 5_000));
        await world.TakeAsync(round.Id, b, Ct, (2, 3_000));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, [1, 1, 2, 3], [1, 0, 0, 0], Ct);

        Assert.Equal(Funds - 15_000 + 40_000, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 3_000 + 6_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(house - 28_000, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal((40_000L, 6_000L), (await world.ReturnedAsync(round.Id, a), await world.ReturnedAsync(round.Id, b)));
        Assert.Equal(BatMonRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal(40_000, returns[a.Id]);
        Assert.Equal(6_000, returns[b.Id]);
    }

    [Fact]
    public async Task A_losing_round_gives_every_stake_to_the_house_and_is_settled_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (7, 2_000));
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleOnAsync(lease, round.Id, [0, 0, 0, 1], [7, 7, 7, 7], Ct);

        // Sent again, the settlement meets its own key: "already applied", and nothing moves. A void of a settled round is no transition.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(Funds - 2_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house + 2_000, await world.HouseCapitalAsync());
        Assert.Equal(0L, await world.ReturnedAsync(round.Id, player));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BatMonRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.Settle}"));
    }

    /// <summary>
    /// A request is taken or refused whole (contract §5): a 6010 whose one gate would pass its limit takes none of its gates; what a player
    /// holds on a gate across requests stays within 100,000,000; the answer says what the player holds on each gate after.
    /// </summary>
    [Fact]
    public async Task A_request_is_taken_whole_or_refused_whole_and_a_gate_holds_at_most_its_limit()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);

        var first = await world.TakeAsync(round.Id, player, Ct, (3, 99_000_000));
        var over = await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, (3, 2_000_000), (4, 1_000)), Ct);
        var fits = await world.TakeAsync(round.Id, player, Ct, (4, 1_000), (3, 1_000_000));

        Assert.Equal([0, 0, 0, 99_000_000L, 0, 0, 0, 0], first.Holding);
        Assert.Equal((BatMonBetVerdict.Refused, BetRefusal.OverLimit), (over.Verdict, over.Refusal!.Value));
        Assert.Equal([0, 0, 0, 100_000_000L, 1_000, 0, 0, 0], fits.Holding);
        Assert.Equal([3, 4], fits.Bets.Select(bet => bet.Gate));
        Assert.Equal(300_000_000 - 100_001_000, fits.Balance);
        Assert.Equal(300_000_000 - 100_001_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(100_001_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(100_001_000, await world.PositionAsync(round.Id, player));
        Assert.Equal([0, 0, 0, 100_000_000L, 1_000, 0, 0, 0], await world.Store.ReadHoldingAsync(round.Id, player.Id, Ct));
        var table = await world.Store.ReadTableAsync(round.Id, Ct);
        Assert.Equal([0, 0, 0, 100_000_000L, 1_000, 0, 0, 0], table.Gates);
        Assert.Equal(1, table.Players);
    }

    [Theory]
    [InlineData(999, -1, BetRefusal.BelowMinimum)]
    [InlineData(1_000, 1, BetRefusal.Malformed)]
    [InlineData(100_000_001, -1, BetRefusal.Malformed)]
    [InlineData(1_000, 8, BetRefusal.Malformed)]
    public async Task A_request_out_of_shape_is_refused_before_anything_is_read(long amount, int secondGate, BetRefusal refusal)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(300_000_000, Ct);
        (int, long)[] stakes = secondGate < 0 ? [(1, amount)] : [(1, amount), (secondGate, 1_000)];

        var outcome = await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, stakes), Ct);

        Assert.Equal((BatMonBetVerdict.Refused, refusal), (outcome.Verdict, outcome.Refusal!.Value));
        Assert.Null(await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(300_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_request_is_taken_once_under_its_id_and_a_resend_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = BatMonWorld.Request(round.Id, player, (6, 7_000), (0, 2_000));

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.Equal(BatMonBetVerdict.Taken, first.Verdict);
        Assert.Equal(BatMonBetVerdict.AlreadyTaken, again.Verdict);
        Assert.Equal(first.Bets, again.Bets);
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(9_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(9_000, await world.PositionAsync(round.Id, player));

        // The same request id for other stakes: one key for two requests swallows one of them — refused loudly.
        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => world.Store.PlaceBetAsync(request with { Stakes = [new BetStake(6, 8_000), new BetStake(0, 2_000)] }, Ct));
        Assert.Equal(Funds - 9_000, await world.BalanceAsync(player.Main, Ct));
    }

    /// <summary>
    /// Resent after its round closed (CLAUDE.md rule 10), a request an earlier attempt took is those bets — never "refused" while its coins
    /// sit in the escrow; one no attempt took is refused by the ledger's own look, under the round's lock.
    /// </summary>
    [Fact]
    public async Task A_request_resent_after_its_round_closed_is_the_bets_its_first_attempt_took()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var request = BatMonWorld.Request(round.Id, player, (2, 3_000));
        var first = await world.Store.PlaceBetAsync(request, Ct);
        await world.CloseAsync(lease, round.Id, Ct);

        var again = await world.Store.PlaceBetAgainAsync(request, Ct);
        var untaken = await world.Store.PlaceBetAgainAsync(request with { RequestId = Guid.NewGuid() }, Ct);
        var fresh = await world.Store.PlaceBetAsync(request with { RequestId = Guid.NewGuid() }, Ct);

        Assert.Equal((BatMonBetVerdict.AlreadyTaken, first.Bets[0].Id), (again.Verdict, again.Bets[0].Id));
        Assert.Equal((BatMonBetVerdict.Refused, BetRefusal.BettingClosed), (untaken.Verdict, untaken.Refusal!.Value));
        Assert.Equal((BatMonBetVerdict.Refused, BetRefusal.BettingClosed), (fresh.Verdict, fresh.Refusal!.Value));
        Assert.Equal(Funds - 3_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(3_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.batmon_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_request_the_balance_does_not_cover_or_from_a_login_not_the_players_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        var other = await world.Players.PlayerAsync(Funds, Ct);

        var poor = await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, (0, 60_000), (1, 50_000)), Ct);
        var stranger = await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, (0, 1_000)) with { LoginId = other.LoginId }, Ct);

        Assert.Equal((BatMonBetVerdict.Refused, BetRefusal.InsufficientFunds, Funds), (poor.Verdict, poor.Refusal!.Value, poor.Balance!.Value));
        Assert.Equal((BatMonBetVerdict.Refused, BetRefusal.SessionEnded), (stranger.Verdict, stranger.Refusal!.Value));
        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.batmon_bet WHERE round_id = {round.Id}"));
    }

    [Fact]
    public async Task A_frozen_round_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (0, 4_000), (7, 1_000));
        await world.TakeAsync(round.Id, b, Ct, (3, 2_000));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var refused = await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, a, (1, 1_000)), Ct);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(BetRefusal.BettingClosed, refused.Refusal);
        Assert.Equal(Funds, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.BatMonRound} AND reference_id = {round.Id} AND kind = {(short)TransactionKind.VoidRefund}"));
        var voided = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(BatMonRoundStatus.Voided, voided.Status);
        Assert.Null(voided.Outcome);
        Assert.Null(voided.Bonus);
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_drawn_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (5, 6_000));
        // The close time passes with nobody there; the next host takes the lease after it.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(23), Ct);
        await world.ExpireLeaseAsync(Ct);
        await db.ScalarAsync<int>($"SELECT 1 FROM game.batmon_round WHERE id = {round.Id}");
        var next = await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(next);

        Assert.False((await world.Store.CloseAsync(next, round.Id, JackpotClose.Nothing, Ct)).Closed);
        Assert.True(await world.Store.FreezeMissedCloseAsync(next, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(next, round.Id, Ct));

        Assert.Equal(Funds, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(BatMonRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// The two brakes of a settlement, each alone: a bet the escrow never received (the bets and the positions agree on it), and a bet the
    /// positions do not count (the escrow holds what the positions say). Either stops the settlement before a coin moves.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_escrow_or_positions_that_do_not_hold_the_bets_stop_the_settlement_and_nothing_is_paid(bool positionCountsIt)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (1, 10_000));
        await world.CloseAsync(lease, round.Id, Ct);
        await world.LayAsync(round.Id, [1, 1, 1, 0], [1, 1, 1, 1], Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(3), Ct);

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        {
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var bet = new NpgsqlCommand(
                $"""
                INSERT INTO game.batmon_bet (request_id, round_id, player_id, login_id, gate, amount)
                VALUES (gen_random_uuid(), {round.Id}, {player.Id}, {player.LoginId}, 2, 1000)
                """,
                connection,
                transaction))
            {
                Assert.Equal(1, await bet.ExecuteNonQueryAsync(Ct));
            }

            if (positionCountsIt)
            {
                await using var bump = new NpgsqlCommand($"UPDATE game.batmon_round_player SET stake = stake + 1000 WHERE round_id = {round.Id}", connection, transaction);
                Assert.Equal(1, await bump.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<BatMonEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(BatMonRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    /// <summary>
    /// Requests racing the close: four players bet 1,000 again and again while the close time comes (a second away) and the close runs.
    /// Whatever wins each race, a request is either in the round and the escrow — placed before the round froze — or refused with nothing
    /// moved; the race must have been run (requests taken AND refused).
    /// </summary>
    [Fact]
    public async Task Requests_racing_the_close_are_in_the_round_or_moved_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var players = new List<TestPlayer>();
        for (var i = 0; i < 4; i++)
        {
            players.Add(await world.Players.PlayerAsync(Funds * 10, Ct));
        }

        var left = await db.ScalarAsync<double>(
            $"SELECT extract(epoch FROM closes_at - clock_timestamp())::float8 FROM game.batmon_round WHERE id = {round.Id}");
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(left) - TimeSpan.FromSeconds(1), Ct);

        var outcomes = new ConcurrentBag<(TestPlayer Player, BatMonBetOutcome Outcome)>();
        var closed = false;
        async Task BetAsync(TestPlayer player)
        {
            var gate = players.IndexOf(player);
            while (!Volatile.Read(ref closed))
            {
                outcomes.Add((player, await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, (gate, 1_000)), Ct)));
            }

            // One more once the close is in: it can only be refused.
            outcomes.Add((player, await world.Store.PlaceBetAsync(BatMonWorld.Request(round.Id, player, (gate, 1_000)), Ct)));
        }

        async Task CloseAsync()
        {
            while (!(await world.Store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct)).Closed)
            {
                await Task.Delay(10, Ct);
            }

            Volatile.Write(ref closed, true);
        }

        await Task.WhenAll(players.Select(BetAsync).Append(CloseAsync()).ToList());

        var taken = outcomes.Where(o => o.Outcome.Verdict == BatMonBetVerdict.Taken).ToList();
        var refused = outcomes.Where(o => o.Outcome.Verdict == BatMonBetVerdict.Refused).ToList();
        Assert.NotEmpty(taken);
        Assert.NotEmpty(refused);
        Assert.Equal(outcomes.Count, taken.Count + refused.Count);
        Assert.All(refused, o => Assert.Equal(BetRefusal.BettingClosed, o.Outcome.Refusal));
        Assert.Equal(taken.Count * 1_000L, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.batmon_bet AS b JOIN game.batmon_round AS r ON r.id = b.round_id WHERE r.id = {round.Id} AND b.placed_at > r.closed_at"));
        foreach (var player in players)
        {
            var count = taken.Count(o => o.Player == player);
            Assert.Equal(Funds * 10 - count * 1_000L, await world.BalanceAsync(player.Main, Ct));
            Assert.Equal(count * 1_000L, await world.PositionAsync(round.Id, player));
        }

        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    /// <summary>The set result lays its four gates, marks the round, is used once; the X2 cells are still drawn (the lead, 2026-12-17).</summary>
    [Fact]
    public async Task A_set_result_lays_its_outcome_marks_the_round_and_is_used_once_with_the_X2_still_drawn()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var set = await world.SetResultAsync(1, 2, 3, 4);
        var round = await world.OpenAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(Outcome.Of([1, 2, 3, 4]), close.Outcome);
        Assert.Equal(BatMonLever.SetResult, close.Lever);
        Assert.NotNull(close.Bonus);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.True(closed.Steered);
        Assert.Equal(close.Bonus, closed.Bonus);
        Assert.Equal($"2/{round.Id}", await db.ScalarAsync<string>($"SELECT status || '/' || applied_round_id FROM game.batmon_result_override WHERE id = {set}"));

        await world.SettleAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(18), Ct);
        var next = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.CloseAsync(lease, next.Id, Ct)).Lever);
    }

    [Fact]
    public async Task A_set_result_waits_while_public_sign_up_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var set = await world.SetResultAsync(1, 2, 3, 4);
        var round = await world.OpenAsync(lease, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Lever);
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.batmon_result_override WHERE id = {set}"));
    }

    /// <summary>
    /// Auto-lose at full strength lays, of every fair outcome, one the house keeps the most on — given the X2 cells the close drew: worked
    /// out here over all 4,088 with the contract's formula, not with the code under test. The bets cover the eight gates, so every outcome
    /// pays and the X2 cells decide which pays least; a store that weighed the round with other X2 cells would still lay a least outcome
    /// in about 56 % of rounds by chance (measured by simulation), so twelve rounds bring that under 0.1 %.
    /// </summary>
    [Fact]
    public async Task Auto_lose_at_full_strength_lays_an_outcome_the_house_keeps_the_most_on_given_the_X2_cells()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var player = await world.Players.PlayerAsync(100_000_000, Ct);
        (int Gate, long Amount)[] bets = [(0, 1_000), (1, 1_000), (2, 100_000), (3, 100_000), (4, 100_000), (5, 100_000), (6, 100_000), (7, 100_000)];

        for (var i = 0; i < 12; i++)
        {
            var round = await world.OpenAsync(lease, Ct);
            await world.TakeAsync(round.Id, player, Ct, bets);

            var close = await world.CloseAsync(lease, round.Id, Ct);

            Assert.Equal(BatMonLever.AutoLose, close.Lever);
            Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
            Assert.False(close.Outcome!.IsJackpotPattern);
            var bonus = close.Bonus!.Gates;
            long Paid(IReadOnlyList<int> gates) => bets.Sum(bet =>
            {
                var count = Enumerable.Range(0, 4).Sum(wheel => gates[wheel] != bet.Gate ? 0 : bonus[wheel] == bet.Gate ? 2 : 1);
                return count == 0 ? 0 : bet.Amount * (1 + count);
            });
            var least = long.MaxValue;
            for (var code = 0; code < 4_096; code++)
            {
                int[] gates = [code / 512, code / 64 % 8, code / 8 % 8, code % 8];
                if (gates.Distinct().Count() > 1)
                {
                    least = Math.Min(least, Paid(gates));
                }
            }

            Assert.Equal(least, Paid(close.Outcome.Gates));
            await world.SettleAsync(lease, round.Id, Ct);
            await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(18), Ct);
        }
    }

    [Fact]
    public async Task Auto_lose_off_or_with_no_bet_keeps_the_fair_draw()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var empty = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.CloseAsync(lease, empty.Id, Ct)).Lever);
        await world.SettleAsync(lease, empty.Id, Ct);
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(18), Ct);

        await world.ArmAutoLoseAsync(0, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, (await world.Players.PlayerAsync(Funds, Ct)), Ct, (1, 1_000));

        Assert.Null((await world.CloseAsync(lease, round.Id, Ct)).Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
    }

    [Fact]
    public async Task Levers_that_cannot_be_read_close_the_round_on_a_fair_draw_and_say_so()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        await world.ArmAutoLoseAsync(100, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (1, 10_000));
        await using (var revoke = db.Admin.CreateCommand("REVOKE SELECT ON game.result_control FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        var logger = new RecordingLogger<BatMonRoundStore>();
        var store = new BatMonRoundStore(db.App, db.Ledger, TimeProvider.System, BatMonWorld.SignUpClosed, logger);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(23), Ct);
        var close = await store.CloseAsync(lease, round.Id, JackpotClose.Nothing, Ct);

        Assert.True(close.Closed);
        Assert.Null(close.Lever);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Steered);
        var line = Assert.Single(logger.Records);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, Assert.IsType<PostgresException>(line.Exception).SqlState);
        Assert.Contains($"round {round.Id}: the database refused a lever ({PostgresErrorCodes.InsufficientPrivilege})", line.Message, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The jackpot (docs/THIET-KE-HU.md, model A version 2; contract §8.4)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A pops on gate 3 over A (30,000) and B (10,000) there and C (20,000) on gate 5. The pool at the close: 50,000,000 + 1 % of 60,000 =
    /// 50,000,600, shared 3 : 1 — 37,500,450 and 12,500,150 —, then back to its seed. The outcome is gate 3 on every wheel; with the X2 laid
    /// on wheel 0's gate 3, a bet on 3 counts 5: A gets back 180,000, B 60,000, C nothing. The shares are paid in a transfer of their own
    /// before the settlement, and the round ends 5 s later.
    /// </summary>
    [Fact]
    public async Task A_pop_lays_the_pattern_on_its_gate_shares_the_pool_by_the_stakes_there_and_pays_the_shares_before_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var a = await world.Players.PlayerAsync(Funds, Ct);
        var b = await world.Players.PlayerAsync(Funds, Ct);
        var c = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, a, Ct, (3, 30_000));
        await world.TakeAsync(round.Id, b, Ct, (3, 10_000));
        await world.TakeAsync(round.Id, c, Ct, (5, 20_000));
        var ask = await world.AskAsync(3, Ct);
        Assert.True(ask.Stands, ask.Refusal);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.True(close.Popped);
        Assert.Null(close.Lever);
        Assert.Equal(Outcome.Jackpot(3), close.Outcome);
        Assert.Equal(50_000_600, close.Jackpot!.Amount);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.True(closed.Jackpot);
        Assert.False(closed.Steered);
        Assert.Equal(TimeSpan.FromSeconds(48), closed.EndsAt - closed.OpensAt);
        Assert.Equal(50_000_000, await world.PoolAsync());
        Assert.Equal(
            $"{a.Id}:30000:37500450:true,{b.Id}:10000:12500150:true",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY won DESC) FROM game.jackpot_share WHERE pop_id = {close.Jackpot.Id}"));

        await world.LayAsync(round.Id, [3, 3, 3, 3], [3, 0, 0, 0], Ct);
        await world.SettleAsync(lease, round.Id, Ct);

        Assert.Equal(Funds - 30_000 + 180_000 + 37_500_450, await world.BalanceAsync(a.Main, Ct));
        Assert.Equal(Funds - 10_000 + 60_000 + 12_500_150, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(Funds - 20_000, await world.BalanceAsync(c.Main, Ct));
        var returns = await world.Store.ReadReturnsAsync(round.Id, Ct);
        Assert.Equal((180_000L + 37_500_450, 60_000L + 12_500_150, 0L), (returns[a.Id], returns[b.Id], returns[c.Id]));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop} AND reference_id = {close.Jackpot.Id}"));
        Assert.True(await db.ScalarAsync<bool>(
            $"""
            SELECT (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {close.Jackpot.Id})
                 < (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = {LedgerReferenceKind.BatMonRound} AND t.reference_id = {round.Id} AND t.kind = {(short)TransactionKind.Settle})
            """));
    }

    /// <summary>
    /// What the virtual table showed goes into the pool and its names share a pop — shown, never paid (contract §8.5; docs/THIET-KE-HU.md model A).
    /// A wallet stakes 30,000 on gate 3 where two names show 60,000 and 10,000, and names show 900,000 elsewhere: the pool pops at 50,000,000
    /// + 1 % of 1,000,000 = 50,010,000, by 30 : 60 : 10 — 15,003,000 to the player, 30,006,000 and 5,001,000 to the names. The ledger moves for
    /// the player alone, once although the settlement is asked twice; the names have no account, no bet, no position.
    /// </summary>
    [Fact]
    public async Task Names_the_virtual_table_showed_grow_the_pool_and_share_a_pop_and_the_ledger_pays_the_player_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 30_000));
        Assert.True((await world.AskAsync(3, Ct)).Stands);
        const long first = 9_000_001, second = 9_000_002;
        var shown = new JackpotClose(970_000, new Dictionary<int, IReadOnlyList<JackpotStake>>
        {
            [3] = [new JackpotStake(first, "guest one", 60_000), new JackpotStake(second, "guest two", 10_000)],
            [5] = [new JackpotStake(first, "guest one", 900_000)],
        });

        var close = await world.CloseAsync(lease, round.Id, shown, Ct);

        Assert.True(close.Popped);
        Assert.Equal(50_010_000, close.Jackpot!.Amount);
        Assert.Equal(
            $"{first}:60000:30006000:false,{player.Id}:30000:15003000:true,{second}:10000:5001000:false",
            await db.ScalarAsync<string>($"SELECT string_agg(player_id || ':' || stake || ':' || won || ':' || wallet, ',' ORDER BY won DESC) FROM game.jackpot_share WHERE pop_id = {close.Jackpot.Id}"));

        await world.LayAsync(round.Id, [3, 3, 3, 3], [0, 0, 0, 0], Ct);
        await world.SettleAsync(lease, round.Id, Ct);
        // Sent again it meets its own keys: "already applied", and nothing moves (the balances below).
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(Funds - 30_000 + (5 * 30_000) + 15_003_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(15_003_000L, await db.ScalarAsync<long>(
            $"SELECT sum(e.amount)::bigint FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id WHERE t.reference_kind = {LedgerReferenceKind.JackpotPop} AND t.reference_id = {close.Jackpot.Id} AND e.amount > 0"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE owner_id IN ({first}, {second}) AND kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.batmon_round_player WHERE round_id = {round.Id}"));
        Assert.Equal((5 * 30_000L) + 15_003_000, Assert.Single(await world.Store.ReadReturnsAsync(round.Id, Ct)).Value);
    }

    /// <summary>
    /// A host that cannot say who the virtual table showed (its first seconds) decides no ask: shared then, the whole pool would be the wallets'.
    /// The round closes on a fair result, the pool stands, and the next close cancels the ask.
    /// </summary>
    [Fact]
    public async Task A_close_that_cannot_say_who_was_shown_pops_nothing_and_the_next_one_cancels_the_ask()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (3, 30_000));
        Assert.True((await world.AskAsync(3, Ct)).Stands);

        var close = await world.CloseAsync(lease, round.Id, shown: null, Ct);

        Assert.Null(close.Jackpot);
        Assert.False(close.Popped);
        Assert.Equal(50_000_000L, await db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {BatMonGame.GameId}"));
        await world.SettleAsync(lease, round.Id, Ct);
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.JackpotPop}"));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(60), Ct);
        var next = await world.OpenAsync(lease, Ct);
        await world.CloseAsync(lease, next.Id, Ct);
        Assert.Equal((short)JackpotPopStatus.Cancelled, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE round_id = {round.Id}"));
    }

    /// <summary>The set result comes first (contract §8.3): a pop asked of a round a result was then set for is cancelled at its close.</summary>
    [Fact]
    public async Task A_result_set_after_the_ask_wins_and_the_ask_is_cancelled_at_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        var player = await world.Players.PlayerAsync(Funds, Ct);
        await world.TakeAsync(round.Id, player, Ct, (4, 10_000));
        Assert.True((await world.AskAsync(4, Ct)).Stands);
        await world.SetResultAsync(0, 1, 2, 4);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Equal(Outcome.Of([0, 1, 2, 4]), close.Outcome);
        Assert.Equal(BatMonLever.SetResult, close.Lever);
        Assert.Equal(JackpotPopStatus.Cancelled, close.Jackpot!.Status);
        Assert.Equal(JackpotStore.Reasons.ForcedAtClose(round.Counter), close.Jackpot.Reason);
        Assert.False((await world.Store.ReadRoundAsync(round.Id, Ct))!.Jackpot);
        Assert.Equal(50_000_100, await world.PoolAsync());

        // Asked while a set result waits, a pop is cancelled at once.
        await world.SettleAsync(lease, round.Id, Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(18), Ct);
        await world.OpenAsync(lease, Ct);
        await world.SetResultAsync(0, 1, 2, 4);
        var refused = await world.AskAsync(4, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, refused.Pop!.Status);
    }

    [Fact]
    public async Task A_pop_with_nobody_on_its_gate_is_cancelled_and_the_round_draws_fairly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (1, 10_000));
        Assert.True((await world.AskAsync(6, Ct)).Stands);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.False(close.Popped);
        Assert.Equal(JackpotStore.Reasons.NobodyOnTheGate(round.Counter), close.Jackpot!.Reason);
        Assert.False(close.Outcome!.IsJackpotPattern);
        Assert.Equal(50_000_100, await world.PoolAsync());
    }

    /// <summary>The jackpot off (its key unset — docs/THIET-KE-HU.md §11): no round feeds the pool, no close decides an ask.</summary>
    [Fact]
    public async Task With_the_jackpot_off_the_pool_never_grows_and_an_ask_waits()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.SignUpClosed);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.TakeAsync(round.Id, await world.Players.PlayerAsync(Funds, Ct), Ct, (2, 10_000));
        var ask = await world.AskAsync(2, Ct);

        var close = await world.CloseAsync(lease, round.Id, Ct);

        Assert.Null(close.Jackpot);
        Assert.False(close.Outcome!.IsJackpotPattern);
        Assert.Equal(50_000_000, await world.PoolAsync());
        Assert.Equal(1, await db.ScalarAsync<short>($"SELECT status FROM game.jackpot_pop WHERE id = {ask.Pop!.Id}"));
    }

    [Fact]
    public async Task The_asker_takes_a_gate_of_the_eight_and_only_the_round_taking_bets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await BatMonWorld.CreateAsync(db, Ct, BatMonWorld.JackpotOn);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        Assert.Null((await world.AskAsync(1, Ct)).Pop);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.AskAsync(8, Ct)).Pop);
        Assert.Null((await world.AskAsync(-1, Ct)).Pop);
        Assert.Equal(8, new BatMonJackpotAsker(db.App).Gates(BatMonWorld.GameId));
        Assert.True((await world.AskAsync(7, Ct)).Stands);
        Assert.False((await world.AskAsync(6, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(23), Ct);
        Assert.Null((await world.AskAsync(5, Ct)).Pop);
    }
}
