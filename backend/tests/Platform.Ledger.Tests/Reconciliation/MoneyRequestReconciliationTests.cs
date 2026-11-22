using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Infrastructure.Operations;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.MoneyAdjustments.MoneyAdjustmentTests;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The players' money requests (V476; docs/THIET-KE-NAP-RUT.md §4): every request has the transactions it calls for — a withdrawal its
/// hold, a refused one its return, a done one its coin issue — and nothing else; every hold holds its request's amount while it waits and
/// nothing once it ended, and moves only in its own request's transactions. Requests carried through every path reconcile clean; a hold
/// or a request moved any other way is reported with the request.
/// </summary>
public sealed class MoneyRequestReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Requests_carried_through_every_path_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000_000, Ct);
        await OpenAsync(db);
        var depositDone = await RequestAsync(db, player.Id, 20_000);
        var depositRefused = await RequestAsync(db, player.Id, 30_000);
        var withdrawalDone = await RequestAsync(db, player.Id, -100_000);
        var withdrawalRefused = await RequestAsync(db, player.Id, -200_000);
        await RequestAsync(db, player.Id, -50_000);
        await DecideAsync(backoffice, db, depositDone, true, null);
        await DecideAsync(backoffice, db, depositRefused, false, "không");
        await DecideAsync(backoffice, db, withdrawalDone, true, null);
        await DecideAsync(backoffice, db, withdrawalRefused, false, "không");
        Assert.Equal(3, await Service(db).PassAsync(Ct));

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judged: three holds (one still holding), six transactions referenced as requests.
        Assert.Equal("3 50000 6", await db.ScalarAsync<string>(
            "SELECT (SELECT count(*) FROM ledger.account WHERE kind = 91) || ' ' || (SELECT sum(balance) FROM ledger.account WHERE kind = 91) || ' ' || (SELECT count(*) FROM ledger.transaction WHERE reference_kind = 35)"));
    }

    private const string Moved = nameof(ReconciliationCheck.MoneyAdjustmentMovedAsItsOrderSays);
    private const string Hold = nameof(ReconciliationCheck.MoneyRequestHoldHoldsItsRequest);

    /// <summary>Each wrong, and exactly the checks that see it: a check made blind to its part turns one of these red.</summary>
    public static TheoryData<string, string> Wrongs => new()
    {
        { "a hold moved by another transaction", Hold },
        // Its balance whole again: only the hold's rule against other transactions sees it.
        { "a hold moved out and back by other transactions", Hold },
        { "a withdrawal request without its hold", Moved },
        { "a refused withdrawal request without its return", $"{Moved},{Hold}" },
        { "a hold for a deposit request", $"{Moved},{Hold}" },
    };

    [Theory]
    [MemberData(nameof(Wrongs))]
    public async Task A_request_or_hold_moved_otherwise_is_reported_with_the_request(string wrong, string checks)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(1_000_000, Ct);
        var other = await world.PlayerAsync(0, Ct);
        await OpenAsync(db);
        long subject;
        switch (wrong)
        {
            case "a hold moved by another transaction":
                subject = await RequestAsync(db, player.Id, -60_000);
                await db.Ledger.PostAsync(Commands.Transfer("wrong:hold:moved", await HoldAccountAsync(db, subject), other.Main, 1_000), Ct);
                break;
            case "a hold moved out and back by other transactions":
                subject = await RequestAsync(db, player.Id, -60_000);
                var borrowed = await HoldAccountAsync(db, subject);
                await db.Ledger.PostAsync(Commands.Transfer("wrong:hold:out", borrowed, other.Main, 1_000), Ct);
                await db.Ledger.PostAsync(Commands.Transfer("wrong:hold:back", other.Main, borrowed, 1_000), Ct);
                break;
            case "a withdrawal request without its hold":
                subject = await db.ScalarAsync<long>(
                    $"INSERT INTO game.admin_money_adjust (request_id, player_id, amount, reason, source, requested_by, created_by, status, bank_key) VALUES (gen_random_uuid(), {player.Id}, -5000, 'x', 2, {player.Id}, 'player:x', 0, 'vietcombank') RETURNING id");
                break;
            case "a refused withdrawal request without its return":
                subject = await RequestAsync(db, player.Id, -70_000);
                await ExecuteAsync(db,
                    $"UPDATE game.admin_money_adjust SET status = 3, decision = 2, decided_by = 'admin:x', decided_at = clock_timestamp(), note = 'x', done_at = clock_timestamp() WHERE id = {subject}");
                break;
            case "a hold for a deposit request":
                subject = await RequestAsync(db, player.Id, 40_000);
                var hold = await db.Ledger.EnsureAccountAsync(AccountKind.MoneyRequestHold, subject, Ct);
                await db.Ledger.PostAsync(
                    LedgerCommand.Create(
                        IdempotencyKey.From($"money-request:{subject}:hold"),
                        TransactionKind.Transfer,
                        [new Posting(player.Main, -40_000), new Posting(hold, 40_000)],
                        new LedgerReference(LedgerReferenceKind.AdminAdjustment, subject)),
                    Ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(wrong), wrong, null);
        }

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.All(report.Violations, v => Assert.Equal(subject, v.Subject));
        Assert.Equal(checks, string.Join(',', report.Violations.Select(v => v.Check.ToString()).Distinct().Order(StringComparer.Ordinal)));
    }

    private static async Task<long> RequestAsync(TestDatabase db, long playerId, long amount) =>
        Assert.IsType<MoneyRequestOutcome.Requested>(
            await new MoneyRequestStore(db.App, db.Ledger, TimeProvider.System, NullLogger<MoneyRequestStore>.Instance)
                .RequestAsync(playerId, amount, new MoneyRequestSlip("a", "b", "c"), "vietcombank", Ct)).Id;

    private static async Task DecideAsync(Npgsql.NpgsqlDataSource backoffice, TestDatabase db, long id, bool approve, string? note) =>
        Assert.Equal(
            MoneyRequestDecideResult.Decided,
            await new MoneyAdjustmentAdmin(backoffice).DecideAsync(id, approve, note, await AdminUserAsync(db), "owner", null, Ct));

    private static async Task OpenAsync(TestDatabase db) =>
        await ExecuteAsync(db, "UPDATE game.money_request_settings SET open = true, pending_most = 10");

    private static async Task<AccountId> HoldAccountAsync(TestDatabase db, long id) =>
        new(await db.ScalarAsync<long>($"SELECT id FROM ledger.account WHERE kind = 91 AND owner_id = {id}"));

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromMinutes(5) }), new RecordingLogger<LedgerReconciler>());
}
