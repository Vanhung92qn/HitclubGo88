using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Lobby;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.MoneyAdjustments;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Lobby.QuestTesting;

namespace Platform.Ledger.Tests.Lobby;

/// <summary>
/// The promotion budget's admin page (<see cref="PromoBudgetAdmin"/>; V842 over V775; ticket 06 item 3) against real PostgreSQL, as the
/// admin host writes it and the worker carries it out: the page writes the move alone — it holds no right to say a move is done — and
/// <see cref="PromoBudgetService"/> moves the coins under the move's own key. The same request id is the same move, however often it is
/// sent; with another content it is refused and nothing is written.
/// </summary>
public sealed class PromoBudgetAdminTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The owner's order: written waiting, with no coin moved — the host could stop here — and carried out by a LATER pass, under the
    /// move's own key, once however many passes read it. The page cannot write a word of the answer.
    /// </summary>
    [Fact]
    public async Task An_order_of_the_page_is_carried_out_by_a_later_pass_and_only_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var request = Guid.NewGuid();

        var ordered = await admin.OrderAsync(request, 700_000, "Nạp quỹ đầu", actor, "owner", null, Ct);

        Assert.Equal(PromoBudgetOrderResult.Ordered, ordered.Result);
        var move = ordered.MoveId!.Value;
        // Written waiting, by the page's own key, and NOT a coin has moved: the admin host holds no right to the ledger.
        Assert.Equal(
            $"0 700000 admin:owner {PromoBudgetAdmin.KeyOf(request)}",
            await db.ScalarAsync<string>("SELECT concat_ws(' ', status, amount, requested_by, request_key) FROM lobby.promo_budget_move"));
        Assert.Equal(0, await BudgetAsync(db));
        Assert.Equal(0L, await TransactionsAsync(db));

        // The worker's pass, which the page waits for: one answer, the coins moved, the move saying what the budget holds.
        Assert.Equal(1, await ServiceOver(db).PassAsync(Ct));
        Assert.Equal(700_000, await BudgetAsync(db));
        Assert.Equal(
            "1 700000",
            await db.ScalarAsync<string>("SELECT concat_ws(' ', status, budget_after) FROM lobby.promo_budget_move"));
        Assert.Equal(1L, await TransactionsAsync(db));

        // A pass after it has nothing to do; and a pass that still holds the move it read before (a slow pass, two workers) carries it
        // out again under the same key: the ledger finds it applied, and no coin moves twice.
        Assert.Equal(0, await ServiceOver(db).PassAsync(Ct));
        Assert.IsType<PromoBudgetOutcome.Done>(await BudgetOver(db).CarryOutAsync(new PromoBudgetMove(move, 700_000), Ct));
        Assert.Equal(700_000, await BudgetAsync(db));
        Assert.Equal(1L, await TransactionsAsync(db));

        // The audit row of the page, once, named for what it is.
        Assert.Equal(
            "lobby.promo_budget.move",
            await db.ScalarAsync<string>($"SELECT string_agg(action, ' ' ORDER BY id) FROM audit.event WHERE target = 'promo-budget-move:{move}'"));

        // backoffice_app may write the four columns of a move and nothing else: it can never say one is done.
        await using var says = backoffice.CreateCommand("UPDATE lobby.promo_budget_move SET status = 1, budget_after = 9");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => says.ExecuteNonQueryAsync(Ct));
        Assert.Equal("42501", refused.SqlState);
    }

    /// <summary>
    /// The page's request id sent twice — a double click, a browser that sent it again, a code asked in between: ONE move, one
    /// transaction, one audit row. The second send is told the move it already has.
    /// </summary>
    [Fact]
    public async Task The_same_request_id_sent_again_is_the_same_move_and_the_coins_move_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var request = Guid.NewGuid();

        var first = await admin.OrderAsync(request, 250_000, "Nạp quỹ", actor, "owner", null, Ct);
        var again = await admin.OrderAsync(request, 250_000, "Nạp quỹ", actor, "owner", null, Ct);
        await ServiceOver(db).PassAsync(Ct);
        // And once more after the coins moved: still the same move, nothing new written.
        var afterwards = await admin.OrderAsync(request, 250_000, "Nạp quỹ", actor, "owner", null, Ct);

        Assert.Equal(first, again);
        Assert.Equal(first, afterwards);
        Assert.Equal(250_000, await BudgetAsync(db));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.promo_budget_move"));
        Assert.Equal(1L, await TransactionsAsync(db));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'lobby.promo_budget.move'"));
    }

    /// <summary>Five sends of one request id at once (a page that fired twice while the first was in flight): one move, one transaction.</summary>
    [Fact]
    public async Task One_request_id_sent_at_once_writes_one_move()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var request = Guid.NewGuid();

        var sent = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => Task.Run(() => admin.OrderAsync(request, 120_000, "Cùng lúc", actor, "owner", null, Ct), Ct)));
        await ServiceOver(db).PassAsync(Ct);

        // Every send is either the one move or "not known yet" — never a second move, and never a conflict.
        Assert.All(sent, one => Assert.NotEqual(PromoBudgetOrderResult.Conflict, one.Result));
        Assert.Single(sent.Where(one => one.MoveId is not null).Select(one => one.MoveId).Distinct());
        Assert.Equal(120_000, await BudgetAsync(db));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.promo_budget_move"));
        Assert.Equal(1L, await TransactionsAsync(db));
    }

    /// <summary>The same request id with another amount or note: refused, and NOTHING written — not the move, not an audit row.</summary>
    [Fact]
    public async Task The_same_request_id_with_another_content_is_refused_and_writes_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var request = Guid.NewGuid();
        await admin.OrderAsync(request, 500_000, "Nạp quỹ", actor, "owner", null, Ct);

        Assert.Equal(PromoBudgetOrderResult.Conflict, (await admin.OrderAsync(request, 500_001, "Nạp quỹ", actor, "owner", null, Ct)).Result);
        Assert.Equal(PromoBudgetOrderResult.Conflict, (await admin.OrderAsync(request, 500_000, "Nạp quỹ khác", actor, "owner", null, Ct)).Result);

        Assert.Equal(
            "1 500000 Nạp quỹ",
            await db.ScalarAsync<string>("SELECT concat_ws(' ', count(*), max(amount), max(note)) FROM lobby.promo_budget_move"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'lobby.promo_budget.move'"));

        // An amount or a note the table would refuse never reaches it.
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.OrderAsync(Guid.NewGuid(), 0, "Không", actor, "owner", null, Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => admin.OrderAsync(Guid.NewGuid(), 10, "   ", actor, "owner", null, Ct));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM lobby.promo_budget_move"));
    }

    /// <summary>Taking back more than the budget holds: the move is answered refused, with words, and not a coin moves.</summary>
    [Fact]
    public async Task Taking_back_more_than_the_budget_holds_is_refused_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        await FundAsync(db, 100_000);

        var ordered = await admin.OrderAsync(Guid.NewGuid(), -100_001, "Rút quá tay", actor, "owner", null, Ct);
        Assert.Equal(1, await ServiceOver(db).PassAsync(Ct));

        Assert.Equal(100_000, await BudgetAsync(db));
        Assert.Equal(
            $"2 {PromoBudgetStore.AnswerOf(PromoBudgetRefusal.ShortOfFunds)}",
            await db.ScalarAsync<string>($"SELECT concat_ws(' ', status, answer) FROM lobby.promo_budget_move WHERE id = {ordered.MoveId!.Value}"));
        // The fill alone wrote to the ledger; the refusal wrote nothing there.
        Assert.Equal(1L, await TransactionsAsync(db));

        // And what the budget has left is the owner's to take back.
        var back = await admin.OrderAsync(Guid.NewGuid(), -100_000, "Rút hết", actor, "owner", null, Ct);
        Assert.Equal(1, await ServiceOver(db).PassAsync(Ct));
        Assert.Equal(0, await BudgetAsync(db));
        Assert.Equal("1 0", await db.ScalarAsync<string>($"SELECT concat_ws(' ', status, budget_after) FROM lobby.promo_budget_move WHERE id = {back.MoveId!.Value}"));
    }

    /// <summary>What the page reads: the budget, what the quests have been paid (all and today), the moves newest first, by pages.</summary>
    [Fact]
    public async Task The_page_reads_the_budget_what_the_quests_were_paid_and_the_moves_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = AdminOver(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        var me = await new TaiXiuWorld(db).PlayerAsync(1_000_000, Ct);
        await FundAsync(db, 1_000_000);

        // A quest paid out of the budget, and two moves of the page.
        await DailyTaiXiuDoneAsync(db, me.Id);
        var paid = Assert.IsType<QuestClaimOutcome.Paid>(await StoreOver(db).ClaimAsync(me.Id, "D1", "daily", Ct));
        await admin.OrderAsync(Guid.NewGuid(), 200_000, "Nạp thêm", actor, "owner", null, Ct);
        await admin.OrderAsync(Guid.NewGuid(), -50_000, "Rút bớt", actor, "owner", null, Ct);
        await ServiceOver(db).PassAsync(Ct);

        var board = JsonDocument.Parse(await admin.BoardAsync(Ct)).RootElement;
        Assert.Equal(1_000_000 - paid.Amount + 200_000 - 50_000, board.GetProperty("budget").GetInt64());
        Assert.Equal(paid.Amount, board.GetProperty("paid").GetInt64());
        Assert.Equal(paid.Amount, board.GetProperty("paidToday").GetInt64());
        Assert.Equal(1, board.GetProperty("claims").GetInt32());
        Assert.Equal(0, board.GetProperty("waiting").GetInt32());
        // The fill of the test is the worker's; the page's two moves are counted the same way.
        Assert.Equal(1_200_000, board.GetProperty("filled").GetInt64());
        Assert.Equal(50_000, board.GetProperty("taken").GetInt64());

        // Newest first, and the next page carries on from the last id — the two pages together are the three moves, each once.
        var first = JsonDocument.Parse(await admin.MovesAsync(null, 2, Ct)).RootElement;
        Assert.Equal([-50_000, 200_000], first.EnumerateArray().Select(row => row.GetProperty("amount").GetInt64()));
        Assert.Equal("admin:owner", first[0].GetProperty("requestedBy").GetString());
        var next = JsonDocument.Parse(await admin.MovesAsync(first[1].GetProperty("id").GetInt64(), 2, Ct)).RootElement;
        Assert.Equal([1_000_000L], next.EnumerateArray().Select(row => row.GetProperty("amount").GetInt64()));
        Assert.Equal("worker:tester", next[0].GetProperty("requestedBy").GetString());

        // And one move on its own, which the page asks until the worker has answered it.
        var one = JsonDocument.Parse((await admin.MoveAsync(first[0].GetProperty("id").GetInt64(), Ct))!).RootElement;
        Assert.Equal((1, "Rút bớt"), (one.GetProperty("status").GetInt32(), one.GetProperty("note").GetString()));
        Assert.Null(await admin.MoveAsync(9_999_999, Ct));
    }

    private static PromoBudgetAdmin AdminOver(NpgsqlDataSource backoffice) => new(backoffice, Calendar, TimeProvider.System);

    private static PromoBudgetService ServiceOver(TestDatabase db) =>
        new(BudgetOver(db), NullLogger<PromoBudgetService>.Instance, TimeProvider.System);

    private static Task<long> TransactionsAsync(TestDatabase db) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {(short)LedgerReferenceKind.PromoBudgetMove}");
}
