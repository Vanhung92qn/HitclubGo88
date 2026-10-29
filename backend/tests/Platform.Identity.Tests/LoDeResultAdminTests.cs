using System.Net;
using System.Text.Json;
using Games.LoDe;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.LoDe;
using Platform.Ledger.Tests.Correctness;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.LoDe;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Lô Đề page (LoDeResultAdmin over V133; docs/THIET-KE-LO-DE.md §20), connected as backoffice_app: Lô Đề
/// Nhanh's set result for a stream's draw on sale — its special prize or its whole sheet, one pending a stream (a set replaces
/// it, a second set at once waits for the first and replaces it), refused while public sign-up is open, between two draws, when
/// its numbers do not read and when a close closed its draw while it was written —, cleared, every path audited; the role
/// writes no set result past the function, nor rewrites a finished one; and the board of a span of business days, as the draws
/// settled it — by kind, by stream, by player —, with 303's draws on sale and its set results. What the close does with a set
/// result is proved against the store (LoDeLeverTests).
/// </summary>
public sealed class LoDeResultAdminTests(PostgresFixture fixture)
{
    private const short DeDacBiet = 9;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static readonly DateOnly Day = new(2026, 10, 28);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sets_a_special_for_the_stream_s_draw_on_sale_replaces_it_with_a_whole_sheet_clears_it_and_audits_each()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        var sheet = LoDeWorld.North28Oct2026;

        Assert.Equal(new LoDeResultSetOutcome(LoDeResultSetResult.Ok, draw.DrawKey), await h.Admin.SetAsync("60", "12345", null, actor, "smokeadmin", "thử", Ip, Ct));
        Assert.Equal(new LoDeResultSetOutcome(LoDeResultSetResult.Ok, draw.DrawKey), await h.Admin.SetAsync("60", sheet.Special, sheet.Numbers, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(
            "12345 3 f admin:smokeadmin thử Thay bằng lệnh mới. | 74175 1 t admin:smokeadmin  ",
            await h.Db.ScalarAsync<string>(
                """
                SELECT string_agg(special || ' ' || status || ' ' || CASE WHEN numbers IS NULL THEN 'f' ELSE 't' END || ' ' || created_by || ' '
                                  || coalesce(note, '') || ' ' || coalesce(reason, ''), ' | ' ORDER BY id)
                  FROM game.lode_result_override
                """));

        Assert.True(await h.Admin.ClearAsync("60", actor, Ip, Ct));
        Assert.False(await h.Admin.ClearAsync("60", actor, Ip, Ct));
        Assert.Equal("3 Admin huỷ lệnh.", await h.Db.ScalarAsync<string>("SELECT status || ' ' || reason FROM game.lode_result_override WHERE special = '74175'"));
        Assert.Equal(
            "lode.result.set game:303 12345 false | lode.result.set game:303 74175 true | lode.result.clear game:303  ",
            await h.Db.ScalarAsync<string>(
                """
                SELECT string_agg(action || ' ' || target || ' ' || coalesce(detail ->> 'special', '') || ' ' || coalesce(detail ->> 'whole', ''), ' | ' ORDER BY id)
                  FROM audit.event WHERE action LIKE 'lode.%'
                """));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_between_two_draws_and_for_numbers_that_do_not_read_writing_only_the_audit()
    {
        await using (var open = await Harness.CreateAsync(fixture, signUpOpen: true))
        {
            var actor = await open.InsertAdminAsync();
            var world = await LoDeWorld.CreateAsync(open.Db, Ct);
            await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);

            Assert.Equal(LoDeResultSetResult.Disabled, (await open.Admin.SetAsync("60", "12345", null, actor, "smokeadmin", null, Ip, Ct)).Result);
            Assert.Equal(0, await open.Db.ScalarAsync<long>("SELECT count(*) FROM game.lode_result_override"));
            Assert.Equal("sign_up_open", await open.Db.ScalarAsync<string>("SELECT detail ->> 'reason' FROM audit.event WHERE action = 'lode.result.set.refused'"));
        }

        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var admin = await h.InsertAdminAsync();
        Assert.Equal(LoDeResultSetResult.Closed, (await h.Admin.SetAsync("180", "12345", null, admin, "smokeadmin", null, Ip, Ct)).Result);
        var lode = await LoDeWorld.CreateAsync(h.Db, Ct);
        await lode.OpenAsync(await lode.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        Assert.Equal(LoDeResultSetResult.Refused, (await h.Admin.SetAsync("60", "12345", ["12345", "1"], admin, "smokeadmin", null, Ip, Ct)).Result);
        Assert.Equal(0, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.lode_result_override"));
        Assert.Equal(
            "closed numbers",
            await h.Db.ScalarAsync<string>("SELECT string_agg(detail ->> 'reason', ' ' ORDER BY id) FROM audit.event WHERE action = 'lode.result.set.refused'"));
    }

    [Fact]
    public async Task The_backoffice_role_writes_no_set_result_past_the_function_nor_changes_one()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        await h.Admin.SetAsync("60", "12345", null, actor, "smokeadmin", null, Ip, Ct);

        var insert = await Assert.ThrowsAsync<PostgresException>(() => h.BackofficeAsync(
            $"INSERT INTO game.lode_result_override (game_id, stream, draw_id, special, created_by) VALUES (303, '180', {draw.Id}, '99999', 'admin:smokeadmin')"));
        Assert.Equal("42501", insert.SqlState);
        var change = await Assert.ThrowsAsync<PostgresException>(() => h.BackofficeAsync("UPDATE game.lode_result_override SET special = '99999'"));
        Assert.Equal("42501", change.SqlState);
        await h.Admin.SetAsync("60", "54321", null, actor, "smokeadmin", null, Ip, Ct);
        var rewrite = await Assert.ThrowsAsync<PostgresException>(() => h.BackofficeAsync("UPDATE game.lode_result_override SET reason = 'Sửa lại.' WHERE status = 3"));
        Assert.Equal("GAM01", rewrite.SqlState);
    }

    [Fact]
    public async Task Two_sets_of_a_stream_at_once_the_second_waits_for_the_first_and_replaces_it()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        await using var first = await h.Backoffice.OpenConnectionAsync(Ct);
        await using var writing = await first.BeginTransactionAsync(Ct);
        await ExecuteAsync(first, writing, "SELECT game.admin_set_lode_result('60', '11111', NULL, 'admin:smokeadmin', NULL)");

        var second = h.Admin.SetAsync("60", "22222", null, actor, "smokeadmin", null, Ip, Ct);
        Assert.Equal(1, await Backends.WaitForBlockedAsync(h.Db.Admin, first.ProcessID, atLeast: 1, Ct));
        await writing.CommitAsync(Ct);

        Assert.Equal(new LoDeResultSetOutcome(LoDeResultSetResult.Ok, draw.DrawKey), await second);
        Assert.Equal(
            "11111 3 Thay bằng lệnh mới. | 22222 1 ",
            await h.Db.ScalarAsync<string>("SELECT string_agg(special || ' ' || status || ' ' || coalesce(reason, ''), ' | ' ORDER BY id) FROM game.lode_result_override"));
    }

    /// <summary>
    /// A close holds the draw (FOR UPDATE, as the store's) and closes it while a set is written: the set's lookup, which takes no
    /// lock, still saw the draw on sale, and its insert waited on the draw. No close will ever lay it: refused as closed, nothing
    /// left behind.
    /// </summary>
    [Fact]
    public async Task A_set_whose_draw_a_close_closes_while_it_is_written_is_refused_as_closed_and_leaves_nothing()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var draw = await world.OpenAsync(await world.LeaseAsync(cancellationToken: Ct), cancellationToken: Ct);
        await using var closer = await h.Db.Admin.OpenConnectionAsync(Ct);
        await using var closing = await closer.BeginTransactionAsync(Ct);
        await ExecuteAsync(closer, closing, $"SELECT 1 FROM game.lode_draw WHERE id = {draw.Id} FOR UPDATE");

        var set = h.Admin.SetAsync("60", "12345", null, actor, "smokeadmin", null, Ip, Ct);
        Assert.Equal(1, await Backends.WaitForBlockedAsync(h.Db.Admin, closer.ProcessID, atLeast: 1, Ct));
        // As the close writes it (its own times are the triggers' to hold: the owner goes past them).
        await ExecuteAsync(closer, closing, "SET LOCAL session_replication_role = replica");
        await ExecuteAsync(
            closer,
            closing,
            $"""
            UPDATE game.lode_draw SET status = 2, closed_at = clock_timestamp(), drawn_at = clock_timestamp(), sheet_from = 1,
                   sheet = ARRAY['{string.Join("','", LoDeWorld.North28Oct2026.Numbers)}']
             WHERE id = {draw.Id}
            """);
        await closing.CommitAsync(Ct);

        Assert.Equal(LoDeResultSetResult.Closed, (await set).Result);
        Assert.Equal(0, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.lode_result_override"));
        Assert.Equal("closed", await h.Db.ScalarAsync<string>("SELECT detail ->> 'reason' FROM audit.event WHERE action = 'lode.result.set.refused'"));
    }

    [Fact]
    public async Task The_board_tells_a_day_s_settled_tickets_by_kind_stream_and_player_with_303_s_draws_on_sale_and_its_set_results()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var world = await LoDeWorld.CreateAsync(h.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var settled = await world.OpenAsync(lease, LoDeWorld.Plan(754), Ct);
        var player = await world.Players.PlayerAsync(100_000, Ct);
        Assert.True((await world.Store.SellAsync(LoDeWorld.Order(player, settled.Id, DeDacBiet, 1_000, 1_000, "45"), Ct)).IsSold);
        await h.Admin.SetAsync("60", "12345", null, actor, "smokeadmin", null, Ip, Ct);
        await world.MakeDueAsync(settled.Id, cancellationToken: Ct);
        Assert.True(await world.Store.CloseAsync(lease, settled.Id, new LeveredSheets(new CryptoRandomSource(), leversOn: true), Ct));
        Assert.True(await world.Store.SettleAsync(lease, settled.Id, Ct));
        var onSale = await world.OpenAsync(lease, LoDeWorld.Plan(755), Ct);
        await h.Admin.SetAsync("60", "54321", null, actor, "smokeadmin", null, Ip, Ct);

        using var board = JsonDocument.Parse(await h.Admin.BoardAsync(303, Day, Day, Ct));
        var root = board.RootElement;
        Assert.Equal(
            """{"cost":1000,"draws":1,"players":1,"returned":98000,"tickets":1,"voidedCost":0,"voidedTickets":0,"waitingCost":0,"waitingTickets":0}""",
            Canonical(root.GetProperty("totals")));
        var kind = Assert.Single(root.GetProperty("kinds").EnumerateArray());
        Assert.Equal((11, "Đề Đặc Biệt", 1000L, 98000L), (kind.GetProperty("betKind").GetInt32(), kind.GetProperty("name").GetString(), kind.GetProperty("cost").GetInt64(), kind.GetProperty("returned").GetInt64()));
        var stream = Assert.Single(root.GetProperty("streams").EnumerateArray());
        Assert.Equal(("60", 1), (stream.GetProperty("stream").GetString(), stream.GetProperty("draws").GetInt32()));
        var who = Assert.Single(root.GetProperty("players").EnumerateArray());
        Assert.Equal((player.Id, 1000L, 98000L, false), (who.GetProperty("id").GetInt64(), who.GetProperty("cost").GetInt64(), who.GetProperty("returned").GetInt64(), who.GetProperty("test").GetBoolean()));
        var recent = Assert.Single(root.GetProperty("recent").EnumerateArray());
        Assert.Equal((settled.DrawKey, "12345", 2), (recent.GetProperty("drawKey").GetString(), recent.GetProperty("special").GetString(), recent.GetProperty("from").GetInt32()));
        var live = Assert.Single(root.GetProperty("live").EnumerateArray());
        Assert.Equal(("60", onSale.DrawKey), (live.GetProperty("stream").GetString(), live.GetProperty("drawKey").GetString()));
        Assert.Equal(
            $"{onSale.DrawKey} 54321 1 | {settled.DrawKey} 12345 2",
            string.Join(" | ", root.GetProperty("overrides").EnumerateArray().Select(o => $"{o.GetProperty("drawKey").GetString()} {o.GetProperty("special").GetString()} {o.GetProperty("status").GetInt32()}")));

        // Lô Đề (302) had no draw that day; its board tells no draw on sale and no set result (302's are the state's).
        using var classic = JsonDocument.Parse(await h.Admin.BoardAsync(302, Day, Day, Ct));
        Assert.Equal(0, classic.RootElement.GetProperty("totals").GetProperty("draws").GetInt32());
        Assert.Empty(classic.RootElement.GetProperty("live").EnumerateArray());
        Assert.Empty(classic.RootElement.GetProperty("overrides").EnumerateArray());
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Ct);
    }

    // An object's properties in name order: jsonb keeps its own order, not the one the function wrote.
    private static string Canonical(JsonElement element) =>
        "{" + string.Join(",", element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"\"{p.Name}\":{p.Value.GetRawText()}")) + "}";

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false" })
                .Build();
            Admin = new LoDeResultAdmin(Backoffice, configuration);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public LoDeResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public async Task BackofficeAsync(string sql)
        {
            await using var command = Backoffice.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
        }

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForGameTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
