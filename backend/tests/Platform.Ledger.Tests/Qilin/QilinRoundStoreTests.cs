using Games.Qilin;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Qilin;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Qilin;

/// <summary>
/// Kỳ Lân's money path on real PostgreSQL (docs/THIET-KE-QILIN.md §8): a round opens where the last left the qilin, with no result; a
/// request is taken whole or refused whole, in one ledger transaction, on the database's clock; the close writes the throw and moves
/// no money; the settlement pays the gates the stored stop wins, x1.5 on a triple, in one transaction that sums to zero and empties
/// the escrow; a round is refunded only while it never threw.
/// </summary>
public sealed class QilinRoundStoreTests(PostgresFixture fixture)
{
    // From tile 1, 2-3-4 walks 9 tiles to tile 10: Lam and even.
    private static readonly Dice ToTen = new(2, 3, 4);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---------------------------------------------------------------------------------------------------------------------
    // Opening and the board's chain
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_round_opens_on_tile_one_first_with_no_throw_and_the_owners_schedule()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var round = await world.OpenAsync(lease, Ct);

        Assert.Equal((1L, QilinRoundStatus.Open, 1), (round.Gn, round.Status, round.StartPosition));
        Assert.Null(round.Throw);
        Assert.Equal(1, round.Position);
        Assert.Equal((QilinWorld.MinimumStake, QilinWorld.MaximumStake), (round.MinimumStake, round.MaximumStake));
        Assert.Equal(QilinWorld.Schedule.Betting, round.Times.Closes - round.Times.Opens);
        Assert.Equal(QilinWorld.Schedule.Reveal, round.Times.Settles - round.Times.Closes);
        Assert.Equal(QilinWorld.Schedule.Rest, round.Times.Ends - round.Times.Settles);
        // One live round: the next waits for it.
        Assert.Null(await world.Store.OpenAsync(lease, QilinWorld.Schedule, QilinWorld.MinimumStake, QilinWorld.MaximumStake, Ct));
    }

    /// <summary>
    /// 🔴 M9: each round starts where the newest round left the qilin — its stop, or its start when it was refunded before it threw.
    /// </summary>
    [Fact]
    public async Task Each_round_starts_where_the_newest_round_left_the_qilin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);

        var first = await world.OpenAsync(lease, Ct);
        await world.CloseAndSettleAsync(lease, first.Id, ToTen, Ct);
        await world.ShiftAsync(first.Id, QilinWorld.Schedule.Rest, Ct);
        var second = await world.OpenAsync(lease, Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, second.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, second.Id, Ct));
        var third = await world.OpenAsync(lease, Ct);
        await world.CloseAndSettleAsync(lease, third.Id, QilinWorld.DiceTo(10, 20), Ct);
        await world.ShiftAsync(third.Id, QilinWorld.Schedule.Rest, Ct);
        var fourth = await world.OpenAsync(lease, Ct);

        Assert.Equal([1, 10, 10, 20], new[] { first, second, third, fourth }.Select(r => r.StartPosition));
        Assert.Equal(20, (await world.Store.ReadRoundAsync(third.Id, Ct))!.Position);
        Assert.Equal(10, (await world.Store.ReadRoundAsync(second.Id, Ct))!.Position);
    }

    [Fact]
    public async Task A_game_closed_by_its_switch_opens_no_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(QilinWorld.GameId, open: false, "the tests", "closed", Ct));

        Assert.Null(await world.Store.OpenAsync(lease, QilinWorld.Schedule, QilinWorld.MinimumStake, QilinWorld.MaximumStake, Ct));
    }

    [Fact]
    public async Task Only_the_lease_as_it_was_acquired_moves_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        Assert.Null(await world.Store.TryAcquireLeaseAsync("host-b", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct));
        var stale = lease with { Epoch = lease.Epoch - 1 };

        Assert.Null(await world.Store.OpenAsync(stale, QilinWorld.Schedule, QilinWorld.MinimumStake, QilinWorld.MaximumStake, Ct));
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting, Ct);
        Assert.False((await world.Store.CloseAsync(stale, round.Id, ToTen, QilinWorld.Gems, QilinWorld.Schedule, Ct)).Closed);
        Assert.True((await world.Store.CloseAsync(lease, round.Id, ToTen, QilinWorld.Gems, QilinWorld.Schedule, Ct)).Closed);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Bets
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_request_moves_its_stakes_from_the_wallet_to_the_round_escrow_and_adds_to_what_the_player_holds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var first = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 10_000), (Gate.Even, 5_000)), Ct);
        var second = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 1_000)), Ct);

        Assert.True(first.Taken && second.Taken);
        Assert.False(first.AlreadyTaken);
        Assert.Equal(85_000, first.Balance);
        Assert.Equal(84_000, second.Balance);
        Assert.Equal([(0, 5_000L), (4, 11_000L)], QilinWorld.Sorted(second.Holding));
        Assert.Equal(84_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(16_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(new QilinPosition(player.Id, 16_000, null), Assert.Single(await world.Store.ReadPositionsAsync(round.Id, Ct)));
        var table = await world.Store.ReadTableMoneyAsync(round.Id, Ct);
        Assert.Equal([new QilinGateTotal(0, 5_000, 1), new QilinGateTotal(4, 11_000, 1)], table.Gates);
        Assert.Equal(1, table.Bettors);
        Assert.Equal(3, (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Count);
        Assert.Equal(2, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_rebet_the_wallet_cannot_cover_whole_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(10_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 6_000), (Gate.Odd, 6_000)), Ct);

        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Refusal);
        Assert.Null(outcome.Balance);
        await AssertNothingTakenAsync(world, round.Id, player, 10_000);
    }

    /// <summary>
    /// M7: the cap is on what the player HOLDS on the gate with the request in — read under the lock of its wallet — so a gate never
    /// goes past it, however the chips come.
    /// </summary>
    [Fact]
    public async Task A_gate_is_capped_on_what_the_player_would_hold_on_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(500_000_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        Assert.True((await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 99_999_000)), Ct)).Taken);
        var over = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 2_000)), Ct);
        var rebet = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Even, 1_000), (Gate.Red, 2_000)), Ct);
        var up = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 1_000), (Gate.Even, 100_000_000)), Ct);

        Assert.Equal(BetRefusal.OverLimit, over.Refusal);
        Assert.Equal(BetRefusal.OverLimit, rebet.Refusal);
        Assert.Equal([(4, 99_999_000L)], QilinWorld.Sorted(rebet.Holding));
        Assert.True(up.Taken);
        Assert.Equal([(0, 100_000_000L), (4, 100_000_000L)], QilinWorld.Sorted(up.Holding));
        Assert.Equal(200_000_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(300_000_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task A_stake_below_the_least_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 5_000), (Gate.Blue, 999)), Ct);

        Assert.Equal(BetRefusal.BelowMinimum, outcome.Refusal);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    /// <summary>M6: betting ends at the close time on the DATABASE's clock, whether or not the driver has closed the round yet.</summary>
    [Fact]
    public async Task A_request_after_the_close_time_is_refused_though_the_round_is_not_closed_yet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting + TimeSpan.FromMilliseconds(50), Ct);

        var outcome = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 5_000)), Ct);

        Assert.Equal(BetRefusal.BettingClosed, outcome.Refusal);
        Assert.Equal(QilinRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    [Fact]
    public async Task A_request_naming_another_round_number_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);

        var outcome = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round with { Gn = round.Gn + 1 }, (Gate.Red, 5_000)), Ct);

        Assert.Equal(BetRefusal.BettingClosed, outcome.Refusal);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    [Fact]
    public async Task A_request_of_an_ended_login_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Players.RevokeAsync(player.LoginId, Ct);

        var outcome = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 5_000)), Ct);

        Assert.Equal(BetRefusal.SessionEnded, outcome.Refusal);
        await AssertNothingTakenAsync(world, round.Id, player, 100_000);
    }

    [Fact]
    public async Task A_request_sent_again_is_taken_once_and_found_as_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var request = QilinWorld.Bet(player, round, (Gate.Purple, 7_000), (Gate.Blue, 3_000));

        var first = await world.Store.PlaceBetAsync(request, Ct);
        var again = await world.Store.PlaceBetAsync(request, Ct);

        Assert.True(first.Taken && !first.AlreadyTaken);
        Assert.True(again.Taken && again.AlreadyTaken);
        Assert.Null(again.Balance);
        Assert.Equal([(5, 7_000L), (6, 3_000L)], QilinWorld.Sorted(first.Holding));
        Assert.Equal(QilinWorld.Sorted(first.Holding), QilinWorld.Sorted(again.Holding));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Bet));
        Assert.Equal(2, (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Count);
    }

    /// <summary>One key for two different requests: one of them would be swallowed. It fails loudly (CLAUDE.md rule 3).</summary>
    [Fact]
    public async Task The_same_request_id_with_other_stakes_fails_loudly()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var request = QilinWorld.Bet(player, round, (Gate.Red, 5_000));
        Assert.True((await world.Store.PlaceBetAsync(request, Ct)).Taken);

        await Assert.ThrowsAsync<IdempotencyConflictException>(
            () => world.Store.PlaceBetAsync(request with { Stakes = [new BetStake(Gate.Red, 6_000)] }, Ct));

        Assert.Equal(95_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(5_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_store_takes_no_bet_for_a_round_of_another_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        var other = new QilinRoundStore(db.App, db.Ledger, TimeProvider.System, 509);

        await Assert.ThrowsAsync<InvalidOperationException>(() => other.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 5_000)), Ct));

        Assert.Null(await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The close
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// M5: the close is a transition from OPEN — a closed round does not close again, so its throw, written once, stays the one the
    /// client was shown. The settlement and the end are fixed from the close.
    /// </summary>
    [Fact]
    public async Task The_close_writes_the_throw_once_walked_from_the_start_and_fixes_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.False((await world.Store.CloseAsync(lease, round.Id, ToTen, QilinWorld.Gems, QilinWorld.Schedule, Ct)).Closed);

        var thrown = await world.CloseAsync(lease, round.Id, ToTen, Ct);
        var again = await world.Store.CloseAsync(lease, round.Id, new Dice(6, 6, 5), QilinWorld.Gems, QilinWorld.Schedule, Ct);

        Assert.Equal(new QilinThrow(new Walk(1, ToTen), QilinWorld.Gems, QilinThrowSource.Dice), thrown);
        Assert.False(again.Closed);
        var closed = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal(QilinRoundStatus.Closed, closed.Status);
        Assert.Equal((10, ToTen, QilinWorld.Gems), (closed.Throw!.Walk.End, closed.Throw.Walk.Dice, closed.Throw.Gems));
        Assert.Equal(10, closed.Position);
        Assert.Equal(QilinWorld.Schedule.Reveal, closed.Times.Settles - closed.ClosedAt);
        Assert.Equal(QilinWorld.Schedule.Rest, closed.Times.Ends - closed.Times.Settles);
    }

    [Fact]
    public async Task A_close_never_takes_three_alike_gems_of_its_own()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting, Ct);

        await Assert.ThrowsAsync<ArgumentException>(
            () => world.Store.CloseAsync(lease, round.Id, ToTen, SlotGems.Jackpot(Gate.Blue), QilinWorld.Schedule, Ct));
        Assert.Equal(QilinRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The settlement
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// M8: the settlement pays the gates the round's STORED stop wins — what the client was shown — at their multiples, stake
    /// included: one transaction that sums to zero, the escrow emptied, the house paying what the stakes do not cover.
    /// </summary>
    [Fact]
    public async Task The_settlement_pays_the_stored_stops_gates_and_the_house_takes_or_pays_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(winner, round, (Gate.Blue, 10_000), (Gate.Even, 5_000)), Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(loser, round, (Gate.Yellow, 1_000)), Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(other, round, (Gate.Blue, 2_000)), Ct);
        var house = await world.HouseCapitalAsync();
        await world.CloseAsync(lease, round.Id, ToTen, Ct);
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);

        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // Tile 10 is Lam (x3) and even (x2): 30,000 + 10,000 and 6,000 back; 18,000 staked, 46,000 paid: the house pays 28,000.
        Assert.Equal(85_000 + 40_000, await world.BalanceAsync(winner.Main, Ct));
        Assert.Equal(99_000, await world.BalanceAsync(loser.Main, Ct));
        Assert.Equal(98_000 + 6_000, await world.BalanceAsync(other.Main, Ct));
        Assert.Equal(house - 28_000, await world.HouseCapitalAsync());
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(
            [new QilinPosition(winner.Id, 15_000, 40_000), new QilinPosition(loser.Id, 1_000, 0), new QilinPosition(other.Id, 2_000, 6_000)],
            await world.Store.ReadPositionsAsync(round.Id, Ct));
        Assert.Equal(QilinRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.Settle));
        await world.AssertBooksBalanceAsync();
    }

    /// <summary>A triple pays its winning gates half again, rounded down bet by bet; the coin left over stays with the house.</summary>
    [Fact]
    public async Task A_triple_pays_both_winning_gates_half_again_rounded_down()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 1_001), (Gate.Even, 1_001), (Gate.Red, 1_000)), Ct);
        var house = await world.HouseCapitalAsync();

        await world.CloseAndSettleAsync(lease, round.Id, new Dice(3, 3, 3), Ct);

        // Three threes walk 9 tiles to tile 10 (Lam, even): 1,001 x 3 x 1.5 = 4,504 (not 4,504.5), 1,001 x 2 x 1.5 = 3,003, Đỏ lost.
        Assert.Equal(new QilinPosition(player.Id, 3_002, 7_507), Assert.Single(await world.Store.ReadPositionsAsync(round.Id, Ct)));
        Assert.Equal(100_000 - 3_002 + 7_507, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(house - 4_505, await world.HouseCapitalAsync());
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_round_nobody_bet_settles_without_money_and_the_next_opens_once_it_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, Ct);

        await world.CloseAndSettleAsync(lease, round.Id, ToTen, Ct);

        Assert.Equal(0, await world.AssertBooksBalanceAsync());
        Assert.Null(await world.Store.OpenAsync(lease, QilinWorld.Schedule, QilinWorld.MinimumStake, QilinWorld.MaximumStake, Ct));
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Rest, Ct);
        Assert.Equal((2L, 10), (await world.OpenAsync(lease, Ct)) is { } next ? (next.Gn, next.StartPosition) : default);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Refunds
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_round_frozen_before_its_close_takes_no_more_bets_and_refunds_every_stake()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 4_000), (Gate.Pink, 1_000)), Ct);

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        var late = await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 1_000)), Ct);
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(BetRefusal.BettingClosed, late.Refusal);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(1, await world.TransactionsAsync(round.Id, TransactionKind.VoidRefund));
        var voided = (await world.Store.ReadRoundAsync(round.Id, Ct))!;
        Assert.Equal((QilinRoundStatus.Voided, null), (voided.Status, voided.Throw));
        // A refunded round leaves nothing to wait for, and the qilin where it stood.
        Assert.Equal((2L, 1), (await world.OpenAsync(lease, Ct)) is { } next ? (next.Gn, next.StartPosition) : default);
        await world.AssertBooksBalanceAsync();
    }

    [Fact]
    public async Task A_round_whose_close_was_missed_is_refunded_never_played_late()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var first = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(first, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Red, 3_000)), Ct);
        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Betting + TimeSpan.FromSeconds(1), Ct);
        // The first host died: its lease ran out, and another took it after the close time.
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"WITH x AS (UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = {QilinWorld.GameId} RETURNING 1) SELECT count(*)::int FROM x"));
        var second = await world.LeaseAsync("host-b", Ct);

        Assert.False((await world.Store.CloseAsync(second, round.Id, ToTen, QilinWorld.Gems, QilinWorld.Schedule, Ct)).Closed);
        Assert.True((await world.Store.ReadStandingAsync(Ct)).OnlyARefundIsLeft);
        Assert.True(await world.Store.FreezeMissedCloseAsync(second, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(second, round.Id, Ct));

        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Null((await world.Store.ReadRoundAsync(round.Id, Ct))!.Throw);
    }

    /// <summary>A round that threw is never refunded — its result is in its row, and the client saw it: it is settled.</summary>
    [Fact]
    public async Task A_round_that_closed_is_never_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, round, (Gate.Blue, 3_000)), Ct);
        await world.CloseAsync(lease, round.Id, ToTen, Ct);

        Assert.False(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.FreezeMissedCloseAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.VoidAsync(lease, round.Id, Ct));
        Assert.Equal(0, await world.TransactionsAsync(round.Id, TransactionKind.VoidRefund));

        await world.ShiftAsync(round.Id, QilinWorld.Schedule.Reveal, Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(97_000 + 9_000, await world.BalanceAsync(player.Main, Ct));
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // History
    // ---------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_history_shows_settled_rounds_and_a_player_its_refunds_with_its_nets()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        var won = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, won, (Gate.Blue, 2_000), (Gate.Red, 1_000)), Ct);
        await world.CloseAndSettleAsync(lease, won.Id, ToTen, Ct);
        await world.ShiftAsync(won.Id, QilinWorld.Schedule.Rest, Ct);
        var refunded = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, refunded, (Gate.Red, 5_000)), Ct);
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        var lost = await world.OpenAsync(lease, Ct);
        var miss = QilinWorld.DiceWinning(lost.StartPosition, Gate.Purple, not: Gate.Yellow);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, lost, (Gate.Yellow, 1_000)), Ct);
        await world.CloseAndSettleAsync(lease, lost.Id, miss, Ct);
        await world.ShiftAsync(lost.Id, QilinWorld.Schedule.Rest, Ct);
        var open = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(player, open, (Gate.Odd, 1_000)), Ct);

        var results = await world.History.ReadLastResultsAsync(10, Ct);
        var page = await world.History.ReadPlayerHistoryAsync(player.Id, 0, 6, Ct);
        var second = await world.History.ReadPlayerHistoryAsync(player.Id, 1, 1, Ct);

        var lostStop = new Walk(10, miss).End;
        Assert.Equal([lost.Gn, won.Gn], results.Select(r => r.Gn));
        Assert.Equal((Gate.Purple, Gate.Blue, Gate.Even), (results[0].Colour, results[1].Colour, results[1].Parity));
        Assert.Equal(3, page.Total);
        Assert.Equal([lost.Gn, refunded.Gn, won.Gn], page.Rounds.Select(r => r.Gn));
        Assert.Equal([-1_000L, 0, 3 * 2_000 - 3_000], page.Rounds.Select(r => r.Net));
        int?[] stops = [lostStop, null, 10];
        Assert.Equal(stops, page.Rounds.Select(r => r.Stop));
        Assert.Equal([new QilinGateResult(Gate.Red, 1_000, 0), new QilinGateResult(Gate.Blue, 2_000, 6_000)], page.Rounds[2].Gates);
        Assert.Equal([new QilinGateResult(Gate.Red, 5_000, 5_000)], page.Rounds[1].Gates);
        Assert.Equal(refunded.Gn, Assert.Single(second.Rounds).Gn);
    }

    [Fact]
    public async Task The_ranking_is_the_day_net_winners_without_test_accounts()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await QilinWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var big = await world.Players.PlayerAsync(100_000, Ct);
        var small = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);
        var tester = await world.Players.PlayerAsync(100_000, Ct);
        // A test account is one of the harness's: its name says so (V011's check).
        Assert.Equal(1, await db.ScalarAsync<int>(
            $"WITH x AS (UPDATE identity.player SET username = 'e2e' || lpad(id::text, 9, '0'), is_test_account = true WHERE id = {tester.Id} RETURNING 1) SELECT count(*)::int FROM x"));
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(big, round, (Gate.Blue, 10_000)), Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(small, round, (Gate.Blue, 1_000)), Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(loser, round, (Gate.Yellow, 5_000)), Ct);
        await world.Store.PlaceBetAsync(QilinWorld.Bet(tester, round, (Gate.Blue, 50_000)), Ct);
        await world.CloseAndSettleAsync(lease, round.Id, ToTen, Ct);
        var now = DateTimeOffset.UtcNow;

        var top = await world.History.ReadTopWinnersAsync(now.AddHours(-1), now.AddHours(1), 10, Ct);

        Assert.Equal([(big.Id, 20_000L), (small.Id, 2_000L)], top.Select(w => (w.PlayerId, w.Net)));
    }

    private static async Task AssertNothingTakenAsync(QilinWorld world, long roundId, TestPlayer player, long balance)
    {
        Assert.Equal(balance, await world.BalanceAsync(player.Main, CancellationToken.None));
        Assert.Equal(0, await world.EscrowAsync(roundId, CancellationToken.None) ?? 0);
        Assert.Empty(await world.Store.ReadPositionsAsync(roundId, CancellationToken.None));
        Assert.Empty(await world.Store.ReadRoundBetsAsync(roundId, CancellationToken.None));
        Assert.Empty((await world.Store.ReadTableMoneyAsync(roundId, CancellationToken.None)).Gates);
        Assert.Equal(0, await world.TransactionsAsync(roundId, TransactionKind.Bet));
    }
}
