using Games.CoUp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games.CoUp;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Outbox.OutboxTestSupport;

namespace Platform.Ledger.Tests.CoUp;

/// <summary>
/// The reconciler's checks of Cờ Úp's rounds (docs/THIET-KE-CO-UP.md §12), against rounds played through the real store — a checkmate
/// settled with its rake, a void, a round still played. Each check gets its own break — money moved behind the rounds' back, or a row
/// rewritten as the OWNER — and must report it.
/// </summary>
public sealed class CoUpReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Played(CoUpWorld World, long Table, long Settled, long Voided, long Live, TestPlayer Winner, TestPlayer Stranger);

    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var world = await CoUpWorld.CreateAsync(db, Ct);
        var lease = await world.LeaseAsync(Ct);
        var game = RecordedGame.Find(r => r.End!.Reason == EndReason.Checkmate);
        var (_, settled, red, black) = await world.PlayingAsync(lease, cancellationToken: Ct);
        await world.PlayAsync(red, black, game.Moves, Ct);
        Assert.True(await world.Store.SettleAsync(lease, settled, Ct));

        var (_, voided, voidedRed, _) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await world.Store.PlayAsync(voidedRed.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        Assert.True(await world.Store.VoidAsync(voided, Ct));

        var (table, live, liveRed, _) = await world.PlayingAsync(lease, cancellationToken: Ct);
        Assert.True((await world.Store.PlayAsync(liveRed.Id, CoUpWorld.M("h2", "e2"), CoUpWorld.Command(), Ct)).Done);
        var stranger = await world.Players.PlayerAsync(100_000, Ct);
        return new Played(world, table, settled, voided, live, game.End.Winner == Side.Red ? red : black, stranger);
    }

    [Fact]
    public async Task A_checkmate_with_its_rake_a_void_and_a_round_still_played_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        Assert.Equal("3,4,1", await db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY id) FROM game.coup_round"));
        Assert.True(await db.ScalarAsync<long>($"SELECT rake FROM game.coup_round WHERE id = {played.Settled}") > 0);
    }

    [Fact]
    public async Task An_ended_round_whose_escrow_still_holds_money_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.CoUpRoundEscrow, played.Settled, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:coup:ended", played.Stranger.Main, escrow, 100), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.CoUpEndedRoundEscrowIsEmpty, played.Settled);
    }

    [Fact]
    public async Task A_live_round_whose_escrow_is_not_twenty_stakes_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var escrow = await db.Ledger.EnsureAccountAsync(AccountKind.CoUpRoundEscrow, played.Live, Ct);
        await db.Ledger.PostAsync(Transfer("reconcile:coup:live", played.Stranger.Main, escrow, 1_000), Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.CoUpLiveRoundEscrowHoldsItsStakes, played.Live);
    }

    [Fact]
    public async Task An_amount_rewritten_behind_the_books_back_is_reported_by_the_money_and_by_the_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.AsOwnerAsync($"UPDATE game.coup_round SET amount = amount + 1 WHERE id = {played.Settled}", Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Equal(
            [ReconciliationCheck.CoUpRoundGotWhatItsMovesSay, ReconciliationCheck.CoUpRoundPaidEachPlayerItsNet],
            report.Violations.Where(v => v.Subject == played.Settled).Select(v => v.Check).OrderBy(check => check.Name, StringComparer.Ordinal));
        Assert.Equal(2, report.Violations.Count);
    }

    [Fact]
    public async Task A_rake_rewritten_behind_the_books_back_is_reported_by_the_house_too()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.AsOwnerAsync($"UPDATE game.coup_round SET rake = rake - 1 WHERE id = {played.Settled}", Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        Assert.Equal(
            [ReconciliationCheck.CoUpHouseTookTheRake, ReconciliationCheck.CoUpRoundGotWhatItsMovesSay, ReconciliationCheck.CoUpRoundPaidEachPlayerItsNet],
            report.Violations.Where(v => v.Subject == played.Settled).Select(v => v.Check).OrderBy(check => check.Name, StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_transaction_of_a_round_that_moves_someone_else_is_reported()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var house = await db.Ledger.EnsureAccountAsync(AccountKind.HouseCapital, null, Ct);
        await db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From("reconcile:coup:stranger"),
                TransactionKind.Transfer,
                [new Posting(played.Stranger.Main, -500), new Posting(house, 500)],
                new LedgerReference(LedgerReferenceKind.CoUpRound, played.Settled)),
            Ct);
        var (reconciler, log) = CreateReconciler(db);

        AssertOnly(await reconciler.RunAsync(Ct), log, ReconciliationCheck.CoUpRoundMovesOnlyItsOwn, played.Settled);
    }

    [Fact]
    public async Task A_round_live_past_both_banks_is_reported_as_the_running_of_the_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await played.World.ShiftAsync(played.Table, TimeSpan.FromMinutes(12), Ct);
        var (reconciler, _) = CreateReconciler(db);

        var report = await reconciler.RunAsync(Ct);

        var stuck = Assert.Single(report.Violations);
        Assert.Equal((ReconciliationCheck.CoUpGameKeepsItsSchedule, (long?)played.Live), (stuck.Check, stuck.Subject));
        Assert.True(ReconciliationChecks.IsOperational(stuck.Check));
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    private static void AssertOnly(ReconciliationReport report, RecordingLogger<LedgerReconciler> log, ReconciliationCheck check, long roundId)
    {
        var violation = Assert.Single(report.Violations);
        Assert.Equal((check, (long?)roundId), (violation.Check, violation.Subject));
        Assert.Contains(log.Records, r => r.Level == LogLevel.Error && r.Message.Contains(violation.Detail, StringComparison.Ordinal));
    }
}
