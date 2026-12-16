using System.Net;
using Games.XiDach;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's Xì Dách set result (XiDachResultAdmin over V262's game.admin_set_xidach_result), connected as backoffice_app: the
/// dealer's hand at the end of its turn and its pair for one table's next deal — one pending per table (a set replaces it), a table of no
/// such game refused, refused while public sign-up is open, every path audited. What the deal and the plan do with it is proved against the
/// store (XiDachSteeringTests); the board through a round (XiDachAdminBoardTests).
/// </summary>
public sealed class XiDachResultAdminTests(PostgresFixture fixture)
{
    /// <summary>A game with no Xì Dách table: Tài Xỉu.</summary>
    private const short TaiXiu = 100;

    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sets_a_tables_result_replaces_its_pending_one_and_audits_both()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var table = await h.PublicTableAsync();

        var first = await h.Admin.SetAsync(XiDachVariants.AutoDrawTo21GameId, table, DealerTarget.Of(HandKind.Point, 20, true), actor, "smokeadmin", "đôi mười", Ip, Ct);
        var second = await h.Admin.SetAsync(XiDachVariants.AutoDrawTo21GameId, table, DealerTarget.Of(HandKind.FiveCards, null, false), actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(XiDachResultSetResult.Ok, first.Result);
        Assert.Equal(XiDachResultSetResult.Ok, second.Result);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.xidach_result_override WHERE id = {second.Id} AND status = 1 AND kind = 3 AND created_by = 'admin:smokeadmin'"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM game.xidach_result_override WHERE id = {first.Id} AND status = 3 AND reason = 'Thay bằng lệnh mới.' AND note = 'đôi mười'"));
        Assert.Equal(2, await h.CountAsync($"SELECT count(*) FROM audit.event WHERE action = 'xidach.result.set' AND target = 'game:2422' AND detail->>'table' = '{table}'"));
        Assert.Equal(1, await h.CountAsync("""SELECT count(*) FROM audit.event WHERE action = 'xidach.result.set' AND detail @> '{"kind":0,"points":20,"pair":true}'"""));
    }

    [Fact]
    public async Task Refuses_while_sign_up_is_open_and_a_table_of_no_such_game_writing_only_the_audit()
    {
        await using (var open = await Harness.CreateAsync(fixture, signUpOpen: true))
        {
            var actor = await open.InsertAdminAsync();
            var outcome = await open.Admin.SetAsync(XiDachVariants.AutoDrawTo21GameId, await open.PublicTableAsync(), DealerTarget.Of(HandKind.DoubleAces, null, true), actor, "smokeadmin", null, Ip, Ct);
            Assert.Equal(new XiDachResultSetOutcome(XiDachResultSetResult.Disabled), outcome);
            Assert.Equal(0, await open.CountAsync("SELECT count(*) FROM game.xidach_result_override"));
            Assert.Equal(1, await open.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'xidach.result.set.refused' AND detail->>'reason' = 'sign_up_open'"));
        }

        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var admin = await h.InsertAdminAsync();
        var none = await h.Admin.SetAsync(XiDachVariants.AutoDrawTo21GameId, -1, DealerTarget.Of(HandKind.Busted, null, false), admin, "smokeadmin", null, Ip, Ct);
        Assert.Equal(new XiDachResultSetOutcome(XiDachResultSetResult.NoTable), none);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.xidach_result_override"));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'xidach.result.set.refused' AND detail->>'reason' = 'table'"));
    }

    [Fact]
    public async Task Another_games_id_never_sets_nor_shows_a_xidach_table()
    {
        // The id goes to V262's and V263's functions, which hold a table to its game.
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var table = await h.PublicTableAsync();

        var outcome = await h.Admin.SetAsync(TaiXiu, table, DealerTarget.Of(HandKind.Blackjack, null, false), actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(new XiDachResultSetOutcome(XiDachResultSetResult.NoTable), outcome);
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM game.xidach_result_override"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM audit.event WHERE action = 'xidach.result.set.refused' AND target = 'game:{TaiXiu}'"));
        var tables = TablesOf(await h.Admin.TableAsync(XiDachVariants.AutoDrawTo21GameId, Ct));
        Assert.Equal(6, tables.Length);
        Assert.Contains(tables, id => id == table);
        Assert.Empty(TablesOf(await h.Admin.TableAsync(TaiXiu, Ct)));
    }

    [Fact]
    public async Task Clears_a_tables_pending_result_once_and_cannot_write_one_itself()
    {
        await using var h = await Harness.CreateAsync(fixture, signUpOpen: false);
        var actor = await h.InsertAdminAsync();
        var table = await h.PublicTableAsync();
        await h.Admin.SetAsync(XiDachVariants.AutoDrawTo21GameId, table, DealerTarget.Of(HandKind.Blackjack, null, false), actor, "smokeadmin", null, Ip, Ct);

        Assert.True(await h.Admin.ClearAsync(XiDachVariants.AutoDrawTo21GameId, table, actor, Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(XiDachVariants.AutoDrawTo21GameId, table, actor, Ip, Ct));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM game.xidach_result_override WHERE status = 3 AND reason = 'Admin huỷ lệnh.'"));
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM audit.event WHERE action = 'xidach.result.clear' AND detail->>'table' = '{table}'"));

        // The admin role writes no set result but through the function, and reads no round.
        await using var insert = h.Backoffice.CreateCommand($"INSERT INTO game.xidach_result_override (table_id, kind, pair, created_by) VALUES ({table}, 3, false, 'admin:smokeadmin')");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var read = h.Backoffice.CreateCommand("SELECT dealer_cards FROM game.xidach_round");
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync(Ct))).SqlState);
    }

    // The ids of the board's tables.
    private static long[] TablesOf(string board) =>
        [.. (System.Text.Json.Nodes.JsonNode.Parse(board)!["tables"]?.AsArray() ?? []).Select(row => (long)row!["id"]!)];

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool signUpOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = signUpOpen ? "true" : "false" })
                .Build();
            Admin = new XiDachResultAdmin(Backoffice, configuration);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public XiDachResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool signUpOpen) => new(await fixture.CreateDatabaseAsync(), signUpOpen);

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        /// <summary>A public table of Xì Dách AutoDrawTo21 (V721 makes six).</summary>
        public Task<long> PublicTableAsync() => Db.ScalarAsync<long>(
            $"SELECT id FROM game.xidach_table WHERE game_id = {XiDachVariants.AutoDrawTo21GameId} AND kind = 1 ORDER BY id LIMIT 1 OFFSET 1");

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
