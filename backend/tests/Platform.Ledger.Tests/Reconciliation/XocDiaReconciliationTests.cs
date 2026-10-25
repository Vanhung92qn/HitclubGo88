using Games.XocDia;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using Platform.Ledger.Tests.XocDia;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The reconciler's checks of Xóc Đĩa's rounds (docs/THIET-KE-XOC-DIA.md §4.9), against rounds played through the real store,
/// in several rooms. Each check gets its own break — a ledger transaction no round would post, or a row rewritten as the
/// OWNER — and must report exactly it: the right check, the right round, nothing spurious. The clean round holds a position
/// made of two increments, so a position checked as the SUM of its bets is exercised.
/// </summary>
public sealed class XocDiaReconciliationTests(PostgresFixture fixture)
{
    private const int Even = 2;
    private const int Odd = 5;

    // rt = 0, four red: Chẵn (and 4 Đỏ) win, Lẻ loses.
    private static readonly Coins FourRed = XocDiaWorld.CoinsWithWhiteCount(0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Played_and_refunded_rounds_in_several_rooms_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("0:3,2:4", await db.ScalarAsync<string>("SELECT string_agg(room || ':' || status, ',' ORDER BY id) FROM game.xocdia_round"));
        // Two 5,000 chips on Chẵn are one position of 10,000: 10,000 × 1.98 = 19,800 back.
        Assert.Equal(100_000 - 10_000 + 19_800, await played.World.BalanceAsync(played.Winner.Main, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_bet WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}"));
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XocDiaRoundEscrow, played.Settled.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xocdia:ended", played.Winner.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.XocDiaEndedRoundEscrowIsEmpty, played.Settled.Id);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(FourRed), Ct);
        await played.World.BetAsync(live.Id, Ct, XocDiaWorld.Request(played.Loser, (Odd, 2_000)));
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XocDiaRoundEscrow, live.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xocdia:live", escrow, played.Loser.Main, 1), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.XocDiaLiveRoundEscrowHoldsItsBets, live.Id);
    }

    [Fact]
    public async Task A_position_that_is_not_the_sum_of_its_bets_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.xocdia_round_player SET stake = stake + 1 WHERE round_id = {played.Settled.Id} AND player_id = {played.Winner.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.XocDiaPositionsEqualTheirBets, played.Settled.Id);
    }

    [Theory]
    [InlineData("UPDATE game.xocdia_round_player SET returned = returned + 1 WHERE round_id = {0} AND player_id = {1}")]
    [InlineData("UPDATE game.xocdia_round_player SET returned = NULL WHERE round_id = {0} AND player_id = {2}")]
    public async Task A_settled_round_that_did_not_pay_each_player_its_stored_return_is_reported(string rewrite)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, string.Format(System.Globalization.CultureInfo.InvariantCulture, rewrite, played.Settled.Id, played.Winner.Id, played.Loser.Id));
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.XocDiaRoundPaidEachPlayerItsReturn, played.Settled.Id);
    }

    /// <summary>The status moved without the money: every stake still in escrow, nobody refunded.</summary>
    [Fact]
    public async Task A_round_marked_refunded_whose_money_never_moved_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(FourRed), Ct);
        await played.World.BetAsync(live.Id, Ct, XocDiaWorld.Request(played.Loser, (Odd, 2_000)));
        await CorruptAsync(db, $"UPDATE game.xocdia_round SET status = 4, closed_at = now(), voided_at = now() WHERE id = {live.Id}");
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertExactly(report, log, live.Id, ReconciliationCheck.XocDiaEndedRoundEscrowIsEmpty, ReconciliationCheck.XocDiaRoundPaidEachPlayerItsReturn);
    }

    /// <summary>A settlement that keeps failing leaves the round closed past its time: its room stands still.</summary>
    [Fact]
    public async Task A_round_still_live_long_after_it_was_due_to_settle_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var live = await played.World.BettingAsync(played.Lease, XocDiaWorld.HoaChuTuoc, XocDiaWorld.Draw(FourRed), Ct);
        await played.World.BetAsync(live.Id, Ct, XocDiaWorld.Request(played.Loser, (Odd, 2_000)));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await played.World.Store.CloseAsync(played.Lease, live.Id, Ct));
        await played.World.ShiftAsync(live.Id, TimeSpan.FromMinutes(3), Ct);
        var (reconciler, log) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.XocDiaGameKeepsItsSchedule, live.Id);
        // A round standing still is about the running of the game, not the books: it does not stop a compaction.
        Assert.True(ReconciliationChecks.IsOperational(ReconciliationCheck.XocDiaGameKeepsItsSchedule));
    }

    /// <summary>
    /// The family's two versions in the same room index (V027): the classic game's round in room 0 beside Tứ Linh's. Both
    /// reconcile clean; then the classic round's escrow is given money after it ended, and the check names that round alone —
    /// with its game, for "room 0, #1" is a round of each — not Tứ Linh's of the same room and number.
    /// </summary>
    [Fact]
    public async Task Two_versions_in_one_room_index_reconcile_round_by_round_and_a_break_names_its_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var classic = await XocDiaWorld.CreateAsync(db, XocDiaWorld.ClassicGameId, XocDiaWorld.ClassicRooms, Ct);
        var classicLease = await classic.LeaseAsync(cancellationToken: Ct);
        var round = await classic.BettingAsync(classicLease, 0, XocDiaWorld.Draw(FourRed), Ct);
        await classic.BetAsync(round.Id, Ct, XocDiaWorld.Request(played.Winner, (Even, 2_000)), XocDiaWorld.Request(played.Loser, (Odd, 3_000)));
        await classic.ShiftAsync(round.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await classic.Store.CloseAsync(classicLease, round.Id, Ct));
        Assert.True(await classic.Store.SettleAsync(classicLease, round.Id, Ct));
        Assert.Equal((played.Settled.Room, played.Settled.Gn), (round.Room, round.Gn));
        var (reconciler, log) = CreateReconciler(db);

        var clean = await reconciler.RunAsync(Ct);
        Assert.True(clean.IsClean, string.Join("; ", clean.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));

        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.XocDiaRoundEscrow, round.Id, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:xocdia:classic", played.Winner.Main, escrow, 100), Ct);
        var report = await reconciler.RunAsync(Ct);

        AssertOnly(report, log, ReconciliationCheck.XocDiaEndedRoundEscrowIsEmpty, round.Id);
        Assert.Contains("(game 9, room 0, #1, status 3)", report.Violations[0].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// One round settled in room 0 — the winner on Chẵn in two 5,000 increments (one 10,000 position, 19,800 back), the
    /// loser on Lẻ (5,000) — and one refunded in room 2 (the loser's 1,000 back): what every check above breaks from.
    /// </summary>
    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await XocDiaWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var winner = await world.Players.PlayerAsync(100_000, Ct);
        var loser = await world.Players.PlayerAsync(100_000, Ct);

        var settled = await world.BettingAsync(lease, XocDiaWorld.HoangKimLong, XocDiaWorld.Draw(FourRed), Ct);
        await world.BetAsync(settled.Id, Ct, XocDiaWorld.Request(winner, (Even, 5_000)), XocDiaWorld.Request(loser, (Odd, 5_000)));
        await world.BetAsync(settled.Id, Ct, XocDiaWorld.Request(winner, (Even, 5_000)));
        await world.ShiftAsync(settled.Id, TimeSpan.FromSeconds(25), Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));

        var refunded = await world.BettingAsync(lease, XocDiaWorld.HaiHuyenVu, XocDiaWorld.Draw(FourRed), Ct);
        await world.BetAsync(refunded.Id, Ct, XocDiaWorld.Request(loser, (Odd, 1_000)));
        Assert.True(await world.Store.FreezeForVoidAsync(lease, refunded.Id, Ct));
        Assert.True(await world.Store.VoidAsync(lease, refunded.Id, Ct));
        return new Played(world, lease, settled, refunded, winner, loser);
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        // A threshold no test reaches: no relay runs here, and the outbox fills with the rounds' balance changes.
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, string sql)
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

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }

    private static void AssertExactly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, long roundId, params ReconciliationCheck[] checks)
    {
        Assert.Equal(
            checks.Select(c => $"{c} {roundId}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        Assert.All(
            report.Violations,
            violation => Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal)));
    }

    private sealed record Played(XocDiaWorld World, XocDiaLease Lease, XocDiaRoundRecord Settled, XocDiaRoundRecord Refunded, TestPlayer Winner, TestPlayer Loser);
}
