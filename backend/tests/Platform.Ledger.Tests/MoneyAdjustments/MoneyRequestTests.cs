using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Ledger;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.MoneyAdjustments.MoneyAdjustmentTests;

namespace Platform.Ledger.Tests.MoneyAdjustments;

/// <summary>
/// The players' money requests (V476; docs/THIET-KE-NAP-RUT.md §4) against real PostgreSQL, as the real roles: the API (runtime role)
/// writes a request under the admin's rules — a withdrawal's coins held at once, in ONE transfer into the request's own hold; the admin
/// host decides; the worker issues a deposit's coins, takes an approved withdrawal's held coins out of circulation, or gives a refused
/// one's back. A hold that does not hold what its request asked pays nothing out.
/// </summary>
public sealed class MoneyRequestTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_deposit_request_moves_nothing_until_approved_then_the_worker_issues_its_coins()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);

        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.Closed), await Requests(db).RequestAsync(player.Id, 20_000, Slip, Bank, Ct));
        await OpenAsync(db);
        var id = Assert.IsType<MoneyRequestOutcome.Requested>(await Requests(db).RequestAsync(player.Id, 20_000, Slip, Bank, Ct)).Id;

        Assert.Equal($"0 2 {player.Id} 20000 Nguyễn A|0123|ghi chú", await RequestRowAsync(db, id));
        Assert.Equal(0L, await TransactionsOfAsync(db, id));
        Assert.Equal(0, await Service(db).PassAsync(Ct));

        Assert.Equal(MoneyRequestDecideResult.Decided, await DecideAsync(backoffice, db, id, approve: true, null));
        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.Equal("2 30000", await RowAsync(db, id));
        Assert.Equal(30_000L, await MainAsync(db, player.Id));
        Assert.Equal($"admin-adjust:{id} 10 [1:{player.Id}:20000, 90::-20000]", await TransactionsAsync(db, id));
        // An approved deposit mails "nạp tiền thành công" with its transaction code, never a word of the approval (the owner, 2026-11-23:
        // a user's own request reads nạp, an admin's addition cộng; no "duyệt").
        Assert.Equal(
            $"Nạp tiền thành công|Yêu cầu nạp 20.000đ của bạn đã thành công. Mã giao dịch: {MoneyCode.Of(id)}. Số dư hiện tại: 30.000đ. Chúc bạn chơi vui vẻ!",
            await db.ScalarAsync<string>($"SELECT title || '|' || content FROM lobby.mail WHERE player_id = {player.Id}"));
    }

    [Fact]
    public async Task A_refused_deposit_request_ends_at_once_with_its_why_and_moves_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        await OpenAsync(db);
        var id = Assert.IsType<MoneyRequestOutcome.Requested>(await Requests(db).RequestAsync(player.Id, 20_000, Slip, Bank, Ct)).Id;

        Assert.Equal(MoneyRequestDecideResult.Decided, await DecideAsync(backoffice, db, id, approve: false, "sai số"));

        Assert.Equal("3 sai số", await RowAsync(db, id));
        Assert.Equal(0, await Service(db).PassAsync(Ct));
        Assert.Equal(10_000L, await MainAsync(db, player.Id));
        Assert.Equal(0L, await TransactionsOfAsync(db, id));
        // Decided once: a second decision finds nothing awaiting.
        Assert.Equal(MoneyRequestDecideResult.NotAwaiting, await DecideAsync(backoffice, db, id, approve: true, null));
    }

    [Fact]
    public async Task A_withdrawal_request_holds_its_coins_at_once_and_the_approval_takes_them_out_of_circulation()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await OpenAsync(db);
        var issuedBefore = await db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 90");

        var id = Assert.IsType<MoneyRequestOutcome.Requested>(await Requests(db).RequestAsync(player.Id, -60_000, Slip, Bank, Ct)).Id;

        Assert.Equal(40_000L, await MainAsync(db, player.Id));
        Assert.Equal(60_000L, await HoldAsync(db, id));
        Assert.Equal($"money-request:{id}:hold 1 [1:{player.Id}:-60000, 91:{id}:60000]", await TransactionsAsync(db, id));

        Assert.Equal(MoneyRequestDecideResult.Decided, await DecideAsync(backoffice, db, id, approve: true, null));
        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.Equal("2 40000", await RowAsync(db, id));
        Assert.Equal(0L, await HoldAsync(db, id));
        Assert.Equal(40_000L, await MainAsync(db, player.Id));
        Assert.Equal(issuedBefore + 60_000, await db.ScalarAsync<long>("SELECT balance FROM ledger.account WHERE kind = 90"));
        Assert.Equal(
            $"admin-adjust:{id} 10 [90::60000, 91:{id}:-60000]; money-request:{id}:hold 1 [1:{player.Id}:-60000, 91:{id}:60000]",
            await TransactionsAsync(db, id));
    }

    [Fact]
    public async Task A_refused_withdrawal_request_gives_its_held_coins_back()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await OpenAsync(db);
        var id = Assert.IsType<MoneyRequestOutcome.Requested>(await Requests(db).RequestAsync(player.Id, -60_000, Slip, Bank, Ct)).Id;

        Assert.Equal(MoneyRequestDecideResult.Decided, await DecideAsync(backoffice, db, id, approve: false, "không hợp lệ"));
        Assert.Equal("1 không hợp lệ", await RowAsync(db, id));
        Assert.IsType<MoneyAdjustmentOutcome.Returned>(await Store(db).CarryOutAsync(Assert.Single(await Store(db).ReadToCarryOutAsync(10, Ct)), Ct));

        Assert.Equal("3 không hợp lệ", await RowAsync(db, id));
        Assert.Equal(0L, await HoldAsync(db, id));
        Assert.Equal(100_000L, await MainAsync(db, player.Id));
        Assert.Equal(
            $"money-request:{id}:hold 1 [1:{player.Id}:-60000, 91:{id}:60000]; money-request:{id}:return 1 [1:{player.Id}:60000, 91:{id}:-60000]",
            await TransactionsAsync(db, id));
    }

    /// <summary>More than the main account holds: the ledger refuses the hold, and with it the row — nothing written, nothing held.</summary>
    [Fact]
    public async Task A_withdrawal_request_beyond_the_main_balance_writes_and_holds_nothing()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await OpenAsync(db);

        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.ShortOfFunds), await Requests(db).RequestAsync(player.Id, -100_001, Slip, Bank, Ct));

        Assert.Equal(100_000L, await MainAsync(db, player.Id));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust"));
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM ledger.account WHERE kind = 91"));
    }

    /// <summary>The admin's numbers decide: each direction's least and most, and how many may await (the owner: not hard coded).</summary>
    [Fact]
    public async Task The_rules_bound_each_direction_and_how_many_requests_await()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000_000, Ct);
        await OpenAsync(db, pendingMost: 2);
        var requests = Requests(db);

        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.BelowLeast, 10_000), await requests.RequestAsync(player.Id, 9_999, Slip, Bank, Ct));
        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.AboveMost, 500_000_000), await requests.RequestAsync(player.Id, 500_000_001, Slip, Bank, Ct));
        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.BelowLeast, 50_000), await requests.RequestAsync(player.Id, -49_999, Slip, Bank, Ct));

        var first = Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, 10_000, Slip, Bank, Ct)).Id;
        Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, 10_000, Slip, Bank, Ct));
        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.TooManyAwaiting, 2), await requests.RequestAsync(player.Id, 10_000, Slip, Bank, Ct));
        // The other direction counts on its own.
        Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, -50_000, Slip, Bank, Ct));

        Assert.Equal(MoneyRequestDecideResult.Decided, await DecideAsync(backoffice, db, first, approve: false, "thử"));
        Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, 10_000, Slip, Bank, Ct));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust WHERE status = 0"));
    }

    /// <summary>Many requests of one player at once: never more awaiting than the rules allow — the count is taken under a lock of the player's requests.</summary>
    [Fact]
    public async Task Requests_racing_on_one_player_never_await_beyond_the_rules()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(10_000_000, Ct);
        await OpenAsync(db, pendingMost: 3);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var racing = Enumerable.Range(0, 12)
            .Select(i => Task.Run(async () => { await start.Task; return await Requests(db).RequestAsync(player.Id, i % 2 == 0 ? -100_000 : 100_000, Slip, Bank, Ct); }, Ct))
            .ToList();
        start.SetResult();
        var outcomes = await Task.WhenAll(racing);

        Assert.Equal(6, outcomes.Count(o => o is MoneyRequestOutcome.Requested));
        Assert.All(outcomes.Where(o => o is not MoneyRequestOutcome.Requested), o => Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.TooManyAwaiting, 3), o));
        Assert.Equal("3 3", await db.ScalarAsync<string>(
            "SELECT count(*) FILTER (WHERE amount > 0) || ' ' || count(*) FILTER (WHERE amount < 0) FROM game.admin_money_adjust WHERE status = 0"));
        Assert.Equal(300_000L, await db.ScalarAsync<long>("SELECT coalesce(sum(balance), 0)::bigint FROM ledger.account WHERE kind = 91"));
        Assert.Equal(9_700_000L, await MainAsync(db, player.Id));
    }

    /// <summary>
    /// The session dies before the hold's COMMIT: nobody can tell; the request is sent again under the SAME key and id — one request,
    /// one hold (mutation: a new id for the next attempt).
    /// </summary>
    [Fact]
    public async Task A_hold_cut_before_its_commit_is_sent_again_under_the_same_key_and_holds_once()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await OpenAsync(db);
        var fault = new OneShotFault(
            LedgerFaultPoint.BeforeCommit,
            async (connection, ct) => Assert.True(await Backends.TerminateAsync(db.Admin, connection.ProcessID, ct)));
        db.Ledger.FaultInjector = fault.InjectAsync;

        var id = Assert.IsType<MoneyRequestOutcome.Requested>(await Requests(db).RequestAsync(player.Id, -60_000, Slip, Bank, Ct)).Id;

        Assert.True(fault.Fired);
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.admin_money_adjust"));
        Assert.Equal(1L, await TransactionsOfAsync(db, id));
        Assert.Equal(40_000L, await MainAsync(db, player.Id));
        Assert.Equal(60_000L, await HoldAsync(db, id));
    }

    /// <summary>
    /// A hold that does not hold what its request asked (moved by something else — a bug) pays nothing out of it: the request is marked
    /// stuck for an operator (CLAUDE.md rule 16; mutation: drop the check).
    /// </summary>
    [Fact]
    public async Task A_hold_that_does_not_hold_what_its_request_asked_pays_nothing_and_is_stuck()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(100_000, Ct);
        var other = await world.PlayerAsync(0, Ct);
        await OpenAsync(db);
        var id = Assert.IsType<MoneyRequestOutcome.Requested>(await Requests(db).RequestAsync(player.Id, -60_000, Slip, Bank, Ct)).Id;
        var hold = new AccountId(await db.ScalarAsync<long>($"SELECT id FROM ledger.account WHERE kind = 91 AND owner_id = {id}"));
        await db.Ledger.PostAsync(Commands.Transfer("wrong:hold:out", hold, other.Main, 1_000), Ct);
        Assert.Equal(MoneyRequestDecideResult.Decided, await DecideAsync(backoffice, db, id, approve: true, null));

        Assert.Equal(1, await Service(db).PassAsync(Ct));

        Assert.StartsWith("4 Khoản giữ của yêu cầu đang có 59000", await RowAsync(db, id), StringComparison.Ordinal);
        Assert.Equal(59_000L, await HoldAsync(db, id));
        Assert.Equal(0L, await db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE idempotency_key = 'admin-adjust:{id}'"));
    }

    [Fact]
    public async Task Only_a_person_may_request_and_only_a_request_may_be_decided()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var world = new TaiXiuWorld(db);
        var bot = await world.PlayerAsync(100_000, Ct);
        var person = await world.PlayerAsync(100_000, Ct);
        await using (var kind = db.Admin.CreateCommand($"UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}"))
        {
            await kind.ExecuteNonQueryAsync(Ct);
        }

        await OpenAsync(db);

        Assert.Equal(new MoneyRequestOutcome.Refused(MoneyRequestRefusal.NotAPerson), await Requests(db).RequestAsync(bot.Id, -60_000, Slip, Bank, Ct));
        Assert.Equal(100_000L, await MainAsync(db, bot.Id));
        var order = await OrderAsync(backoffice, db, person.Id, 5_000);
        Assert.Equal(MoneyRequestDecideResult.NotAwaiting, await DecideAsync(backoffice, db, order, approve: true, null));
        Assert.Equal(MoneyRequestDecideResult.NotAwaiting, await DecideAsync(backoffice, db, 987_654, approve: true, null));
    }

    [Fact]
    public async Task The_client_history_lists_a_players_requests_of_one_direction_newest_first()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(1_000_000, Ct);
        var other = await world.PlayerAsync(1_000_000, Ct);
        await OpenAsync(db, pendingMost: 5);
        var requests = Requests(db);
        var d1 = Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, 10_000, Slip, Bank, Ct)).Id;
        var w1 = Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, -50_000, Slip, Bank, Ct)).Id;
        var d2 = Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(player.Id, 20_000, Slip, Bank, Ct)).Id;
        await requests.RequestAsync(other.Id, 30_000, Slip, Bank, Ct);
        await OrderAsync(backoffice, db, player.Id, 7_000);
        await DecideAsync(backoffice, db, d1, approve: false, "trùng");

        var deposits = await requests.ReadHistoryAsync(player.Id, deposits: true, 10, 0, Ct);
        var withdrawals = await requests.ReadHistoryAsync(player.Id, deposits: false, 10, 0, Ct);

        Assert.Equal([d2, d1], deposits.Select(l => l.Id));
        Assert.Equal((MoneyAdjustmentStatus.Refused, "trùng", 10_000L), (deposits[1].Status, deposits[1].Note, deposits[1].Amount));
        Assert.Equal((w1, -50_000L, MoneyAdjustmentStatus.AwaitingApproval), (Assert.Single(withdrawals).Id, withdrawals[0].Amount, withdrawals[0].Status));
        Assert.Equal(new MoneyRequestSlip("Nguyễn A", "0123", "ghi chú"), withdrawals[0].Slip);
        Assert.Equal([d1], (await requests.ReadHistoryAsync(player.Id, deposits: true, 10, 1, Ct)).Select(l => l.Id));
    }

    [Fact]
    public async Task The_admin_sets_the_rules_and_refuses_ones_that_cannot_be()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new MoneyAdjustmentAdmin(backoffice);
        var actor = await AdminUserAsync(db);

        Assert.False(await admin.SetSettingsAsync(new MoneyRequestRules(true, 20_000, 10_000, 50_000, 500_000_000, 3), actor, "owner", null, Ct));
        Assert.False(await admin.SetSettingsAsync(new MoneyRequestRules(true, 1, 1_000_000_000_001, 50_000, 500_000_000, 3), actor, "owner", null, Ct));
        Assert.True(await admin.SetSettingsAsync(new MoneyRequestRules(true, 1_000, 2_000_000, 5_000, 3_000_000, 5), actor, "owner", null, Ct));

        Assert.Equal("true 1000 2000000 5000 3000000 5 admin:owner", await db.ScalarAsync<string>(
            "SELECT open || ' ' || deposit_least || ' ' || deposit_most || ' ' || withdraw_least || ' ' || withdraw_most || ' ' || pending_most || ' ' || changed_by FROM game.money_request_settings"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'money.request.settings'"));
        Assert.Contains("\"open\":true", await admin.SettingsAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_admin_configures_banks_and_the_settings_list_every_catalog_bank_with_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = Backoffice(db);
        var admin = new MoneyAdjustmentAdmin(backoffice);
        var actor = await AdminUserAsync(db);

        // A bank off the catalog, a non-digit account, and a deposit-open bank without an account are each refused.
        Assert.False(await admin.SetBankAsync(new MoneyRequestBankInput("notabank", true, true, "A", "0123456789", "", "", 0), actor, "owner", null, Ct));
        Assert.False(await admin.SetBankAsync(new MoneyRequestBankInput("acb", false, true, "A", "12ab", "", "", 0), actor, "owner", null, Ct));
        Assert.False(await admin.SetBankAsync(new MoneyRequestBankInput("acb", true, true, "", "", "", "", 0), actor, "owner", null, Ct));

        // Techcombank takes deposits with an account; ACB takes only withdrawals. Setting a bank again replaces its row.
        Assert.True(await admin.SetBankAsync(new MoneyRequestBankInput("techcombank", true, true, "NGUYEN VAN A", "0987654321", "HCM", "Nạp tiền vào tài khoản", 1), actor, "owner", null, Ct));
        Assert.True(await admin.SetBankAsync(new MoneyRequestBankInput("acb", false, true, "", "", "", "", 2), actor, "owner", null, Ct));
        Assert.True(await admin.SetBankAsync(new MoneyRequestBankInput("techcombank", true, false, "CTY ABC", "19001009", "Ha Noi", "ghi chú", 1), actor, "owner", null, Ct));

        Assert.Equal("techcombank true false CTY ABC 19001009 Ha Noi ghi chú 1 admin:owner", await db.ScalarAsync<string>(
            "SELECT bank_key || ' ' || deposit_open || ' ' || withdraw_open || ' ' || account_name || ' ' || account_number || ' ' || bank_branch || ' ' || bank_note || ' ' || sort_order || ' ' || changed_by FROM game.money_request_bank WHERE bank_key = 'techcombank'"));
        // Three rows: V477's one bank (Vietcombank) backfilled by V478, plus Techcombank and ACB.
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM game.money_request_bank"));
        Assert.Equal(3L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'money.request.bank'"));

        // The settings read lists every catalog bank (24), the admin's order first, each with its config and whether it was configured.
        var banks = JsonNode.Parse(await admin.SettingsAsync(Ct))!["banks"]!.AsArray();
        Assert.Equal(24, banks.Count);
        var techcombank = banks.First(b => (string?)b!["key"] == "techcombank")!;
        Assert.Equal((true, false, "CTY ABC", "19001009", "970407", 2, true), (
            (bool)techcombank["depositOpen"]!, (bool)techcombank["withdrawOpen"]!, (string)techcombank["accountName"]!,
            (string)techcombank["accountNumber"]!, (string)techcombank["bin"]!, (int)techcombank["id"]!, (bool)techcombank["configured"]!));
        // A bank the admin never configured: the catalog's defaults — listed, withdrawals open, deposits closed.
        var mbbank = banks.First(b => (string?)b!["key"] == "mbbank")!;
        Assert.False((bool)mbbank["configured"]!);
        Assert.False((bool)mbbank["depositOpen"]!);
        Assert.True((bool)mbbank["withdrawOpen"]!);
    }

    /// <summary>
    /// V479 (the owner, 2026-11-23: "tiền", never "xu", nothing of an approval): a database built from the migrations shows no bank note
    /// of V477's default — and the migration clears only those untouched words; a note the admin typed stays, whatever it says (mutation:
    /// match any note with "xu", or drop the UPDATE, and this turns red).
    /// </summary>
    [Fact]
    public async Task The_legacy_bank_note_is_cleared_and_an_admins_note_stays()
    {
        const string legacy = "Nhập số xu muốn nạp. Ô người gửi và ghi chú điền gì cũng được. Admin duyệt xong, xu vào ví.";
        await using var db = await fixture.CreateDatabaseAsync();
        Assert.Equal("vietcombank||migration V479", await db.ScalarAsync<string>(
            "SELECT string_agg(bank_key || '|' || bank_note || '|' || changed_by, ',') FROM game.money_request_bank"));

        // Again, over a row still holding the legacy words and one the admin typed "xu" into: only the former is cleared.
        await using (var seed = db.Admin.CreateCommand("UPDATE game.money_request_bank SET bank_note = $1, changed_by = 'migration V478' WHERE bank_key = 'vietcombank'"))
        {
            seed.Parameters.Add(new NpgsqlParameter { Value = legacy });
            await seed.ExecuteNonQueryAsync(Ct);
        }

        await using (var typed = db.Admin.CreateCommand(
            "INSERT INTO game.money_request_bank (bank_key, withdraw_open, bank_note, changed_by) VALUES ('acb', true, 'Chuyển khoản xu nhanh', 'admin:owner')"))
        {
            await typed.ExecuteNonQueryAsync(Ct);
        }

        await using (var again = db.Admin.CreateCommand(Platform.Infrastructure.Persistence.EmbeddedSql.Read("V479_money_request_bank_note.sql")))
        {
            await again.ExecuteNonQueryAsync(Ct);
        }

        Assert.Equal("acb|Chuyển khoản xu nhanh|admin:owner,vietcombank||migration V479", await db.ScalarAsync<string>(
            "SELECT string_agg(bank_key || '|' || bank_note || '|' || changed_by, ',' ORDER BY bank_key) FROM game.money_request_bank"));
    }

    private const string Bank = "vietcombank";

    private static readonly MoneyRequestSlip Slip = new("Nguyễn A", "0123", "ghi chú");

    private static MoneyRequestStore Requests(TestDatabase db) =>
        new(db.App, db.Ledger, TimeProvider.System, NullLogger<MoneyRequestStore>.Instance);

    private static async Task OpenAsync(TestDatabase db, short pendingMost = 3)
    {
        await using var open = db.Admin.CreateCommand($"UPDATE game.money_request_settings SET open = true, pending_most = {pendingMost}");
        await open.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<MoneyRequestDecideResult> DecideAsync(NpgsqlDataSource backoffice, TestDatabase db, long id, bool approve, string? note) =>
        await new MoneyAdjustmentAdmin(backoffice).DecideAsync(id, approve, note, await AdminUserAsync(db), "owner", null, Ct);

    private static Task<long> HoldAsync(TestDatabase db, long id) =>
        db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 91 AND owner_id = {id}), -1)");

    /// <summary>"status source requester amount slip_name|slip_number|slip_code".</summary>
    private static Task<string> RequestRowAsync(TestDatabase db, long id) =>
        db.ScalarAsync<string>(
            $"SELECT status || ' ' || source || ' ' || requested_by || ' ' || amount || ' ' || slip_name || '|' || slip_number || '|' || slip_code FROM game.admin_money_adjust WHERE id = {id}");

    /// <summary>The order's transactions, by key: "key kind [account kind:owner:amount, …]", joined with "; ".</summary>
    private static Task<string> TransactionsAsync(TestDatabase db, long id) =>
        db.ScalarAsync<string>(
            $"""
            SELECT string_agg(line, '; ' ORDER BY key)
              FROM (SELECT t.idempotency_key AS key, t.idempotency_key || ' ' || t.kind || ' [' ||
                           string_agg(a.kind || ':' || coalesce(a.owner_id::text, '') || ':' || e.amount, ', ' ORDER BY a.kind) || ']' AS line
                      FROM ledger.transaction AS t
                      JOIN ledger.entry AS e ON e.transaction_id = t.id
                      JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE t.reference_kind = 35 AND t.reference_id = {id}
                     GROUP BY t.id) AS x
            """);
}
