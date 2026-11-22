using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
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
/// The money adjustments (V475; docs/THIET-KE-NAP-RUT.md §2): every transaction referenced as one is its done order exactly, and every
/// done order has it. Orders carried out and refused by the worker reconcile clean; coins moved any other way under an order — or an
/// order that says done while nothing moved — are reported with the order, and nothing else is.
/// </summary>
public sealed class MoneyAdjustmentReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Orders_carried_out_and_refused_by_the_worker_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        await OrderAsync(backoffice, db, player.Id, 4_000);
        await OrderAsync(backoffice, db, player.Id, -1_000);
        await OrderAsync(backoffice, db, player.Id, -50_000);
        Assert.Equal(3, await Service(db).PassAsync(Ct));

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The check saw what it judged: two orders moved coins, one was refused.
        Assert.Equal("2 1", await db.ScalarAsync<string>(
            "SELECT (SELECT count(*) FROM ledger.transaction WHERE reference_kind = 35) || ' ' || (SELECT count(*) FROM game.admin_money_adjust WHERE status = 3)"));
        Assert.DoesNotContain(report.Notices, n => n.Detail.StartsWith("money adjustment", StringComparison.Ordinal));
    }

    public static TheoryData<string> Wrongs => new()
    {
        "coins under a refused order",
        "coins under no order",
        "a second transaction for a done order",
        "a done order without its coins",
        "a done order that says another amount",
        "coins to another player",
    };

    [Theory]
    [MemberData(nameof(Wrongs))]
    public async Task Coins_moved_otherwise_than_the_order_says_are_reported_with_the_order(string wrong)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(10_000, Ct);
        var other = await world.PlayerAsync(10_000, Ct);
        var done = await OrderAsync(backoffice, db, player.Id, 2_000);
        var refused = await OrderAsync(backoffice, db, player.Id, -90_000);
        Assert.Equal(2, await Service(db).PassAsync(Ct));
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);

        long subject;
        switch (wrong)
        {
            case "coins under a refused order":
                subject = refused;
                await PostAsync(db, "wrong:adjust:1", issuance, player.Main, 1_000, refused);
                break;
            case "coins under no order":
                subject = 987_654;
                await PostAsync(db, "wrong:adjust:2", issuance, player.Main, 1_000, subject);
                break;
            case "a second transaction for a done order":
                subject = done;
                await PostAsync(db, "wrong:adjust:3", issuance, player.Main, 2_000, done);
                break;
            case "a done order without its coins":
                subject = await OrderAsync(backoffice, db, player.Id, 500);
                await ExecuteAsync(db, $"UPDATE game.admin_money_adjust SET status = 2, balance_after = 12500, done_at = clock_timestamp() WHERE id = {subject}");
                break;
            case "a done order that says another amount":
                subject = done;
                await ExecuteAsync(db, $"UPDATE game.admin_money_adjust SET amount = 2001 WHERE id = {done}");
                break;
            case "coins to another player":
                subject = await OrderAsync(backoffice, db, player.Id, 700);
                await ExecuteAsync(db, $"UPDATE game.admin_money_adjust SET status = 2, balance_after = 10700, done_at = clock_timestamp() WHERE id = {subject}");
                await PostAsync(db, $"admin-adjust:{subject}", issuance, other.Main, 700, subject);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(wrong), wrong, null);
        }

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Equal(
            [$"{ReconciliationCheck.MoneyAdjustmentMovedAsItsOrderSays} {subject}"],
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Distinct());
    }

    [Fact]
    public async Task An_order_the_worker_has_not_answered_for_five_minutes_is_noticed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var fresh = await OrderAsync(backoffice, db, player.Id, 1_000);
        var old = await OrderAsync(backoffice, db, player.Id, 2_000);
        await ExecuteAsync(db, $"UPDATE game.admin_money_adjust SET created_at = clock_timestamp() - interval '6 minutes' WHERE id = {old}");

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean);
        var notice = Assert.Single(report.Notices, n => n.Detail.StartsWith("money adjustment", StringComparison.Ordinal));
        Assert.Equal(old, notice.Subject);
        Assert.Contains("still waits for the worker", notice.Detail, StringComparison.Ordinal);
        Assert.NotEqual(fresh, notice.Subject);
    }

    private static Task<PostingResult> PostAsync(TestDatabase db, string key, AccountId issuance, AccountId to, long amount, long orderId) =>
        db.Ledger.PostAsync(
            LedgerCommand.Create(
                IdempotencyKey.From(key),
                TransactionKind.CoinIssue,
                [new Posting(issuance, -amount), new Posting(to, amount)],
                new LedgerReference(LedgerReferenceKind.AdminAdjustment, orderId)),
            Ct);

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.Admin.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromMinutes(5) }), new RecordingLogger<LedgerReconciler>());
}
