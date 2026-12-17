using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Infrastructure.Tables;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.Tables;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// THE RECONCILIATION OF THE HOUSE'S LEG OF A CARD ROUND (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.6 item 5, V761) against rounds played
/// through the real store: a round the house paid into reconciles clean, and the checks saw it; then each break — a row rewritten as
/// the OWNER, an entry moved — is reported by the check it breaks, naming the round, and by nothing else. The last wall of a house leg
/// that leaked into a game the house pays nothing (§18.7): the round's rows and postings agree, and its game's bound does not.
/// </summary>
public sealed class CardRoundHousePaidReconciliationTests(PostgresFixture fixture)
{
    private const long HouseCapital = 8_000_000_000_000_031;

    private const short Bound = 3;

    private const long Bonus = Bound * CardTableWorld.Stake;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Game 1 given Cào Rùa's bound (3) and the tests' game of the table stack the same: a round the house paid its three stakes into
    /// (Ann won it, Cat lost it and holds the bonus), a round it paid nothing into, a round voided, a round of the table stack settled.
    /// </summary>
    private sealed record Played(CardTableStackWorld Stack, long Paid, long Plain, long Voided, long Stacked, TestPlayer Cat)
    {
        public CardTableWorld World => Stack.Cards;
    }

    private static async Task<Played> PlayAsync(TestDatabase db)
    {
        var stack = await CardTableStackWorld.CreateAsync(db);
        var world = stack.Cards;
        await world.AsOwnerAsync($"UPDATE game.card_game SET house_bonus_stakes = {Bound} WHERE game_id IN ({CardTableWorld.Game}, {CardTableStackWorld.Game})");
        var p = new TestPlayer[9];
        for (var i = 0; i < p.Length; i++)
        {
            p[i] = await world.PlayerAsync();
        }

        var (_, paid) = await world.HeldAsync(p[0], p[1], p[2]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
            new SettleRequest(world.Host, paid, [new SeatSettlement(0, 1_960, 40, 1, 0), new SeatSettlement(1, -1_000, 0, 1, 0), new SeatSettlement(2, -1_000 + Bonus, 0, 1, 0)],
                2_000, 40, 1, new byte[] { 5 }, HousePaid: Bonus),
            Ct));
        var (_, plain) = await world.HeldAsync(p[3], p[4]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(world.SettlementOf(plain, 7_000, -7_000, 7_000), Ct));
        var (_, voided) = await world.HeldAsync(p[5], p[6]);
        Assert.IsType<MoneyOutcome<VoidedRound, VoidRefusal>.Applied>(await world.Store.VoidAsync(voided, VoidReason.Stop, CardTableWorld.Refunded, Ct));
        var (table, rows) = await stack.TableOfAsync(p[7], p[8]);
        await stack.BuyAsync(table, rows[0], 0, p[7], 0, 30_000);
        await stack.BuyAsync(table, rows[1], 1, p[8], 0, 30_000);
        var (stacked, _) = await stack.DealtAsync(table, p[7], p[8]);
        Assert.IsType<MoneyOutcome<SettledRound, SettleRefusal>.Applied>(await world.Store.SettleAsync(
            new SettleRequest(world.Host, stacked, [new SeatSettlement(0, 1_000, 0, 3, 0), new SeatSettlement(1, -1_000, 0, 3, 1)], 0, 0, 1, new byte[] { 9 }),
            Ct));
        return new Played(stack, paid, plain, voided, stacked, p[2]);
    }

    /// <summary>§18.6 item 2: the reconciliation is clean over a round the house paid into — before and after the rake is collected — and saw it.</summary>
    [Fact]
    public async Task A_round_the_house_paid_into_reconciles_clean_and_the_reconciliation_saw_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var (reconciler, log) = CreateReconciler(db);

        var before = await reconciler.RunAsync(Ct);
        Assert.IsType<MoneyOutcome<CollectedRake, RakeCollectionRefusal>.Applied>(await played.World.Store.CollectPendingRakeAsync(Ct));
        var after = await reconciler.RunAsync(Ct);

        Assert.True(before.IsClean, Describe(before));
        Assert.True(after.IsClean, Describe(after));
        Assert.Equal($"1:{Bonus}", await db.ScalarAsync<string>("SELECT count(*) || ':' || sum(house_paid) FROM game.card_round WHERE house_paid > 0"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.entry WHERE account_id = {HouseCapital} AND amount = {-Bonus}"));
        Assert.DoesNotContain(log.Records, record => record.Level >= LogLevel.Warning);
    }

    /// <summary>§18.6 item 5 (and §18.7's first mutation): what the round's row says the house paid, rewritten a coin up — the rows and the postings both.</summary>
    [Fact]
    public async Task What_the_house_paid_rewritten_on_the_rounds_row_is_reported_by_the_rows_and_by_the_postings()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.card_round SET house_paid = house_paid + 1 WHERE id = {played.Paid}");

        var report = await AssertBrokenAsync(
            db,
            (ReconciliationCheck.CardRoundRowsAddUp, played.Paid),
            (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.Paid));
        Assert.Contains(
            $"the nets and the rake sum to {Bonus}, not to the {Bonus + 1} the house paid",
            report.Violations.Single(v => v.Check == ReconciliationCheck.CardRoundRowsAddUp).Detail,
            StringComparison.Ordinal);
    }

    /// <summary>§18.6 item 5: the capital's entry of the settlement moved a coin onto the receiver's main account — the right total, the wrong accounts.</summary>
    [Fact]
    public async Task A_house_capital_entry_rewritten_is_reported_by_the_postings()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var settle = await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE idempotency_key = 'tx:card-settle:{played.Paid}'");
        await CorruptAsync(
            db,
            $"UPDATE ledger.entry SET amount = amount - 1 WHERE transaction_id = {settle} AND account_id = {HouseCapital}",
            $"UPDATE ledger.entry SET amount = amount + 1 WHERE transaction_id = {settle} AND account_id = {played.Cat.Main.Value}",
            $"UPDATE ledger.account SET balance = balance - 1 WHERE id = {HouseCapital}",
            $"UPDATE ledger.account SET balance = balance + 1 WHERE id = {played.Cat.Main.Value}");

        await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundPostsWhatItsRowsSay, played.Paid));
    }

    /// <summary>
    /// The last wall of a house leg that leaked (§18.7: the frame's check, the brake and GAM20 taken away in turn): the round's rows and
    /// postings agree to the coin — the leak wrote them both — but its game lets the house pay it nothing. Here: game 1's bound brought
    /// back to 0 under the round the house paid. The rows report it, alone.
    /// </summary>
    [Fact]
    public async Task A_round_the_house_paid_at_a_game_whose_bound_is_0_is_reported_by_the_rows_alone()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        await CorruptAsync(db, $"UPDATE game.card_game SET house_bonus_stakes = 0 WHERE game_id = {CardTableWorld.Game}");

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundRowsAddUp, played.Paid));
        Assert.Contains($"the house paid {Bonus}, not within 0 and 0", report.Violations[0].Detail, StringComparison.Ordinal);
    }

    /// <summary>
    /// A round paid by the house that is not a settled round of the hold model — what ck_card_round_house_paid refuses whoever asks:
    /// the owner drops it, writes the row, and adds it back NOT VALID. A voided round, a round of the table stack: the rows report each.
    /// </summary>
    [Theory]
    [InlineData("a voided round")]
    [InlineData("a settled round of the table stack")]
    public async Task A_round_paid_by_the_house_that_is_not_a_settled_round_of_the_hold_model_is_reported_by_the_rows(string what)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var played = await PlayAsync(db);
        var round = what == "a voided round" ? played.Voided : played.Stacked;
        await CorruptAsync(
            db,
            "ALTER TABLE game.card_round DROP CONSTRAINT ck_card_round_house_paid",
            $"UPDATE game.card_round SET house_paid = 1000 WHERE id = {round}",
            "ALTER TABLE game.card_round ADD CONSTRAINT ck_card_round_house_paid CHECK (house_paid >= 0 AND (house_paid = 0 OR (status = 2 AND money_model = 1))) NOT VALID");

        var report = await AssertBrokenAsync(db, (ReconciliationCheck.CardRoundRowsAddUp, round));
        Assert.Contains("the house paid 1000 into a round that is not a settled round of the hold model", report.Violations[0].Detail, StringComparison.Ordinal);
    }

    private static async Task<ReconciliationReport> AssertBrokenAsync(TestDatabase db, params (ReconciliationCheck Check, long? Subject)[] expected)
    {
        var (reconciler, log) = CreateReconciler(db);
        var report = await reconciler.RunAsync(Ct);
        Assert.False(report.IsClean);
        Assert.Equal(
            expected.Select(e => $"{e.Check} {e.Subject}").Order(StringComparer.Ordinal),
            report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));
        foreach (var violation in report.Violations)
        {
            Assert.Contains(log.Records, record => record.Level == LogLevel.Error && record.Message.Contains(violation.Detail, StringComparison.Ordinal));
        }

        return report;
    }

    private static (LedgerReconciler Reconciler, RecordingLogger<LedgerReconciler> Log) CreateReconciler(TestDatabase db)
    {
        var log = new RecordingLogger<LedgerReconciler>();
        var options = new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) };
        return (new LedgerReconciler(db.App, new OutboxMonitor(db.App), Options.Create(options), log), log);
    }

    /// <summary>Rewrites rows as the database owner, triggers off — the only way such a state can arise.</summary>
    private static async Task CorruptAsync(TestDatabase db, params string[] statements)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(Ct);
        }

        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            var changed = await command.ExecuteNonQueryAsync(Ct);
            Assert.True(sql.StartsWith("ALTER", StringComparison.Ordinal) || changed >= 1, sql);
        }

        await transaction.CommitAsync(Ct);
    }

    private static string Describe(ReconciliationReport report) =>
        string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}"));
}
