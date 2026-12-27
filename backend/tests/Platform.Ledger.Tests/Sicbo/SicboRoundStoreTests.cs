using Games.Sicbo;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.Sicbo;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Sicbo;

/// <summary>
/// Sicbo's rounds in the database (docs/THIET-KE-SICBO.md §4.3–4.6): the result at the open and the database's own check
/// of its MD5, bets taken whole and never twice, the close, a settlement against the house to the coin — the bonus
/// included — voids, and the escrow brake; on real PostgreSQL, through the runtime role, every money result read back
/// from the ledger. Expected amounts are worked out by hand from the rules image, never by the code under test.
/// </summary>
public sealed class SicboRoundStoreTests(PostgresFixture fixture)
{
    private const int Odd = 2;
    private const int Tai = 3;
    private const int Xiu = 4;
    private const int DoubleTwo = 6;
    private const int TripleTwo = 13;
    private const int TotalNine = 44;

    private static readonly Dice TwoTwoFive = new(2, 5, 2);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- Opening ----

    [Fact]
    public async Task A_round_opens_with_its_result_its_md5_and_the_measured_schedule_and_no_second_opens_beside_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var draw = SicboWorld.Draw(TwoTwoFive, new RoundBonus(TotalNine, 10));

        var round = await world.OpenAsync(lease, draw, Ct);

        Assert.Equal(1, round.Gn);
        Assert.Equal(SicboRoundStatus.Open, round.Status);
        Assert.Equal(TwoTwoFive, round.Draw.Dice);
        Assert.Equal(new RoundBonus(TotalNine, 10), round.Draw.Bonus);
        Assert.Equal(draw.Md5, await db.ScalarAsync<string>($"SELECT md5 FROM game.sicbo_round WHERE id = {round.Id}"));
        // With a bonus the result shows 22 s: the round ends 70.05 s after it opens.
        Assert.Equal(TimeSpan.FromMilliseconds(70_050), round.Times.Ends - round.Times.Opens);
        Assert.Equal(TimeSpan.FromSeconds(5), round.Times.Betting - round.Times.Opens);
        Assert.Null(await world.Store.OpenAsync(lease, RoundSchedule.Measured, SicboWorld.MinimumStake, SicboWorld.Draw(TwoTwoFive), Ct));
    }

    [Fact]
    public async Task No_round_opens_while_the_switch_is_closed_or_without_the_lease()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = new SicboRoundStore(db.App, db.Ledger, TimeProvider.System, SicboVariants.TaiPhuGameId);
        var lease = await store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), Ct);
        Assert.NotNull(lease);

        // V014 brings the game in closed.
        Assert.Null(await store.OpenAsync(lease, RoundSchedule.Measured, SicboWorld.MinimumStake, SicboWorld.Draw(TwoTwoFive), Ct));

        var world = await SicboWorld.CreateAsync(db, Ct);
        var stranger = new SicboLease("host-b", Guid.NewGuid(), lease.Epoch);
        Assert.Null(await world.Store.OpenAsync(stranger, RoundSchedule.Measured, SicboWorld.MinimumStake, SicboWorld.Draw(TwoTwoFive), Ct));
        Assert.NotNull(await world.Store.OpenAsync(lease, RoundSchedule.Measured, SicboWorld.MinimumStake, SicboWorld.Draw(TwoTwoFive), Ct));
    }

    [Fact]
    public async Task The_database_refuses_a_round_whose_md5_is_not_its_commitment_and_never_lets_the_result_change()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);

        // The commitment is non-binding (V554): md5 must be md5(key_r || '|' || result_key). A row whose md5 is anything else
        // is refused — the dice (6-6-6) never enter it; key_r here is a legacy 5-character dice string, still a valid key_r.
        var lie = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db,
            """
            INSERT INTO game.sicbo_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                          die1, die2, die3, result_key, md5, key_r)
            SELECT 408, 1, 1000, t, t + interval '5 s', t + interval '37 s', t + interval '40 s', t + interval '50 s', t + interval '58 s',
                   6, 6, 6, k, md5('not the commitment|' || k), r
              FROM (SELECT now() AS t, repeat('a', 37) AS k, '2-3-5' AS r) AS v
            """));
        Assert.Equal("ck_sicbo_round_commitment", lie.ConstraintName);

        // Even its owner cannot change the dice of a round: the transition trigger refuses (GAM01 — no transition — or GAM02).
        var owner = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await using var command = db.Admin.CreateCommand($"UPDATE game.sicbo_round SET status = 2, closed_at = now(), die1 = 6 WHERE id = {round.Id}");
            await command.ExecuteNonQueryAsync(Ct);
        });
        Assert.True(owner.SqlState is "GAM02" or "23514", owner.SqlState);
    }

    // ---- Bets ----

    [Fact]
    public async Task A_request_is_taken_whole_its_money_held_in_escrow_and_answered_with_the_players_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var request = SicboWorld.Request(player, 1, (Tai, 10_000), (TotalNine, 2_000));

        var outcome = await world.BetAsync(round.Id, Ct, request);

        var answer = outcome.Answers[request.RequestId];
        Assert.Equal(SicboBetFate.Taken, answer.Fate);
        Assert.Equal(new Dictionary<int, long> { [Tai] = 10_000, [TotalNine] = 2_000 }, answer.Stakes);
        Assert.Equal(88_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(12_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(new Dictionary<int, long> { [Tai] = 10_000, [TotalNine] = 2_000 }, await world.Store.ReadGateTotalsAsync(round.Id, Ct));
    }

    [Fact]
    public async Task A_resent_request_is_answered_from_the_round_and_never_taken_twice()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 7, (Xiu, 10_000)));

        // The client resends idx 7 (no answer reached it): a new request id, a new batch, the same (round, player, idx).
        var resent = SicboWorld.Request(player, 7, (Xiu, 10_000));
        var again = await world.BetAsync(round.Id, Ct, resent);

        Assert.Equal(SicboBetFate.AlreadyTaken, again.Answers[resent.RequestId].Fate);
        Assert.Equal(new Dictionary<int, long> { [Xiu] = 10_000 }, again.Answers[resent.RequestId].Stakes);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
    }

    [Fact]
    public async Task Refused_requests_move_no_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.OpenAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var rich = await world.Players.PlayerAsync(50_000_000, Ct);
        var poor = await world.Players.PlayerAsync(5_000, Ct);
        var gone = await world.Players.PlayerAsync(100_000, Ct);
        await world.Players.RevokeAsync(gone.LoginId, Ct);

        // Phase 0: betting has not started.
        var early = SicboWorld.Request(rich, 1, (Tai, 1_000));
        Assert.Equal(BetRefusal.BettingClosed, (await world.BetAsync(round.Id, Ct, early)).Answers[early.RequestId].Refusal);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(6), Ct);
        var overLimit = SicboWorld.Request(rich, 2, (TripleTwo, 12_000_001));
        var tooPoor = SicboWorld.Request(poor, 1, (Tai, 4_000), (Xiu, 2_000));
        var ended = SicboWorld.Request(gone, 1, (Tai, 1_000));
        var outcome = await world.BetAsync(round.Id, Ct, overLimit, tooPoor, ended);

        Assert.Equal(BetRefusal.OverLimit, outcome.Answers[overLimit.RequestId].Refusal);
        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Answers[tooPoor.RequestId].Refusal);
        Assert.Equal(BetRefusal.SessionEnded, outcome.Answers[ended.RequestId].Refusal);
        Assert.Equal(50_000_000, await world.BalanceAsync(rich.Main, Ct));
        Assert.Equal(5_000, await world.BalanceAsync(poor.Main, Ct));
        // The escrow account is opened before the batch's transaction (as Tài Xỉu's is): it holds nothing.
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
    }

    // ---- Close, settlement, void ----

    [Fact]
    public async Task A_round_closes_only_at_its_time_and_takes_no_bet_after()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);

        Assert.False(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        var late = SicboWorld.Request(player, 1, (Tai, 1_000));
        Assert.Equal(BetRefusal.BettingClosed, (await world.BetAsync(round.Id, Ct, late)).Answers[late.RequestId].Refusal);
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task The_settlement_pays_each_winning_stake_its_rate_and_the_bonus_and_the_house_balances_the_round_to_the_coin()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // 2-2-5 with Tổng 9 ×10 (gate 44).
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive, new RoundBonus(TotalNine, 10)), Ct);
        var a = await world.Players.PlayerAsync(100_000, Ct);
        var b = await world.Players.PlayerAsync(100_000, Ct);
        var c = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(
            round.Id,
            Ct,
            SicboWorld.Request(a, 1, (Xiu, 10_000), (Tai, 5_000)),
            SicboWorld.Request(b, 1, (DoubleTwo, 1_000), (TotalNine, 2_000)),
            SicboWorld.Request(c, 1, (TripleTwo, 1_000)));
        var houseBefore = await world.HouseCapitalAsync();

        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.False(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Past the result's 22 s: the settlement is due.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        // A: Xỉu 10,000 × 2 = 20,000 back, Tài lost: 100,000 − 15,000 + 20,000.
        Assert.Equal(105_000, await world.BalanceAsync(a.Main, Ct));
        // B: Đôi 2 1,000 × 11 = 11,000; Tổng 9 2,000 × 7 × 10 = 140,000: 100,000 − 3,000 + 151,000.
        Assert.Equal(248_000, await world.BalanceAsync(b.Main, Ct));
        // C: Bộ ba 2 lost.
        Assert.Equal(99_000, await world.BalanceAsync(c.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        // Staked 19,000, paid 171,000: the house is 152,000 down.
        Assert.Equal(houseBefore - 152_000, await world.HouseCapitalAsync());
        Assert.Equal(171_000L, await db.ScalarAsync<long>($"SELECT sum(returned)::bigint FROM game.sicbo_round_player WHERE round_id = {round.Id}"));
        Assert.Equal(SicboRoundStatus.Settled, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);

        // Asked again (an answer that never came back): the ledger finds the settlement's key applied — done, paid once.
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(248_000, await world.BalanceAsync(b.Main, Ct));
        Assert.Equal(houseBefore - 152_000, await world.HouseCapitalAsync());
    }

    [Fact]
    public async Task A_round_the_house_wins_pays_the_house_and_a_round_nobody_bet_in_settles_without_money()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 30_000)));
        var houseBefore = await world.HouseCapitalAsync();

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));

        Assert.Equal(70_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(houseBefore + 30_000, await world.HouseCapitalAsync());

        // The next round opens once this one has ended; nobody bets; it settles with no ledger transaction.
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(10), Ct);
        var empty = await world.BettingAsync(lease, SicboWorld.Draw(new Dice(1, 1, 1)), Ct);
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, empty.Id, Ct));
        await world.ShiftAsync(empty.Id, TimeSpan.FromSeconds(14), Ct);
        Assert.True(await world.Store.SettleAsync(lease, empty.Id, Ct));
        Assert.Null(await world.EscrowAsync(empty.Id, Ct));
    }

    [Fact]
    public async Task A_round_frozen_before_its_close_is_refunded_whole()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Odd, 4_000), (TripleTwo, 1_000)));

        Assert.True(await world.Store.FreezeForVoidAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, round.Id, Ct));

        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(0, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(SicboRoundStatus.Voided, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task A_lease_taken_after_the_close_time_can_only_refund_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync("host-a", Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 4_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(40), Ct);
        await ExecuteAsync(db, "UPDATE game.lease SET expires_at = clock_timestamp() - interval '1 second' WHERE game_id = 407");
        var late = await world.LeaseAsync("host-b", Ct);

        Assert.False(await world.Store.CloseAsync(late, round.Id, Ct));
        Assert.True(await world.Store.FreezeMissedCloseAsync(late, round.Id, Ct));
        Assert.True(await world.Store.VoidAsync(late, round.Id, Ct));
        Assert.Equal(100_000, await world.BalanceAsync(player.Main, Ct));
    }

    [Fact]
    public async Task An_escrow_that_does_not_hold_the_stakes_stops_the_settlement_and_nothing_is_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Xiu, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        // A stake written beside the ledger: the position says 11,000 while the escrow holds 10,000.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var corrupt = new NpgsqlCommand($"UPDATE game.sicbo_round_player SET stake = 11000 WHERE round_id = {round.Id}", connection, transaction))
            {
                Assert.Equal(1, await corrupt.ExecuteNonQueryAsync(Ct));
            }

            await transaction.CommitAsync(Ct);
        }

        await Assert.ThrowsAsync<SicboEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(10_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(SicboRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task An_escrow_short_of_bets_and_positions_that_agree_stops_the_settlement()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Xiu, 10_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(14), Ct);
        // The bet and the position both say 11,000 — they agree — while the escrow holds the 10,000 that was really staked.
        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
            {
                await replica.ExecuteNonQueryAsync(Ct);
            }

            await using (var corrupt = new NpgsqlCommand(
                $"UPDATE game.sicbo_round_player SET stake = 11000 WHERE round_id = {round.Id}; UPDATE game.sicbo_bet SET amount = 11000 WHERE round_id = {round.Id}",
                connection,
                transaction))
            {
                await corrupt.ExecuteNonQueryAsync(Ct);
            }

            await transaction.CommitAsync(Ct);
        }

        var stopped = await Assert.ThrowsAsync<SicboEscrowMismatchException>(() => world.Store.SettleAsync(lease, round.Id, Ct));
        Assert.Contains("the escrow holds 10000 for 11000 staked", stopped.Message, StringComparison.Ordinal);
        Assert.Equal(90_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(SicboRoundStatus.Closed, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
    }

    [Fact]
    public async Task The_reconciler_finds_nothing_wrong_with_played_and_refunded_sicbo_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive, new RoundBonus(DoubleTwo, 88)), Ct);
        var player = await world.Players.PlayerAsync(1_000_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (DoubleTwo, 1_000), (Tai, 50_000)));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(26), Ct);
        Assert.True(await world.Store.SettleAsync(lease, round.Id, Ct));
        // Đôi 2 × 11 × 88 = 968,000 back; Tài lost.
        Assert.Equal(1_000_000 - 51_000 + 968_000, await world.BalanceAsync(player.Main, Ct));

        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        var reconciler = new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), NullLogger<LedgerReconciler>.Instance);
        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>
    /// Two tabs of one player number their requests on their own (review round 1, MEDIUM-2): a request under a number
    /// already in the round with OTHER stakes is not a resend of it — answered as one, its player was told "placed" for a
    /// bet nobody took. Refused, and so is it when its batch's fate is read; the same stakes in another order are a resend.
    /// </summary>
    [Fact]
    public async Task Another_request_under_a_number_already_in_the_round_is_refused_never_answered_with_its_fate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 3, (Tai, 10_000), (Xiu, 2_000)));

        var other = SicboWorld.Request(player, 3, (Xiu, 5_000));
        var refused = (await world.BetAsync(round.Id, Ct, other)).Answers[other.RequestId];
        var resent = SicboWorld.Request(player, 3, (Xiu, 2_000), (Tai, 10_000));
        var again = (await world.BetAsync(round.Id, Ct, resent)).Answers[resent.RequestId];

        Assert.Equal((SicboBetFate.Refused, (BetRefusal?)BetRefusal.Malformed), (refused.Fate, refused.Refusal));
        Assert.Equal(SicboBetFate.AlreadyTaken, again.Fate);
        Assert.Equal(88_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(12_000, await world.EscrowAsync(round.Id, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        var fate = await world.Store.ReadBetBatchFateAsync(SicboWorld.Batch(round.Id, other, resent), Ct);
        Assert.NotNull(fate);
        Assert.Equal((SicboBetFate.Refused, (BetRefusal?)BetRefusal.Malformed), (fate.Answers[other.RequestId].Fate, fate.Answers[other.RequestId].Refusal));
        Assert.Equal(SicboBetFate.AlreadyTaken, fate.Answers[resent.RequestId].Fate);
    }

    /// <summary>A position only grows while its round is open (review round 1, LOW-3): the runtime role cannot take back a stake.</summary>
    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    public async Task A_position_only_grows_while_it_has_no_result(int change)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 10_000)));

        await using var command = db.App.CreateCommand(
            $"UPDATE game.sicbo_round_player SET stake = stake + {change} WHERE round_id = {round.Id} AND player_id = {player.Id}");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal("GAM04", refused.SqlState);
        Assert.Equal(10_000L, await db.ScalarAsync<long>($"SELECT stake FROM game.sicbo_round_player WHERE round_id = {round.Id}"));
    }

    /// <summary>
    /// The owner's web test of 2026-10-12, through the real store: the client names Tài's TOTAL in each request — 1, 8, 14,
    /// then 26 million — and the round holds 26 million from the player, not the 49 million the host took then.
    /// </summary>
    [Fact]
    public async Task Requests_naming_a_gates_growing_total_take_only_what_each_adds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000_000, Ct);

        foreach (var (index, total) in new[] { (1L, 1_000_000L), (2L, 8_000_000L), (3L, 14_000_000L), (4L, 26_000_000L) })
        {
            var request = SicboWorld.Request(player, index, (Tai, total));
            var answer = (await world.BetAsync(round.Id, Ct, request)).Answers[request.RequestId];
            Assert.Equal((SicboBetFate.Taken, total), (answer.Fate, answer.Stakes[Tai]));
        }

        Assert.Equal(74_000_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(26_000_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal(26_000_000L, await db.ScalarAsync<long>($"SELECT stake FROM game.sicbo_round_player WHERE round_id = {round.Id}"));
        Assert.Equal(26_000_000L, (await world.Store.ReadGateTotalsAsync(round.Id, Ct))[Tai]);
        Assert.Equal([1_000_000L, 7_000_000, 6_000_000, 12_000_000], (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Select(b => b.Amount));
    }

    /// <summary>
    /// A request built while the one before was unanswered names its gates again, at their totals (sicbo-flow on staging,
    /// 2026-10-12: Tài 10,000, then Tài 10,000 with Lẻ 5,000 — 25,000 taken where 15,000 was meant). It takes its new gate
    /// only; one whose totals are all held takes nothing and is answered already taken — when posted, and as a fate.
    /// </summary>
    [Fact]
    public async Task A_request_naming_a_held_total_again_takes_only_its_new_gate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 10_000)));

        var again = SicboWorld.Request(player, 2, (Odd, 5_000), (Tai, 10_000));
        var both = (await world.BetAsync(round.Id, Ct, again)).Answers[again.RequestId];
        var held = SicboWorld.Request(player, 3, (Tai, 10_000));
        var nothing = (await world.BetAsync(round.Id, Ct, held)).Answers[held.RequestId];

        Assert.Equal(SicboBetFate.Taken, both.Fate);
        Assert.Equal(new Dictionary<int, long> { [Tai] = 10_000, [Odd] = 5_000 }, both.Stakes);
        Assert.Equal((SicboBetFate.AlreadyTaken, 85_000L), (nothing.Fate, nothing.Balance));
        Assert.Equal(85_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(15_000, await world.EscrowAsync(round.Id, Ct));
        // What each request took: no row of the third.
        Assert.Equal([(Tai, 10_000L), (Odd, 5_000L)], (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Select(b => (b.GateId, b.Amount)));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        var fate = await world.Store.ReadBetBatchFateAsync(SicboWorld.Batch(round.Id, again, held), Ct);
        Assert.NotNull(fate);
        Assert.Equal((SicboBetFate.Taken, SicboBetFate.AlreadyTaken), (fate.Answers[again.RequestId].Fate, fate.Answers[held.RequestId].Fate));
    }

    [Fact]
    public async Task A_request_naming_in_its_remains_one_of_its_socket_the_batch_refused_is_refused_and_takes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 10_000)));

        // Another tab of the player numbers on its own: its 1 asks more than the round holds under 1 (refused before the
        // batch is decided), its 3 is below the minimum; what names them, or names what names them, is refused with them.
        // Another socket's 1 and 3 are not those.
        var tab = Guid.NewGuid();
        var one = SicboWorld.Request(player, 1, (Tai, 20_000)) with { Socket = tab };
        var two = SicboWorld.Request(player, 2, (Tai, 30_000)) with { Socket = tab, Remains = [1] };
        var three = SicboWorld.Request(player, 3, (Odd, 999)) with { Socket = tab };
        var four = SicboWorld.Request(player, 4, (Odd, 2_000)) with { Socket = tab, Remains = [3] };
        var five = SicboWorld.Request(player, 5, (Odd, 3_000)) with { Socket = tab, Remains = [2, 4] };
        var other = SicboWorld.Request(player, 6, (Odd, 5_000)) with { Socket = Guid.NewGuid(), Remains = [1, 3] };
        var outcome = await world.BetAsync(round.Id, Ct, one, two, three, four, five, other);

        Assert.Equal(
            [
                (SicboBetFate.Refused, (BetRefusal?)BetRefusal.Malformed),
                (SicboBetFate.Refused, BetRefusal.NamesARefusedRequest),
                (SicboBetFate.Refused, BetRefusal.BelowMinimum),
                (SicboBetFate.Refused, BetRefusal.NamesARefusedRequest),
                (SicboBetFate.Refused, BetRefusal.NamesARefusedRequest),
                (SicboBetFate.Taken, null),
            ],
            new[] { one, two, three, four, five, other }.Select(r => (outcome.Answers[r.RequestId].Fate, outcome.Answers[r.RequestId].Refusal)));
        Assert.Equal(85_000, await world.BalanceAsync(player.Main, Ct));
        Assert.Equal(15_000, await world.EscrowAsync(round.Id, Ct));
        Assert.Equal([(Tai, 10_000L), (Odd, 5_000L)], (await world.Store.ReadRoundBetsAsync(round.Id, Ct)).Select(b => (b.GateId, b.Amount)));
    }

    // ---- Reads for the table ----

    [Fact]
    public async Task A_closed_round_is_read_for_the_table_only_once_its_result_shows()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));

        // Closed, but its result shows only at reveals_at, 3.05 s after the close: moved a minute ahead, so that "not yet"
        // holds however slowly this runs (a shared database under load took longer than those 3 s).
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(-60), Ct);
        Assert.Empty(await world.Store.ReadShownRoundsAsync(10, Ct));
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(64), Ct);
        var shown = Assert.Single(await world.Store.ReadShownRoundsAsync(10, Ct));
        Assert.Equal(round.Id, shown.Id);
        Assert.Equal(TwoTwoFive, shown.Draw.Dice);
    }

    [Fact]
    public async Task An_open_round_past_its_reveal_its_driver_late_is_not_read_for_the_table_it_may_yet_be_refunded()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(40), Ct);

        Assert.Equal(SicboRoundStatus.Open, (await world.Store.ReadRoundAsync(round.Id, Ct))!.Status);
        Assert.Empty(await world.Store.ReadShownRoundsAsync(10, Ct));
    }

    [Fact]
    public async Task A_players_stakes_and_highest_request_number_are_read_for_its_catch_up_and_the_round_s_bets_in_their_order()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        // The highest number (7) on one gate only: a gate's own highest is not the player's.
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 3, (Tai, 1_000)));
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(other, 9, (Odd, 4_000)));
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 7, (Xiu, 1_000)));
        // A total: Tài 3,000 in all, 2,000 more.
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 5, (Tai, 3_000)));

        var mine = await world.Store.ReadPlayerRoundAsync(round.Id, player.Id, Ct);
        Assert.Equal(new Dictionary<int, long> { [Tai] = 3_000, [Xiu] = 1_000 }, mine.Stakes);
        Assert.Equal(7, mine.LastIndex);
        var nobody = await world.Store.ReadPlayerRoundAsync(round.Id, 999_999, Ct);
        Assert.Empty(nobody.Stakes);
        Assert.Equal(0, nobody.LastIndex);

        var bets = await world.Store.ReadRoundBetsAsync(round.Id, Ct);
        Assert.Equal(
            [(player.Id, Tai, 1_000L), (other.Id, Odd, 4_000L), (player.Id, Xiu, 1_000L), (player.Id, Tai, 2_000L)],
            bets.Select(b => (b.PlayerId, b.GateId, b.Amount)));
        Assert.True(bets.Zip(bets.Skip(1)).All(pair => pair.First.BetId < pair.Second.BetId));
    }

    /// <summary>What the table is told was bet since its last look (lbd): the round's bets above an id, in their order.</summary>
    [Fact]
    public async Task The_bets_after_one_are_read_in_their_order_and_only_the_rounds()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var round = await world.BettingAsync(await world.LeaseAsync(cancellationToken: Ct), SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var other = await world.Players.PlayerAsync(100_000, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 1, (Tai, 1_000)));
        var seen = await world.Store.ReadBetsAfterAsync(round.Id, 0, Ct);
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(other, 1, (Odd, 4_000)));
        await world.BetAsync(round.Id, Ct, SicboWorld.Request(player, 2, (Xiu, 3_000)));

        var since = await world.Store.ReadBetsAfterAsync(round.Id, seen[^1].BetId, Ct);

        Assert.Equal([(player.Id, Tai, 1_000L)], seen.Select(b => (b.PlayerId, b.GateId, b.Amount)));
        Assert.Equal([(other.Id, Odd, 4_000L), (player.Id, Xiu, 3_000L)], since.Select(b => (b.PlayerId, b.GateId, b.Amount)));
        Assert.Empty(await world.Store.ReadBetsAfterAsync(round.Id, since[^1].BetId, Ct));
        Assert.Empty(await world.Store.ReadBetsAfterAsync(round.Id + 1, 0, Ct));
    }

    /// <summary>
    /// The bots that may sit at the table: the players of kind 2 with a live login, each once under its display name — the
    /// ones the bot director bets as. Never a person, never a bot whose logins all ended; one that logged in again once.
    /// </summary>
    [Fact]
    public async Task The_bots_are_the_players_of_kind_2_with_a_live_login_each_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        await world.Players.PlayerAsync(100_000, Ct);
        var bot = await world.Players.PlayerAsync(100_000, Ct);
        var again = await world.Players.PlayerAsync(100_000, Ct);
        var ended = await world.Players.PlayerAsync(100_000, Ct);
        await world.Players.RevokeAsync(again.LoginId, Ct);
        await world.Players.LoginAsync(again.Id, Ct);
        await world.Players.RevokeAsync(ended.LoginId, Ct);
        await ExecuteAsync(db, $"UPDATE identity.player SET kind = 2 WHERE id IN ({bot.Id}, {again.Id}, {ended.Id})");

        var bots = await world.Store.ReadBotsAsync(Ct);

        Assert.Equal([new SicboBot(bot.Id, $"name{bot.Id}"), new SicboBot(again.Id, $"name{again.Id}")], bots);
    }

    [Fact]
    public async Task Every_answer_of_a_posted_batch_carries_the_balance_the_batch_left_and_a_fate_read_carries_none()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await SicboWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var round = await world.BettingAsync(lease, SicboWorld.Draw(TwoTwoFive), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var poor = await world.Players.PlayerAsync(5_000, Ct);
        var first = SicboWorld.Request(player, 1, (Tai, 10_000));
        var second = SicboWorld.Request(player, 2, (Xiu, 5_000));
        var refused = SicboWorld.Request(poor, 1, (Tai, 10_000));
        var batch = SicboWorld.Batch(round.Id, first, second, refused);

        var outcome = await world.Store.PostBetBatchAsync(batch, GateLimits.Measured, Ct);

        // The player's two requests are answered with what the whole batch left; the refused one with an untouched balance.
        Assert.Equal(85_000, outcome.Answers[first.RequestId].Balance);
        Assert.Equal(85_000, outcome.Answers[second.RequestId].Balance);
        Assert.Equal(BetRefusal.InsufficientFunds, outcome.Answers[refused.RequestId].Refusal);
        Assert.Equal(5_000, outcome.Answers[refused.RequestId].Balance);
        Assert.Equal(85_000, await world.BalanceAsync(player.Main, Ct));

        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(32), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        var fate = await world.Store.ReadBetBatchFateAsync(batch, Ct);
        Assert.NotNull(fate);
        Assert.Null(fate.Answers[first.RequestId].Balance);
        Assert.Equal(SicboBetFate.Taken, fate.Answers[first.RequestId].Fate);
    }

    /// <summary>A statement as the database's OWNER (constraints and triggers on).</summary>
    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
