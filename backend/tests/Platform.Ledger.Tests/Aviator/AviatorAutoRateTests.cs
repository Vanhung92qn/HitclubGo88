using Games.Aviator;
using Games.Aviator.Classic;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Aviator;

/// <summary>
/// 🔴 A bet whose automatic rate the bird reached is paid that rate at the crash, in every round of every version — the crash point itself
/// counting as reached (RoundRules.Crash, Payout.AutoWins) —; the database refuses to write it lost past the code (V672, the bet's guard),
/// and the reconciliation reads it of every round already written (AviatorAutoRateReachedIsNeverLost). Before V672 nothing held a lost bet
/// to its automatic rate: the lead's review of package 1, 2026-12-16.
/// </summary>
public sealed class AviatorAutoRateTests(PostgresFixture fixture)
{
    private const short Classic = AviatorVersions.ClassicGameId;

    private const int Crash = 150;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// An ordinary round of each version crashing at ×1.50: the bet set to ×1.50 is paid ×1.50 at the crash, the one set to ×1.51 is lost —
    /// and the runtime role, in the settlement's own transaction, cannot write the first lost.
    /// </summary>
    [Theory]
    [InlineData(AviatorVersions.SunPhungGameId)]
    [InlineData(Classic)]
    public async Task A_bet_the_bird_carried_to_its_automatic_rate_is_paid_it_and_never_written_lost(short game)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, game: game);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, Crash), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000, Crash + 1), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, Crash, cancellationToken: Ct);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(100), Ct);
        var reached = (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Id;
        var missed = (await world.BetRowAsync(round.Id, player.Id, 2, Ct)).Id;

        var refused = await Assert.ThrowsAsync<PostgresException>(() => RolledBackAsync(db.App, Settle(round.Id), Lose(reached)));
        Assert.Equal("GAM04", refused.SqlState);
        Assert.Equal(1, await RolledBackAsync(db.App, Settle(round.Id), Lose(missed)));

        await world.CrashAsync(lease, round.Id, Ct);
        var paid = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, (int?)Crash, (long?)Payout.Won(10_000, Crash, AviatorVersions.Of(game)), true), (paid.Status, paid.CashRate, paid.Won, paid.Auto));
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 2, Ct)).Status);
        await world.AssertBooksBalanceAsync();
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// The lead's case: a Classic round that pops crashes at ×1,197.27 at least, and its open bets lose there (V670) — but not one whose
    /// automatic rate (×2) the bird reached on its way: that one is paid ×2, and the runtime role cannot write it lost.
    /// </summary>
    [Fact]
    public async Task A_classic_pop_pays_the_automatic_rate_the_bird_reached_and_loses_only_the_others()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, AviatorWorld.SignUpClosed, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, 200), Ct)).Refusal);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 2, 10_000), Ct)).Refusal);
        Assert.True((await new AviatorJackpotAsker(db.App, Classic).AskAsync(Classic, 0, "admin:owner", null, Ct)).Stands);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(12), Ct);
        Assert.True(await world.Store.CloseAsync(lease, round.Id, Ct));
        Assert.True(await world.Store.FlyAsync(lease, round.Id, new AviatorFlightDraw(500, 0), JackpotClose.Nothing, Ct));
        Assert.True((await world.Store.ReadRoundAsync(round.Id, Ct))!.Jackpot);
        await world.ShiftAsync(round.Id, TimeSpan.FromSeconds(200), Ct);
        var automatic = (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Id;

        var refused = await Assert.ThrowsAsync<PostgresException>(() => RolledBackAsync(db.App, Settle(round.Id), Lose(automatic)));
        Assert.Equal("GAM04", refused.SqlState);

        await world.CrashAsync(lease, round.Id, Ct);
        var paid = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.Equal((AviatorBetStatus.CashedOut, (int?)200, (long?)Payout.Won(10_000, 200, ClassicRules.Version)), (paid.Status, paid.CashRate, paid.Won));
        Assert.Equal(AviatorBetStatus.Lost, (await world.BetRowAsync(round.Id, player.Id, 2, Ct)).Status);
        Assert.True(await db.ScalarAsync<int>($"SELECT crash_rate FROM game.aviator_round WHERE id = {round.Id}") >= ClassicJackpotFlight.CrashFloor);
        await AssertReconcilesCleanAsync(db);
    }

    /// <summary>
    /// A lost bet whose automatic rate the bird reached — a corruption no role can write — is reported, the crash point itself counting as
    /// reached; one whose rate stayed above the crash is not.
    /// </summary>
    [Fact]
    public async Task A_lost_bet_whose_automatic_rate_the_bird_reached_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = await AviatorWorld.CreateAsync(db, Ct, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, Crash + 1), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, Crash, cancellationToken: Ct);
        await world.CrashAsync(lease, round.Id, Ct);
        var bet = await world.BetRowAsync(round.Id, player.Id, 1, Ct);
        Assert.Equal(AviatorBetStatus.Lost, bet.Status);
        await AssertReconcilesCleanAsync(db);

        await CorruptAsync(db, $"UPDATE game.aviator_bet SET auto_rate = {Crash} WHERE id = {bet.Id}");

        await AssertOnlyAsync(db, ReconciliationCheck.AviatorAutoRateReachedIsNeverLost, bet.Id);
    }

    /// <summary>
    /// The reconciliation stands on its own: with the bet's guard down, a settlement that lost a bet the bird carried to its rate would be
    /// written whole — the ledger agrees with the bets as written — and only this check would say so. Here the settlement pays it, and the
    /// run is clean; a settlement that loses it (RoundRules' mutation) turns this test red by the reconciliation alone.
    /// </summary>
    [Fact]
    public async Task With_the_bets_guard_down_the_reconciliation_alone_holds_a_reached_automatic_rate_paid()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using (var guardDown = db.Admin.CreateCommand("ALTER TABLE game.aviator_bet DISABLE TRIGGER trg_aviator_bet_assert_update"))
        {
            await guardDown.ExecuteNonQueryAsync(Ct);
        }

        var world = await AviatorWorld.CreateAsync(db, Ct, game: Classic);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        Assert.Null((await world.Store.PlaceBetAsync(AviatorWorld.Bet(player, 1, 10_000, Crash), Ct)).Refusal);
        await world.LiftAsync(lease, round.Id, Crash, cancellationToken: Ct);
        await world.CrashAsync(lease, round.Id, Ct);

        await AssertReconcilesCleanAsync(db);
        Assert.Equal(AviatorBetStatus.CashedOut, (await world.BetRowAsync(round.Id, player.Id, 1, Ct)).Status);
    }

    private static string Settle(long roundId) => $"UPDATE game.aviator_round SET status = 3, settled_at = clock_timestamp() WHERE id = {roundId}";

    private static string Lose(long betId) => $"UPDATE game.aviator_bet SET status = 3 WHERE id = {betId}";

    // The statements in one transaction, rolled back: the rows the last one changed.
    private static async Task<int> RolledBackAsync(NpgsqlDataSource source, params string[] statements)
    {
        await using var connection = await source.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var rows = 0;
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            rows = await command.ExecuteNonQueryAsync(Ct);
        }

        await transaction.RollbackAsync(Ct);
        return rows;
    }

    private static LedgerReconciler ReconcilerOf(TestDatabase db) => new(
        db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }), new RecordingLogger<LedgerReconciler>());

    private static async Task AssertReconcilesCleanAsync(TestDatabase db)
    {
        var report = await ReconcilerOf(db).RunAsync(Ct);
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    private static async Task AssertOnlyAsync(TestDatabase db, ReconciliationCheck check, long subject)
    {
        var violation = Assert.Single((await ReconcilerOf(db).RunAsync(Ct)).Violations);
        Assert.Equal((check, (long?)subject), (violation.Check, violation.Subject));
    }

    // As the owner, the triggers off: a corruption no role could write.
    private static async Task CorruptAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        await using (var corrupt = new NpgsqlCommand(sql, connection, transaction))
        {
            Assert.Equal(1, await corrupt.ExecuteNonQueryAsync(Ct));
        }

        await transaction.CommitAsync(Ct);
    }
}
