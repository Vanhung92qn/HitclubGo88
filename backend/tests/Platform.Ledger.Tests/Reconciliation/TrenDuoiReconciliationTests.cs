using Games.TrenDuoi;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TrenDuoi;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// Reconciliation of Trên Dưới on real PostgreSQL: sessions played every way reconcile clean, and each check goes red on the
/// fault it is there for, written as the owner past the triggers on a scratch database (CLAUDE.md §4: a check not seen red
/// is decoration).
/// </summary>
public sealed class TrenDuoiReconciliationTests(PostgresFixture fixture)
{
    private const long Funds = 1_000_000;
    private const long Stake = 1_000;
    private const int NineOfSpades = 32;
    private const int TenOfSpades = 36;
    private const int EightOfSpades = 28;
    private const int AceOfSpades = 0;
    private const int AceOfHearts = 3;
    private const int AceOfClubs = 1;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A threshold no test reaches: no relay runs here, and the outbox fills with the sessions balance changes.
    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());

    /// <summary>One session of each ending: won and stopped, lost, a tie, still open, and a jackpot.</summary>
    private static async Task<(TrenDuoiWorld World, long Open, long Stopped, long Lost)> PlayAsync(TestDatabase db)
    {
        var world = await TrenDuoiWorld.CreateAsync(db, Ct);

        var (winner, winnerWatch, stopped) = await world.OpenAsync(Funds, Stake, NineOfSpades, TenOfSpades, Ct);
        await world.Store.GuessAsync(stopped.SessionId, winner.Id, winnerWatch, Direction.Up, Ct);
        await world.Store.StopAsync(stopped.SessionId, winner.Id, winnerWatch, Ct);

        var (loser, loserWatch, lost) = await world.OpenAsync(Funds, Stake, NineOfSpades, EightOfSpades, Ct);
        await world.Store.GuessAsync(lost.SessionId, loser.Id, loserWatch, Direction.Up, Ct);

        var (lucky, luckyWatch, jackpot) = await world.OpenAsync(Funds, Stake, AceOfSpades, AceOfHearts, Ct);
        world.Cards.Next(AceOfClubs);
        await world.Store.GuessAsync(jackpot.SessionId, lucky.Id, luckyWatch, Direction.Down, Ct);
        await world.Store.GuessAsync(jackpot.SessionId, lucky.Id, luckyWatch, Direction.Down, Ct);
        await world.Store.StopAsync(jackpot.SessionId, lucky.Id, luckyWatch, Ct);

        var (_, _, open) = await world.OpenAsync(Funds, 10_000, NineOfSpades, TenOfSpades, Ct);
        return (world, open.SessionId, stopped.SessionId, lost.SessionId);
    }

    private static async Task AsOwnerAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var write = new NpgsqlCommand(sql, connection, transaction))
        {
            await write.ExecuteNonQueryAsync(Ct);
        }

        await transaction.CommitAsync(Ct);
    }

    private static string Said(ReconciliationReport report) => string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}"));

    [Fact]
    public async Task Sessions_played_every_way_reconcile_clean_and_it_saw_them()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, open, stopped, lost) = await PlayAsync(db);

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, Said(report));
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM game.trenduoi_session"));
        Assert.True(open > 0 && stopped > 0 && lost > 0);
    }

    [Fact]
    public async Task An_open_session_whose_credit_is_not_its_escrow_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, open, _, _) = await PlayAsync(db);
        await AsOwnerAsync(db, $"UPDATE game.trenduoi_session SET credit = credit + 1 WHERE id = {open}");

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiOpenEscrowHoldsTheCredit && v.Subject == open);
    }

    [Fact]
    public async Task An_ended_session_whose_escrow_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, stopped, _) = await PlayAsync(db);
        var other = await world.Players.PlayerAsync(Funds, Ct);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.TrenDuoiSessionEscrow, stopped, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From("reconcile:td:ended"), TransactionKind.Transfer, [new Posting(other.Main, -100), new Posting(escrow, 100)]),
            Ct);

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiEndedEscrowIsEmpty && v.Subject == stopped);
    }

    [Fact]
    public async Task A_session_that_says_it_paid_what_it_did_not_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, _, stopped, _) = await PlayAsync(db);
        await AsOwnerAsync(db, $"UPDATE game.trenduoi_session SET credit = credit + 500 WHERE id = {stopped}");

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiMainMovedAsTheSessionSays && v.Subject == stopped);
    }

    [Fact]
    public async Task Steps_that_do_not_lead_to_the_session_are_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, _, stopped, lost) = await PlayAsync(db);
        await AsOwnerAsync(db, $"DELETE FROM game.trenduoi_step WHERE session_id = {stopped} AND step = 1");
        await AsOwnerAsync(db, $"UPDATE game.trenduoi_step SET credit_before = credit_before + 1 WHERE session_id = {lost} AND step = 1");

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiStepsLeadToTheSession && v.Subject == stopped);
        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiStepsLeadToTheSession && v.Subject == lost);
    }

    [Fact]
    public async Task A_jackpot_under_its_seed_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayAsync(db);
        await AsOwnerAsync(db, "UPDATE game.trenduoi_jackpot SET seed = 99999999 WHERE stake = 1000");

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiJackpotHoldsItsSeed && v.Subject == 1000);
    }

    [Fact]
    public async Task A_session_nobody_moved_past_its_time_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (_, open, _, _) = await PlayAsync(db);
        await AsOwnerAsync(db, $"UPDATE game.trenduoi_session SET deadline_at = now() - interval '6 minutes' WHERE id = {open}");

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Check == ReconciliationCheck.TrenDuoiNoSessionIsLeftBehind && v.Subject == open);
    }

    [Fact]
    public async Task A_ledger_transaction_of_a_session_that_does_not_exist_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (world, _, _, _) = await PlayAsync(db);
        var other = await world.Players.PlayerAsync(Funds, Ct);
        var another = await world.Players.PlayerAsync(Funds, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:td:orphan"),
                TransactionKind.Transfer,
                [new Posting(other.Main, -100), new Posting(another.Main, 100)],
                new LedgerReference(LedgerReferenceKind.TrenDuoiSession, 999_999)),
            Ct);

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Contains(report.Violations, v => v.Subject == 999_999 && v.Detail.Contains("Trên Dưới", StringComparison.Ordinal));
    }
}
