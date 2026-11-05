using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's Xèng set-result (chỉnh cầu) over V250 on a real PostgreSQL (docs/THIET-KE-XENG.md §4.11): the admin host (<see cref="XengResultAdmin"/>, backoffice_app)
/// orders a score, a picture, LUCKY's pictures behind the lab gate, a new order replacing the one that waits, and clears it; every set, refusal and clear is audited; an
/// order the close could not lay never gets in; the admin host can never mark one applied — only the game host's close does (XengRoundStoreTests). And the board's
/// arithmetic: what each picture and side would leave the house, by the game's own paytable.
/// </summary>
public sealed class XengResultAdminTests(PostgresFixture fixture)
{
    private const short TaiXiu = 404;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        var first = await h.Admin.SetAsync(TaiXiu, 9, 11, [], actor, "smokeadmin", null, Ip, Ct);
        // LUCKY lighting Cam then Táo, the score drawn.
        var second = await h.Admin.SetAsync(TaiXiu, null, 19, [7, 5], actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal(XengResultSetResult.Ok, first.Result);
        Assert.Equal((9, 11), (first.Pending!.Score, first.Pending.StopSymbol));
        Assert.Equal((null, 19, "7,5", "admin:smokeadmin", "ván sau"), (second.Pending!.Score, second.Pending.StopSymbol, string.Join(',', second.Pending.LuckySymbols), second.Pending.CreatedBy, second.Pending.Note));
        Assert.Equal(second.Pending.CreatedAt, (await h.Admin.PendingAsync(TaiXiu, Ct))!.CreatedAt);
        Assert.Equal("1,3", await h.Db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.xeng_result_override"));

        Assert.True(await h.Admin.ClearAsync(TaiXiu, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(TaiXiu, actor, "smokeadmin", Ip, Ct));
        Assert.Null(await h.Admin.PendingAsync(TaiXiu, Ct));
        Assert.Equal(
            "xeng.result.clear,xeng.result.set,xeng.result.set",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE action LIKE 'xeng.%'"));
        Assert.Equal(
            "{\"stop\": 19, \"lucky\": [7, 5], \"score\": null}",
            await h.Db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'xeng.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var h = await Harness.CreateAsync(fixture, registrationOpen: true);
        var actor = await h.InsertAdminAsync();

        var refused = await h.Admin.SetAsync(TaiXiu, 9, 11, [], actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(XengResultSetResult.Disabled, refused.Result);
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.xeng_result_override"));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'xeng.result.set.refused'"));
    }

    /// <summary>What the close could not lay never gets in: no score off 1–13, no picture off the ring, an order of nothing, LUCKY's pictures without LUCKY, one
    /// picture, the same twice, JACKPOT or LUCKY among them, four of them.</summary>
    [Theory]
    [InlineData(14, null, "")]
    [InlineData(0, null, "")]
    [InlineData(null, 20, "")]
    [InlineData(null, 0, "")]
    [InlineData(null, null, "")]
    [InlineData(9, 11, "7,5")]
    [InlineData(null, 19, "7")]
    [InlineData(null, 19, "7,7")]
    [InlineData(null, 19, "18,7")]
    [InlineData(null, 19, "19,7")]
    [InlineData(null, 19, "1,3,5,7")]
    public async Task An_order_the_close_cannot_lay_is_refused(int? score, int? stop, string lucky)
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        int[] picks = [.. lucky.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];

        Assert.False(XengResultAdmin.IsOrder(score, stop, picks));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => h.Admin.SetAsync(TaiXiu, score, stop, picks, actor, "smokeadmin", null, Ip, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.xeng_result_override"));
    }

    [Fact]
    public async Task The_admin_host_cannot_mark_a_result_applied()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.Admin.SetAsync(TaiXiu, 9, 11, [], actor, "smokeadmin", null, Ip, Ct);

        await using var command = h.Backoffice.CreateCommand("UPDATE game.xeng_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task The_board_of_a_game_with_no_round_is_empty_and_says_every_picture_leaves_nothing()
    {
        await using var h = await Harness.CreateAsync(fixture);

        var board = JsonNode.Parse(await h.Admin.TableAsync(TaiXiu, Ct))!;

        Assert.Null(board["round"]);
        Assert.Null(board["pending"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Equal(19, board["pictures"]!.AsArray().Count);
        Assert.All(board["pictures"]!.AsArray(), line => Assert.Equal("[0,0,0]", line!["houseNet"]!.ToJsonString()));
        Assert.Equal(0L, (long)board["bestNet"]!);
        // The ring as the client draws it: LUCKY on cell 11, JACKPOT on cell 23; the boxes with their printed multiples.
        var ring = board["ring"]!.AsArray().Select(kind => (int)kind!).ToList();
        Assert.Equal((24, 19, 18), (ring.Count, ring[10], ring[22]));
        Assert.Equal(
            "1:Tài:2,2:Xỉu:2,3:Xoài:15,4:Dưa hấu:20,5:Táo:10,6:Cam:20,7:Chuông:30,8:BAR:100,9:Ngôi sao:5,10:777:40",
            string.Join(',', board["boxes"]!.AsArray().Select(box => $"{(int)box!["gate"]!}:{(string)box["name"]!}:{(int)box["rate"]!}")));
    }

    /// <summary>
    /// Tài 6,000 and BAR 1,000 on the table: each picture's line on Xỉu, 7 and Tài by the paytable — BAR x100 pays BAR 100 times, JACKPOT pays every gate 10 times
    /// and Tài its own 2 on its side; LUCKY's best is two pictures nobody bet on; the house's best keeps everything but Tài's side.
    /// </summary>
    [Fact]
    public void The_board_says_what_each_picture_and_side_leaves_the_house_by_the_paytable()
    {
        var board = new JsonObject
        {
            ["gates"] = new JsonArray(new JsonObject { ["gate"] = 1, ["stake"] = 6_000L }, new JsonObject { ["gate"] = 8, ["stake"] = 1_000L }),
        };

        XengResultAdmin.Decorate(board);

        Assert.Equal("Tài,BAR", string.Join(',', board["gates"]!.AsArray().Select(gate => (string)gate!["name"]!)));
        var lines = board["pictures"]!.AsArray().ToDictionary(line => (int)line!["kind"]!, line => line!);
        Assert.Equal(Enumerable.Range(1, 19), lines.Keys.Order());
        Assert.Equal(("Xoài", "[7000,7000,-5000]"), ((string)lines[1]["name"]!, lines[1]["houseNet"]!.ToJsonString()));
        Assert.Equal(("BAR x100", "[-93000,-93000,-105000]"), ((string)lines[11]["name"]!, lines[11]["houseNet"]!.ToJsonString()));
        Assert.Equal(("BAR x25", "[-18000,-18000,-30000]"), ((string)lines[13]["name"]!, lines[13]["houseNet"]!.ToJsonString()));
        Assert.Equal(("JACKPOT", "[-63000,-63000,-75000]"), ((string)lines[18]["name"]!, lines[18]["houseNet"]!.ToJsonString()));
        Assert.Equal(("LUCKY", "[7000,7000,-5000]"), ((string)lines[19]["name"]!, lines[19]["houseNet"]!.ToJsonString()));
        Assert.All(lines[19]["picks"]!.AsArray(), picks => Assert.DoesNotContain(picks!.AsArray(), pick => (int)pick! is 11 or 12 or 13));
        Assert.Equal(7_000L, (long)board["bestNet"]!);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool registrationOpen)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.RegistrationOpenKey] = registrationOpen ? "true" : "false" })
                .Build();
            Admin = new XengResultAdmin(Backoffice, configuration);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public XengResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool registrationOpen = false) =>
            new(await fixture.CreateDatabaseAsync(), registrationOpen);

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForXengTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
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
