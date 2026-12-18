using Microsoft.Extensions.Options;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Lobby.QuestTesting;

namespace Platform.Ledger.Tests.Reconciliation;

/// <summary>
/// The generation-B quests' money (V775; ticket C, C3b): rewards paid and budget moves made through their stores reconcile clean — and the checks
/// saw them —; coins moved otherwise than a claim or a move says, a claim or a move without its coins, a key under another reference, and the
/// promotion budget moved by anything else are reported with their subject, each by its own check, and nothing else is.
/// </summary>
public sealed class QuestReconciliationTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rewards_and_moves_made_through_the_stores_reconcile_clean()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (me, _) = await PaidAsync(db);
        await DailyXocDiaWonAsync(db, me.Id);
        Assert.IsType<QuestClaimOutcome.Paid>(await StoreOver(db).ClaimAsync(me.Id, "D5", "daily", Ct));
        Assert.IsType<PromoBudgetOutcome.Done>(await BudgetOver(db).MoveAsync("take-back-1", -100_000, "worker:tester", "Back", Ct));
        Assert.IsType<PromoBudgetOutcome.Refused>(await BudgetOver(db).MoveAsync("take-back-2", -10_000_000, "worker:tester", "Too much", Ct));

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
        // The checks saw what they judged: two claims and their rewards, three moves and the two that moved coins.
        Assert.Equal("2 2 3 2", await db.ScalarAsync<string>(
            $"""
            SELECT concat_ws(' ', (SELECT count(*) FROM lobby.quest_claim),
                                  (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.QuestReward}),
                                  (SELECT count(*) FROM lobby.promo_budget_move),
                                  (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PromoBudgetMove}))
            """));
    }

    public static TheoryData<string, ReconciliationCheck> Wrongs => new()
    {
        { "coins under no claim", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "coins to another player", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "coins of another amount", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "coins issued, not out of the budget", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "a claim without its coins", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "a bot's claim", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "a quest's key under another reference", ReconciliationCheck.QuestRewardPaidAsItsClaimSays },
        { "a move done without its coins", ReconciliationCheck.PromoBudgetMovedAsItsMoveSays },
        { "coins of another amount than the move", ReconciliationCheck.PromoBudgetMovedAsItsMoveSays },
        { "coins for a move not done", ReconciliationCheck.PromoBudgetMovedAsItsMoveSays },
        { "a move's key under another reference", ReconciliationCheck.PromoBudgetMovedAsItsMoveSays },
        { "the budget moved by something else", ReconciliationCheck.PromoBudgetMovesOnlyByQuestsAndMoves },
    };

    /// <summary>Each wrong is reported by its own check with the quest, the move or the transaction — the mutation of every check, kept as a test.</summary>
    [Theory]
    [MemberData(nameof(Wrongs))]
    public async Task What_a_claim_or_a_move_does_not_say_is_reported_by_its_check(string wrong, ReconciliationCheck check)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var (me, other) = await PaidAsync(db);
        var day = QuestStore.PeriodOf(daily: true, Calendar.BusinessDayOf(DateTimeOffset.UtcNow));
        var key = $"quest:{other.Id}:D1:{day}";
        var budget = await db.Ledger.EnsureAccountAsync(AccountKind.PromoBudget, null, Ct);
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        var reward = new LedgerReference(LedgerReferenceKind.QuestReward, 1);
        var fill = await db.ScalarAsync<long>("SELECT min(id) FROM lobby.promo_budget_move");

        long subject = 1;
        switch (wrong)
        {
            case "coins under no claim":
                await PostAsync(db, key, TransactionKind.Transfer, budget, other.Main, 20_000, reward);
                break;
            case "coins to another player":
                await ClaimedAsync(db, other.Id, day, 20_000);
                await PostAsync(db, key, TransactionKind.Transfer, budget, me.Main, 20_000, reward);
                break;
            case "coins of another amount":
                await ClaimedAsync(db, other.Id, day, 20_000);
                await PostAsync(db, key, TransactionKind.Transfer, budget, other.Main, 20_001, reward);
                break;
            case "coins issued, not out of the budget":
                await ClaimedAsync(db, other.Id, day, 20_000);
                await PostAsync(db, key, TransactionKind.CoinIssue, issuance, other.Main, 20_000, reward);
                break;
            case "a claim without its coins":
                await ClaimedAsync(db, other.Id, day, 20_000);
                break;
            case "a bot's claim":
                // The person paid turned into a bot afterwards (as a wrong kind would read): a reward to a non-person.
                await ExecuteAsync(db, $"UPDATE identity.player SET kind = 2 WHERE id = {me.Id}");
                break;
            case "a quest's key under another reference":
                subject = (await PostAsync(db, key, TransactionKind.CoinIssue, issuance, other.Main, 20_000, null)).TransactionId;
                break;
            case "a move done without its coins":
                subject = await db.ScalarAsync<long>(
                    """
                    INSERT INTO lobby.promo_budget_move (request_key, amount, requested_by, note, status, budget_after, done_at)
                    VALUES ('ghost-move', 5000, 'worker:tester', 'Ghost', 1, 5000, now()) RETURNING id
                    """);
                break;
            case "coins of another amount than the move":
                subject = fill;
                await AsOwnerAsync(db, $"UPDATE lobby.promo_budget_move SET amount = 999999 WHERE id = {fill}");
                break;
            case "coins for a move not done":
                subject = await db.ScalarAsync<long>(
                    "INSERT INTO lobby.promo_budget_move (request_key, amount, requested_by, note) VALUES ('waiting-move', 5000, 'worker:tester', 'Waiting') RETURNING id");
                await PostAsync(db, $"promo-budget-move:{subject}", TransactionKind.CoinIssue, issuance, budget, 5_000, new LedgerReference(LedgerReferenceKind.PromoBudgetMove, subject));
                break;
            case "a move's key under another reference":
                subject = (await PostAsync(db, "promo-budget-move:999999", TransactionKind.CoinIssue, issuance, other.Main, 5_000, null)).TransactionId;
                break;
            case "the budget moved by something else":
                subject = (await PostAsync(db, "test:budget-leak", TransactionKind.Transfer, budget, other.Main, 1_000, null)).TransactionId;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(wrong), wrong, null);
        }

        var report = await Reconciler(db).RunAsync(Ct);

        Assert.Equal([$"{check} {subject}"], report.Violations.Select(v => $"{v.Check} {v.Subject}").Distinct());
    }

    /// <summary>The budget filled through the store, D1 done and claimed through the store by one player; another player with no claim.</summary>
    private static async Task<(TestPlayer Me, TestPlayer Other)> PaidAsync(TestDatabase db)
    {
        var world = new TaiXiuWorld(db);
        var me = await world.PlayerAsync(1_000_000, Ct);
        var other = await world.PlayerAsync(1_000_000, Ct);
        await FundAsync(db, 1_000_000);
        await DailyTaiXiuDoneAsync(db, me.Id);
        Assert.IsType<QuestClaimOutcome.Paid>(await StoreOver(db).ClaimAsync(me.Id, "D1", "daily", Ct));
        return (me, other);
    }

    private static Task ClaimedAsync(TestDatabase db, long playerId, string day, long amount) =>
        ExecuteAsync(db, $"INSERT INTO lobby.quest_claim (player_id, quest_id, daily, period, amount) VALUES ({playerId}, 1, true, '{day}', {amount})");

    private static Task<PostingResult> PostAsync(
        TestDatabase db, string key, TransactionKind kind, AccountId from, AccountId to, long amount, LedgerReference? reference) =>
        db.Ledger.PostAsync(LedgerCommand.Create(IdempotencyKey.From(key), kind, [new Posting(from, -amount), new Posting(to, amount)], reference), Ct);

    private static LedgerReconciler Reconciler(TestDatabase db) =>
        new(db.App, new OutboxMonitor(db.App), Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromMinutes(5) }), new RecordingLogger<LedgerReconciler>());
}
