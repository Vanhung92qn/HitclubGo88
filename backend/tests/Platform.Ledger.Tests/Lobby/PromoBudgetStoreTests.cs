using System.Text.Json;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using static Platform.Ledger.Tests.Lobby.QuestTesting;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The promotion budget's moves (<see cref="PromoBudgetStore"/>, the operator's <c>promo-budget-fund</c>; V775; the lead, C3b Q1) against real
/// PostgreSQL, as the runtime role: a move is one coin issue between coin_issuance and the budget, done once by its operator's key — run again,
/// the same move; with another content, a conflict that moves nothing —; one that would take back more than the budget holds is refused, nothing
/// moved. The command prints the budget after it and the transaction, nothing else.
/// </summary>
public sealed class PromoBudgetStoreTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// A fill: one coin issue keyed by the move, referenced as it, its two entries; the move done with the budget after it. Run again by its key —
    /// its outcome unknown the first time —: the same move, the same transaction, nothing moved twice.
    /// </summary>
    [Fact]
    public async Task A_move_fills_the_budget_once_and_run_again_by_its_key_is_the_same_move()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = BudgetOver(db);
        var coins = await CoinsIssuedAsync(db);

        var done = Assert.IsType<PromoBudgetOutcome.Done>(await store.MoveAsync("fill-2026-12-24", 500_000, "worker:operator", "First fill", Ct));

        Assert.Equal(500_000, done.BudgetAfter);
        Assert.Equal(500_000, await BudgetAsync(db));
        Assert.Equal(coins - 500_000, await CoinsIssuedAsync(db));
        var move = await db.ScalarAsync<long>("SELECT id FROM lobby.promo_budget_move");
        Assert.Equal(
            $"{done.TransactionId} {(short)TransactionKind.CoinIssue} promo-budget-move:{move} {LedgerReferenceKind.PromoBudgetMove} {move} 2",
            await db.ScalarAsync<string>(
                """
                SELECT concat_ws(' ', t.id, t.kind, t.idempotency_key, t.reference_kind, t.reference_id, (SELECT count(*) FROM ledger.entry AS e WHERE e.transaction_id = t.id))
                  FROM ledger.transaction AS t WHERE t.idempotency_key LIKE 'promo-budget-move:%'
                """));
        Assert.Equal("1 500000 worker:operator", await db.ScalarAsync<string>("SELECT concat_ws(' ', status, budget_after, requested_by) FROM lobby.promo_budget_move"));

        Assert.Equal(done, await store.MoveAsync("fill-2026-12-24", 500_000, "worker:operator", "First fill", Ct));
        Assert.Equal(500_000, await BudgetAsync(db));
        Assert.Equal("1 1", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM lobby.promo_budget_move) || ' ' || (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PromoBudgetMove})"));
    }

    /// <summary>One key run five times at once (a command sent again while the first still ran): one move, one transaction, every run told it is done.</summary>
    [Fact]
    public async Task One_key_run_at_once_moves_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = BudgetOver(db);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => store.MoveAsync("fill-at-once", 300_000, "worker:operator", "At once", Ct), Ct)));

        Assert.All(outcomes, outcome => Assert.Equal(300_000, Assert.IsType<PromoBudgetOutcome.Done>(outcome).BudgetAfter));
        Assert.Single(outcomes.Select(outcome => ((PromoBudgetOutcome.Done)outcome).TransactionId).Distinct());
        Assert.Equal(300_000, await BudgetAsync(db));
        Assert.Equal("1 1", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM lobby.promo_budget_move) || ' ' || (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PromoBudgetMove})"));
    }

    /// <summary>The key of a move done, sent with another amount, note or name: a conflict — nothing moved for it, the move of the key as it was.</summary>
    [Fact]
    public async Task The_key_of_a_move_with_another_content_is_a_conflict_that_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = BudgetOver(db);
        Assert.IsType<PromoBudgetOutcome.Done>(await store.MoveAsync("fill-one", 200_000, "worker:operator", "Fill", Ct));

        Assert.IsType<PromoBudgetOutcome.Conflict>(await store.MoveAsync("fill-one", 300_000, "worker:operator", "Fill", Ct));
        Assert.IsType<PromoBudgetOutcome.Conflict>(await store.MoveAsync("fill-one", 200_000, "worker:operator", "Another note", Ct));
        Assert.IsType<PromoBudgetOutcome.Conflict>(await store.MoveAsync("fill-one", 200_000, "admin:someone", "Fill", Ct));

        Assert.Equal(200_000, await BudgetAsync(db));
        Assert.Equal("1 1", await db.ScalarAsync<string>(
            $"SELECT (SELECT count(*) FROM lobby.promo_budget_move) || ' ' || (SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PromoBudgetMove})"));
    }

    /// <summary>
    /// Coins taken back: done within what the budget holds; refused beyond it — answered so, nothing moved, the key's answer the same when run
    /// again. A key, an amount or a name the table refuses is refused before anything is written.
    /// </summary>
    [Fact]
    public async Task Coins_taken_back_beyond_the_budget_are_refused_and_answered_so_nothing_moved()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = BudgetOver(db);
        Assert.IsType<PromoBudgetOutcome.Done>(await store.MoveAsync("fill-first", 100_000, "worker:operator", "Fill", Ct));
        Assert.Equal(60_000, Assert.IsType<PromoBudgetOutcome.Done>(await store.MoveAsync("take-back", -40_000, "worker:operator", "Back", Ct)).BudgetAfter);

        var refused = new PromoBudgetOutcome.Refused(PromoBudgetRefusal.ShortOfFunds);
        Assert.Equal(refused, await store.MoveAsync("take-too-much", -60_001, "worker:operator", "Too much", Ct));
        Assert.Equal(refused, await store.MoveAsync("take-too-much", -60_001, "worker:operator", "Too much", Ct));

        Assert.Equal(60_000, await BudgetAsync(db));
        Assert.Equal(
            $"2 {PromoBudgetStore.AnswerOf(PromoBudgetRefusal.ShortOfFunds)}",
            await db.ScalarAsync<string>("SELECT concat_ws(' ', status, answer) FROM lobby.promo_budget_move WHERE request_key = 'take-too-much'"));
        Assert.Equal(2L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PromoBudgetMove}"));

        foreach (var (key, amount, by) in new[] { ("k", 1L, "worker:operator"), ("fill two", 1L, "worker:operator"), ("fill-zero", 0L, "worker:operator"), ("fill-by", 1L, "operator") })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => store.MoveAsync(key, amount, by, "Wrong", Ct));
        }

        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.promo_budget_move"));
    }

    /// <summary>
    /// The command as the operator runs it: done, ONE line on the output — the budget after it and the transaction, no other key, nothing on the
    /// error stream (the lead, C3b); a conflict, a refusal and a line that is no command each their exit code, nothing on the output.
    /// </summary>
    [Fact]
    public async Task The_command_prints_the_budget_after_and_the_transaction_alone_and_answers_each_outcome_by_its_exit_code()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var store = BudgetOver(db);

        var (code, output, errors) = await RunAsync(store, "250000", "--key", "fill-cmd-1", "--by", "operator", "--note", "Quỹ tháng 12");
        Assert.Equal((PromoBudgetCommands.Done, ""), (code, errors));
        var line = Assert.Single(output.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        using (var printed = JsonDocument.Parse(line))
        {
            Assert.Equal(["budget_after", "transaction"], printed.RootElement.EnumerateObject().Select(property => property.Name));
            Assert.Equal(250_000, printed.RootElement.GetProperty("budget_after").GetInt64());
            Assert.Equal(
                await db.ScalarAsync<long>($"SELECT id FROM ledger.transaction WHERE reference_kind = {LedgerReferenceKind.PromoBudgetMove}"),
                printed.RootElement.GetProperty("transaction").GetInt64());
        }

        Assert.Equal("worker:operator Quỹ tháng 12", await db.ScalarAsync<string>("SELECT concat_ws(' ', requested_by, note) FROM lobby.promo_budget_move"));
        Assert.Equal((PromoBudgetCommands.Done, line + "\n"), Pick(await RunAsync(store, "250000", "--key", "fill-cmd-1", "--by", "operator", "--note", "Quỹ tháng 12")));
        Assert.Equal((PromoBudgetCommands.Conflict, ""), Pick(await RunAsync(store, "250001", "--key", "fill-cmd-1", "--by", "operator", "--note", "Quỹ tháng 12")));
        Assert.Equal((PromoBudgetCommands.Refused, ""), Pick(await RunAsync(store, "-250001", "--key", "take-cmd-1", "--by", "operator", "--note", "Back")));
        foreach (var wrong in new[]
                 {
                     new[] { "250000", "--key", "fill-cmd-2", "--by", "operator" },
                     ["abc", "--key", "fill-cmd-2", "--by", "operator", "--note", "x"],
                     ["250000", "--key", "fill-cmd-2", "--key", "fill-cmd-3", "--note", "x"],
                     ["250000", "--key", "fill-cmd-2", "--by", "operator", "--note", "x", "extra"],
                     ["250000", "--key", "k", "--by", "operator", "--note", "x"],
                 })
        {
            var (wrongCode, wrongOutput, wrongErrors) = await RunAsync(store, wrong);
            Assert.Equal((PromoBudgetCommands.CouldNotRun, ""), (wrongCode, wrongOutput));
            Assert.NotEmpty(wrongErrors);
        }

        Assert.Equal(250_000, await BudgetAsync(db));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.promo_budget_move"));
    }

    /// <summary>The runtime role writes a move's request and answers it; it never deletes one, nor changes what it asked.</summary>
    [Fact]
    public async Task A_move_is_never_deleted_nor_its_request_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.IsType<PromoBudgetOutcome.Done>(await BudgetOver(db).MoveAsync("fill-kept", 1_000, "worker:operator", "Kept", Ct));
        foreach (var change in new[] { "UPDATE lobby.promo_budget_move SET amount = 2000", "DELETE FROM lobby.promo_budget_move", "UPDATE lobby.promo_budget_move SET status = 2, answer = 'x'" })
        {
            await using var command = db.App.CreateCommand(change);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Contains(refused.SqlState, new[] { PostgresErrorCodes.InsufficientPrivilege, "QST01" });
        }

        Assert.Equal("1 1000", await db.ScalarAsync<string>("SELECT concat_ws(' ', status, amount) FROM lobby.promo_budget_move"));
    }

    private static (int Code, string Output) Pick((int Code, string Output, string Errors) run) => (run.Code, run.Output);

    private static async Task<(int Code, string Output, string Errors)> RunAsync(PromoBudgetStore store, params string[] arguments)
    {
        using var output = new StringWriter { NewLine = "\n" };
        using var errors = new StringWriter { NewLine = "\n" };
        var code = await PromoBudgetCommands.FundAsync(store, arguments, output, errors, Ct);
        return (code, output.ToString(), errors.ToString());
    }

    private static async Task<long> CoinsIssuedAsync(TestDatabase db) =>
        await db.Ledger.GetBalanceAsync(await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct), Ct);
}
