using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.MoneyAdjustments;

/// <summary>
/// The admin's money adjustments (V475; docs/THIET-KE-NAP-RUT.md §2) against real PostgreSQL, as the real roles: the admin host
/// (backoffice_app) writes an order through its function and never the ledger; the worker (the runtime role) carries it out in ONE
/// coin issue between coin_issuance and the person's main account, with the order's row turned done in the same transaction. Taking
/// more than the main account holds is refused under the lock and moves nothing; a request sent again is the same order; a pass that
/// finds its order answered moves nothing; an attempt cut before its commit leaves the order waiting, and the next pass moves the
/// coins once.
/// </summary>
public sealed class MoneyAdjustmentTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_to_add_coins_is_one_coin_issue_into_the_main_account_and_the_order_says_done()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var actor = await AdminUserAsync(db);
        var issuedBefore = await IssuanceAsync(db);

        var ordered = await new MoneyAdjustmentAdmin(backoffice).OrderAsync(Guid.NewGuid(), player.Id, 5_000, "thưởng thử", actor, "owner", null, Ct);
        Assert.Equal(MoneyAdjustmentOrderResult.Ordered, ordered.Result);
        var id = ordered.OrderId!.Value;
        Assert.Equal("1 ", await RowAsync(db, id));

        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.Equal(15_000L, await MainAsync(db, player.Id));
        Assert.Equal(issuedBefore - 5_000, await IssuanceAsync(db));
        Assert.Equal("2 15000", await RowAsync(db, id));
        Assert.Equal(
            $"kind 10, key admin-adjust:{id}, entries [1:{player.Id}:5000, 90::-5000]",
            await TransactionOfAsync(db, id));
        // Its outbox message: the worker pushes the new balance to the player's lobbies (cmd 310) as for any posting.
        Assert.Equal(1L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM outbox.message WHERE (payload::jsonb ->> 'transactionId')::bigint = (SELECT t.id FROM ledger.transaction AS t WHERE t.reference_kind = 35 AND t.reference_id = {id})"));
        // And its one audit row: who, what, on whom.
        Assert.Equal(
            $"player.money.adjust player:{player.Id} {actor} 5000",
            await db.ScalarAsync<string>("SELECT e.action || ' ' || e.target || ' ' || e.actor_user_id || ' ' || (e.detail ->> 'amount') FROM audit.event AS e WHERE e.action = 'player.money.adjust'"));
    }

    /// <summary>
    /// Adding coins mails the player "you were credited", written in the money transaction (outbox with the entries) — once, even when the
    /// order is carried out again under its key (mutation: send the mail after the commit, or on a replay, and this turns red).
    /// </summary>
    [Fact]
    public async Task Adding_coins_mails_the_player_once_even_on_a_replay()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        await OrderAsync(backoffice, db, player.Id, 5_000);
        var order = Assert.Single(await Store(db).ReadToCarryOutAsync(10, Ct));

        Assert.IsType<MoneyAdjustmentOutcome.Done>(await Store(db).CarryOutAsync(order, Ct));
        Assert.Equal(
            $"Hệ thống|Cộng tiền thành công|Tài khoản của bạn vừa được cộng 5.000đ. Mã giao dịch: {MoneyCode.Of(order.Id)}. Số dư hiện tại: 15.000đ. Chúc bạn chơi vui vẻ!",
            await db.ScalarAsync<string>($"SELECT sender || '|' || title || '|' || content FROM lobby.mail WHERE player_id = {player.Id}"));

        // A replay (the same key) runs no work: no second mail.
        Assert.True(Assert.IsType<MoneyAdjustmentOutcome.Done>(await Store(db).CarryOutAsync(order, Ct)).Replayed);
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {player.Id}"));
    }

    /// <summary>Taking coins mails nothing (the owner, 2026-11-23): only a cộng tells the player.</summary>
    [Fact]
    public async Task Taking_coins_mails_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);

        await OrderAsync(backoffice, db, player.Id, -3_000);
        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM lobby.mail WHERE player_id = {player.Id}"));
    }

    [Fact]
    public async Task An_order_to_take_coins_takes_them_back_into_coin_issuance()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var issuedBefore = await IssuanceAsync(db);

        var id = await OrderAsync(backoffice, db, player.Id, -4_000);
        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.Equal(6_000L, await MainAsync(db, player.Id));
        Assert.Equal(issuedBefore + 4_000, await IssuanceAsync(db));
        Assert.Equal("2 6000", await RowAsync(db, id));
        Assert.Equal($"kind 10, key admin-adjust:{id}, entries [1:{player.Id}:-4000, 90::4000]", await TransactionOfAsync(db, id));
    }

    /// <summary>Taking the whole balance is allowed; one coin more is refused under the lock, and nothing moves (mutation: drop the check).</summary>
    [Theory]
    [InlineData(-10_000L, "2 0")]
    [InlineData(-10_001L, "3 Từ chối: ví chính không đủ tiền để trừ. Không có gì thay đổi.")]
    public async Task Taking_more_than_the_main_account_holds_is_refused_and_moves_nothing(long amount, string row)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var issuedBefore = await IssuanceAsync(db);

        var id = await OrderAsync(backoffice, db, player.Id, amount);
        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.Equal(row, await RowAsync(db, id));
        var moved = row.StartsWith('2');
        Assert.Equal(moved ? 0L : 10_000L, await MainAsync(db, player.Id));
        Assert.Equal(moved ? issuedBefore + 10_000 : issuedBefore, await IssuanceAsync(db));
        Assert.Equal(moved ? 1L : 0L, await TransactionsOfAsync(db, id));
    }

    /// <summary>The page's click sent again is the same order; the same id with another content is refused loudly (rule 3).</summary>
    [Fact]
    public async Task The_same_request_is_the_same_order_and_another_content_under_it_is_a_conflict()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var actor = await AdminUserAsync(db);
        var admin = new MoneyAdjustmentAdmin(backoffice);
        var request = Guid.NewGuid();

        var first = await admin.OrderAsync(request, player.Id, 2_000, "lý do", actor, "owner", null, Ct);
        var again = await admin.OrderAsync(request, player.Id, 2_000, "lý do", actor, "owner", null, Ct);
        var otherAmount = await admin.OrderAsync(request, player.Id, 3_000, "lý do", actor, "owner", null, Ct);
        var otherReason = await admin.OrderAsync(request, player.Id, 2_000, "khác", actor, "owner", null, Ct);

        Assert.Equal(MoneyAdjustmentOrderResult.Ordered, first.Result);
        Assert.Equal(first, again);
        Assert.Equal(new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.Conflict, null), otherAmount);
        Assert.Equal(new MoneyAdjustmentOrdered(MoneyAdjustmentOrderResult.Conflict, null), otherReason);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust"));

        Assert.Equal(1, await Service(db).PassAsync(Ct));
        Assert.Equal(12_000L, await MainAsync(db, player.Id));
    }

    /// <summary>Only a person's coins: a bot is refused at the admin host, and by the worker if an order for one exists anyway.</summary>
    [Fact]
    public async Task Only_a_persons_main_account_is_adjusted()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var world = new TaiXiuWorld(db);
        var bot = await world.PlayerAsync(10_000, Ct);
        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        var actor = await AdminUserAsync(db);
        var admin = new MoneyAdjustmentAdmin(backoffice);

        Assert.Equal(MoneyAdjustmentOrderResult.NotAPerson, (await admin.OrderAsync(Guid.NewGuid(), bot.Id, 1_000, "x", actor, "owner", null, Ct)).Result);
        Assert.Equal(MoneyAdjustmentOrderResult.NotFound, (await admin.OrderAsync(Guid.NewGuid(), 987_654_321, 1_000, "x", actor, "owner", null, Ct)).Result);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust"));

        // Written past the admin host (as the owner): the worker reads the kind in its own transaction, and refuses.
        var planted = await db.ScalarAsync<long>(
            $"INSERT INTO game.admin_money_adjust (request_id, player_id, amount, reason, source, created_by, status) VALUES (gen_random_uuid(), {bot.Id}, 1000, 'x', 1, 'admin:x', 1) RETURNING id");
        Assert.Equal(1, await Service(db).PassAsync(Ct));
        Assert.Equal("3 Từ chối: tài khoản không phải người chơi (bot hoặc tên đám đông).", await RowAsync(db, planted));
        Assert.Equal(10_000L, await MainAsync(db, bot.Id));
        Assert.Equal(0L, await TransactionsOfAsync(db, planted));
    }

    /// <summary>Two passes on one order (two workers, or one pass read before another answered): the coins move once.</summary>
    [Fact]
    public async Task An_order_carried_out_twice_at_once_moves_its_coins_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var id = await OrderAsync(backoffice, db, player.Id, 7_000);
        var order = Assert.Single(await Store(db).ReadToCarryOutAsync(10, Ct));

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var both = Enumerable.Range(0, 2)
            .Select(_ => Task.Run(async () => { await start.Task; return await Store(db).CarryOutAsync(order, Ct); }, Ct))
            .ToList();
        start.SetResult();
        var outcomes = await Task.WhenAll(both);

        Assert.All(outcomes, outcome => Assert.Equal(17_000L, Assert.IsType<MoneyAdjustmentOutcome.Done>(outcome).BalanceAfter));
        Assert.Single(outcomes, outcome => ((MoneyAdjustmentOutcome.Done)outcome).Replayed);
        Assert.Equal(17_000L, await MainAsync(db, player.Id));
        Assert.Equal(1L, await TransactionsOfAsync(db, id));
        Assert.Equal("2 17000", await RowAsync(db, id));

        // And once more, long after: the key is applied, nothing moves.
        Assert.True(Assert.IsType<MoneyAdjustmentOutcome.Done>(await Store(db).CarryOutAsync(order, Ct)).Replayed);
        Assert.Equal(17_000L, await MainAsync(db, player.Id));
    }

    /// <summary>
    /// A pass that read the order before another refused it, and finds the coins there now, moves nothing: the order says refused, so
    /// its coins never moved (mutation: the done update without "status = 1").
    /// </summary>
    [Fact]
    public async Task A_refused_order_is_never_carried_out_by_a_pass_that_read_it_before()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(1_000, Ct);
        var id = await OrderAsync(backoffice, db, player.Id, -5_000);
        var stale = Assert.Single(await Store(db).ReadToCarryOutAsync(10, Ct));

        Assert.IsType<MoneyAdjustmentOutcome.Refused>(await Store(db).CarryOutAsync(stale, Ct));
        var issuance = await db.Ledger.EnsureAccountAsync(AccountKind.CoinIssuance, null, Ct);
        await db.Ledger.PostAsync(Commands.Issue("issue:after-the-refusal", issuance, player.Main, 10_000), Ct);

        Assert.IsType<MoneyAdjustmentOutcome.Gone>(await Store(db).CarryOutAsync(stale, Ct));

        Assert.Equal(11_000L, await MainAsync(db, player.Id));
        Assert.Equal(0L, await TransactionsOfAsync(db, id));
        Assert.StartsWith("3 ", await RowAsync(db, id), StringComparison.Ordinal);
    }

    /// <summary>
    /// The session dies before the COMMIT: the outcome is unknown, the order waits — never refused, never retried under a new key — and
    /// the next pass moves the coins once (mutation: read "unknown" as "refused").
    /// </summary>
    [Fact]
    public async Task An_attempt_cut_before_its_commit_leaves_the_order_waiting_and_the_next_pass_moves_the_coins_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var id = await OrderAsync(backoffice, db, player.Id, 3_000);
        var fault = new OneShotFault(
            LedgerFaultPoint.BeforeCommit,
            async (connection, ct) => Assert.True(await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct)));
        db.Ledger.FaultInjector = fault.InjectAsync;
        var service = Service(db);

        Assert.Equal(0, await service.PassAsync(Ct));
        Assert.True(fault.Fired);
        Assert.Equal("1 ", await RowAsync(db, id));
        Assert.Equal(10_000L, await MainAsync(db, player.Id));

        Assert.Equal(1, await service.PassAsync(Ct));
        Assert.Equal("2 13000", await RowAsync(db, id));
        Assert.Equal(13_000L, await MainAsync(db, player.Id));
        Assert.Equal(1L, await TransactionsOfAsync(db, id));
    }

    /// <summary>
    /// Adds and takes racing on one player from three workers at once: never below zero, every order done or refused, and the
    /// main balance is the start plus exactly the done orders.
    /// </summary>
    [Fact]
    public async Task Adds_and_takes_racing_on_one_player_never_overdraw_and_add_up()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var ids = new List<long>();
        for (var i = 0; i < 30; i++)
        {
            ids.Add(await OrderAsync(backoffice, db, player.Id, i % 2 == 0 ? 3_000 : -4_000 - (i * 137 % 2_000)));
        }

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workers = Enumerable.Range(0, 3)
            .Select(_ => Task.Run(async () =>
            {
                await start.Task;
                var service = Service(db);
                for (var pass = 0; pass < 20 && await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust WHERE status = 1") > 0; pass++)
                {
                    await service.PassAsync(Ct);
                }
            }, Ct))
            .ToList();
        start.SetResult();
        await Task.WhenAll(workers);

        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust WHERE status NOT IN (2, 3)"));
        var done = await db.ScalarAsync<long>("SELECT coalesce(sum(amount), 0)::bigint FROM game.admin_money_adjust WHERE status = 2");
        Assert.Equal(10_000L + done, await MainAsync(db, player.Id));
        Assert.True(await MainAsync(db, player.Id) >= 0);
        Assert.Equal(
            await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust WHERE status = 2"),
            await db.ScalarAsync<long>("SELECT count(*) FROM ledger.transaction WHERE reference_kind = 35"));
        Assert.True(await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust WHERE status = 3") > 0, "some takes must have found the account short");
    }

    [Fact]
    public async Task The_page_reads_the_orders_newest_first_by_player_by_id_or_by_direction()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(10_000, Ct);
        var other = await world.PlayerAsync(10_000, Ct);
        var first = await OrderAsync(backoffice, db, player.Id, 1_000);
        var second = await OrderAsync(backoffice, db, player.Id, -500);
        var third = await OrderAsync(backoffice, db, other.Id, 9_000);
        await Service(db).PassAsync(Ct);
        var admin = new MoneyAdjustmentAdmin(backoffice);

        var ofPlayer = JsonNode.Parse(await admin.ListAsync(player.Id, null, null, 50, Ct))!.AsArray();
        Assert.Equal([second, first], ofPlayer.Select(o => (long)o!["id"]!));
        Assert.Equal((-500L, 2, 10_500L, "admin:owner", "user" + player.Id), ((long)ofPlayer[0]!["amount"]!, (int)ofPlayer[0]!["status"]!, (long)ofPlayer[0]!["balanceAfter"]!, (string)ofPlayer[0]!["createdBy"]!, (string)ofPlayer[0]!["username"]!));

        Assert.Equal([first], JsonNode.Parse(await admin.ListAsync(null, first, null, 50, Ct))!.AsArray().Select(o => (long)o!["id"]!));
        Assert.Equal(3, JsonNode.Parse(await admin.ListAsync(null, null, null, 50, Ct))!.AsArray().Count);
        Assert.Equal([first], JsonNode.Parse(await admin.ListAsync(player.Id, null, second, 50, Ct))!.AsArray().Select(o => (long)o!["id"]!));

        // Coins in and coins out, listed apart (the admin page's "Cộng" and "Trừ"; a request's "Nạp" and "Rút").
        Assert.Equal([third, first], JsonNode.Parse(await admin.ListAsync(null, null, null, 50, Ct, direction: 1))!.AsArray().Select(o => (long)o!["id"]!));
        Assert.Equal([second], JsonNode.Parse(await admin.ListAsync(null, null, null, 50, Ct, direction: -1))!.AsArray().Select(o => (long)o!["id"]!));
        Assert.Empty(JsonNode.Parse(await admin.ListAsync(null, null, null, 50, Ct, direction: 2))!.AsArray());

        // Every order carries its transaction code — what the player reads — beside its id (the owner, 2026-11-23).
        Assert.Equal(
            [MoneyCode.Of(third), MoneyCode.Of(second), MoneyCode.Of(first)],
            JsonNode.Parse(await admin.ListAsync(null, null, null, 50, Ct))!.AsArray().Select(o => (string)o!["code"]!));
    }

    /// <summary>
    /// The admin host writes orders only through its function, and moves no coin; the worker answers an order and cannot change what it
    /// says; the function's owner is a NOLOGIN role that is a member of nothing (CLAUDE.md §3.3).
    /// </summary>
    [Fact]
    public async Task The_order_is_written_only_through_its_function_whose_owner_is_a_nologin_role_of_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal(
            "admin_money_adjust_list:admin_board_reader,admin_order_money_adjust:money_adjuster",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ':' || r.rolname, ',' ORDER BY p.proname)
                  FROM pg_proc AS p JOIN pg_roles AS r ON r.oid = p.proowner
                 WHERE p.pronamespace = 'game'::regnamespace AND p.prosecdef AND p.proname IN ('admin_order_money_adjust', 'admin_money_adjust_list')
                """));
        Assert.Equal(1L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles
             WHERE rolname = 'money_adjuster'
               AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members WHERE member = 'money_adjuster'::regrole OR roleid = 'money_adjuster'::regrole"));

        Assert.Equal(
            "backoffice select f, insert f, update f; app select t, insert f, update amount f, update status t; adjuster update f",
            await db.ScalarAsync<string>(
                """
                SELECT format('backoffice select %s, insert %s, update %s; app select %s, insert %s, update amount %s, update status %s; adjuster update %s',
                              CASE WHEN has_table_privilege('backoffice_app', 'game.admin_money_adjust', 'SELECT') THEN 't' ELSE 'f' END,
                              CASE WHEN has_table_privilege('backoffice_app', 'game.admin_money_adjust', 'INSERT') THEN 't' ELSE 'f' END,
                              CASE WHEN has_table_privilege('backoffice_app', 'game.admin_money_adjust', 'UPDATE') THEN 't' ELSE 'f' END,
                              CASE WHEN has_table_privilege('platform_app', 'game.admin_money_adjust', 'SELECT') THEN 't' ELSE 'f' END,
                              CASE WHEN has_table_privilege('platform_app', 'game.admin_money_adjust', 'INSERT') THEN 't' ELSE 'f' END,
                              CASE WHEN has_column_privilege('platform_app', 'game.admin_money_adjust', 'amount', 'UPDATE') THEN 't' ELSE 'f' END,
                              CASE WHEN has_column_privilege('platform_app', 'game.admin_money_adjust', 'status', 'UPDATE') THEN 't' ELSE 'f' END,
                              CASE WHEN has_table_privilege('money_adjuster', 'game.admin_money_adjust', 'UPDATE') THEN 't' ELSE 'f' END)
                """));
        Assert.False(await db.ScalarAsync<bool>("SELECT has_function_privilege('platform_app', 'game.admin_order_money_adjust(uuid, bigint, bigint, text, text)', 'EXECUTE')"));
        Assert.True(await db.ScalarAsync<bool>("SELECT has_function_privilege('backoffice_app', 'game.admin_order_money_adjust(uuid, bigint, bigint, text, text)', 'EXECUTE')"));
    }

    /// <summary>What the table itself refuses: no amount 0, none beyond the bound, no request without its requester, no refusal without its why.</summary>
    [Theory]
    [InlineData("amount 0", "0, NULL, 1, 1, NULL")]
    [InlineData("beyond the bound", "1000000000001, NULL, 1, 1, NULL")]
    [InlineData("an admin order with a requester", "1000, {player}, 1, 1, NULL")]
    [InlineData("a request without its requester", "1000, NULL, 2, 0, NULL")]
    [InlineData("an admin order awaiting approval", "1000, NULL, 1, 0, NULL")]
    [InlineData("a refusal without its why", "1000, NULL, 1, 3, NULL")]
    public async Task The_table_refuses_an_order_that_cannot_be(string what, string values)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var (amount, requester, source, status, _) = Split(values.Replace("{player}", player.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        var done = status is "3" ? "clock_timestamp()" : "NULL";

        var error = await Assert.ThrowsAsync<PostgresException>(async () => await db.ScalarAsync<long>(
            $"INSERT INTO game.admin_money_adjust (request_id, player_id, amount, reason, source, requested_by, created_by, status, done_at) VALUES (gen_random_uuid(), {player.Id}, {amount}, 'x', {source}, {requester}, 'admin:x', {status}, {done}) RETURNING id"));
        Assert.True(error.SqlState == PostgresErrorCodes.CheckViolation, $"{what}: {error.SqlState} {error.MessageText}");
    }

    private static (string, string, string, string, string) Split(string values)
    {
        var parts = values.Split(", ");
        return (parts[0], parts[1], parts[2], parts[3], parts[4]);
    }

    internal static NpgsqlDataSource Backoffice(TestDatabase db) =>
        NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));

    internal static MoneyAdjustmentStore Store(TestDatabase db) =>
        new(db.App, db.Ledger, NullLogger<MoneyAdjustmentStore>.Instance);

    internal static MoneyAdjustmentService Service(TestDatabase db) =>
        new(Store(db), NullLogger<MoneyAdjustmentService>.Instance, TimeProvider.System);

    /// <summary>An order written as the admin host writes it, by an admin of the test.</summary>
    internal static async Task<long> OrderAsync(NpgsqlDataSource backoffice, TestDatabase db, long playerId, long amount)
    {
        var ordered = await new MoneyAdjustmentAdmin(backoffice).OrderAsync(Guid.NewGuid(), playerId, amount, "thử", await AdminUserAsync(db), "owner", null, Ct);
        Assert.Equal(MoneyAdjustmentOrderResult.Ordered, ordered.Result);
        return ordered.OrderId!.Value;
    }

    /// <summary>The test's admin (audit.event names a real one), created once per database.</summary>
    internal static async Task<long> AdminUserAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand(
            """
            WITH made AS (
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret)
                VALUES ('owner', 'Owner', repeat('h', 20), decode(repeat('00', 40), 'hex'))
                ON CONFLICT (username) DO NOTHING
                RETURNING id)
            SELECT id FROM made UNION ALL SELECT id FROM backoffice.admin_user WHERE username = 'owner' LIMIT 1
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    internal static Task<long> MainAsync(TestDatabase db, long playerId) =>
        db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = {playerId}");

    private static Task<long> IssuanceAsync(TestDatabase db) =>
        db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 90");

    /// <summary>"status balance_after" — or "status note" for an order that ended without coins.</summary>
    internal static Task<string> RowAsync(TestDatabase db, long id) =>
        db.ScalarAsync<string>($"SELECT status || ' ' || coalesce(balance_after::text, note, '') FROM game.admin_money_adjust WHERE id = {id}");

    internal static Task<long> TransactionsOfAsync(TestDatabase db, long id) =>
        db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = 35 AND reference_id = {id}");

    /// <summary>The order's transaction: its kind, key and entries as "account kind:owner:amount".</summary>
    private static Task<string> TransactionOfAsync(TestDatabase db, long id) =>
        db.ScalarAsync<string>(
            $"""
            SELECT 'kind ' || t.kind || ', key ' || t.idempotency_key || ', entries [' ||
                   string_agg(a.kind || ':' || coalesce(a.owner_id::text, '') || ':' || e.amount, ', ' ORDER BY a.kind) || ']'
              FROM ledger.transaction AS t
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id
             WHERE t.reference_kind = 35 AND t.reference_id = {id}
             GROUP BY t.id
            """);
}
