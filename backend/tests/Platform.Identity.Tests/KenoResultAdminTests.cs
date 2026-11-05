using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's Keno set-result (chỉnh cầu) over V240 and V242 on a real PostgreSQL (docs/THIET-KE-KENO.md §4.13): the admin host (<see cref="KenoResultAdmin"/>, backoffice_app) sets
/// ten balls behind the lab gate, a new set replacing the one that waits, and clears it; every set, refusal and clear is audited; the admin host can never mark one applied — only the
/// game host's close does (KenoRoundStoreTests). The board with money on it: KenoAdminBoardTests.
/// </summary>
public sealed class KenoResultAdminTests(PostgresFixture fixture)
{
    private const short Keno = 415;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");
    private static readonly int[] Low = [10, 9, 8, 7, 6, 5, 4, 3, 2, 1];
    private static readonly int[] High = [31, 32, 33, 34, 35, 36, 37, 38, 39, 40];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        var first = await h.Admin.SetAsync(Keno, Low, actor, "smokeadmin", null, Ip, Ct);
        var second = await h.Admin.SetAsync(Keno, High, actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal(KenoResultSetResult.Ok, first.Result);
        // Kept rising, whatever order they came in.
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10], first.Pending!.Balls);
        Assert.Equal(High, second.Pending!.Balls);
        Assert.Equal(("admin:smokeadmin", "ván sau"), (second.Pending.CreatedBy, second.Pending.Note));
        Assert.Equivalent(second.Pending, await h.Admin.PendingAsync(Keno, Ct));
        Assert.Equal("1,3", await h.Db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.keno_result_override"));

        Assert.True(await h.Admin.ClearAsync(Keno, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(Keno, actor, "smokeadmin", Ip, Ct));
        Assert.Null(await h.Admin.PendingAsync(Keno, Ct));
        Assert.Equal(
            "keno.result.clear,keno.result.set,keno.result.set",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE action LIKE 'keno.%'"));
        Assert.Equal(
            """{"balls": [31, 32, 33, 34, 35, 36, 37, 38, 39, 40]}""",
            await h.Db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'keno.result.set' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var h = await Harness.CreateAsync(fixture, registrationOpen: true);
        var actor = await h.InsertAdminAsync();

        var refused = await h.Admin.SetAsync(Keno, Low, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(KenoResultSetResult.Disabled, refused.Result);
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.keno_result_override"));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'keno.result.set.refused'"));
    }

    [Theory]
    [InlineData("1,2,3,4,5,6,7,8,9")]
    [InlineData("1,2,3,4,5,6,7,8,9,10,11")]
    [InlineData("1,2,3,4,5,6,7,8,9,9")]
    [InlineData("0,2,3,4,5,6,7,8,9,10")]
    [InlineData("1,2,3,4,5,6,7,8,9,41")]
    public async Task Anything_but_ten_different_balls_of_1_to_40_is_refused_and_nothing_written(string text)
    {
        var balls = text.Split(',').Select(ball => int.Parse(ball, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Admin.SetAsync(Keno, balls, actor, "smokeadmin", null, Ip, Ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Admin.PreviewAsync(Keno, balls, Ct));
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.keno_result_override"));
    }

    [Fact]
    public async Task The_admin_host_cannot_mark_a_result_applied()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.Admin.SetAsync(Keno, Low, actor, "smokeadmin", null, Ip, Ct);

        await using var command = h.Backoffice.CreateCommand("UPDATE game.keno_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    /// <summary>The admin host never reads Keno's rounds, bets, tickets or saved sets itself: only through the board's definer function (V242), which it may run.</summary>
    [Fact]
    public async Task The_admin_host_reads_the_game_only_through_the_board()
    {
        await using var h = await Harness.CreateAsync(fixture);

        foreach (var table in new[] { "game.keno_round", "game.keno_round_player", "game.keno_round_gate", "game.keno_bet", "game.keno_ticket", "game.keno_saved_set" })
        {
            Assert.False(await h.Db.ScalarAsync<bool>($"SELECT has_table_privilege('backoffice_app', '{table}', 'SELECT')"), table);
        }

        Assert.True(await h.Db.ScalarAsync<bool>("SELECT has_function_privilege('backoffice_app', 'game.keno_admin_table(smallint)', 'EXECUTE')"));
        Assert.False(await h.Db.ScalarAsync<bool>("SELECT has_function_privilege('platform_app', 'game.keno_admin_table(smallint)', 'EXECUTE')"));
    }

    [Fact]
    public async Task The_board_of_a_game_with_no_round_is_empty_and_ten_balls_leave_nothing()
    {
        await using var h = await Harness.CreateAsync(fixture);

        var board = JsonNode.Parse(await h.Admin.TableAsync(Keno, Ct))!;
        var preview = await h.Admin.PreviewAsync(Keno, Low, Ct);

        Assert.Null(board["round"]);
        Assert.Null(board["pending"]);
        Assert.Null(board["refused"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Empty(board["tickets"]!.AsArray());
        Assert.Empty(board["hot"]!.AsArray());
        Assert.Equal([2, 3, 4, 5, 6, 7, 8], board["ticketKinds"]!.AsArray().Select(kind => (int)kind!["numbers"]!));
        Assert.All(board["ticketKinds"]!.AsArray(), kind => Assert.Equal(0, (int)kind!["tickets"]!));
        Assert.Equal((55, 0L, 0L, 0L, false), (preview.Total, preview.Staked, preview.Returned, preview.HouseNet, preview.HitsAJackpot));
    }

    /// <summary>
    /// The jackpot ask (V243) through the admin host: refused, audited and nothing written while the game's jackpots do not run — an ask no close reads
    /// would stand for ever —; with them on, the function's answer (no round taking bets: 'closed'), audited; the board says whether they run.
    /// </summary>
    [Fact]
    public async Task The_jackpot_ask_runs_only_while_the_jackpots_do_and_every_ask_is_audited()
    {
        await using (var off = await Harness.CreateAsync(fixture))
        {
            var actor = await off.InsertAdminAsync();
            var refused = await off.Admin.AskJackpotAsync(Keno, 6, actor, "smokeadmin", null, Ip, Ct);
            Assert.Equal(JackpotPopAskResult.Disabled, refused.Result);
            Assert.Equal(0L, await off.Db.ScalarAsync<long>("SELECT count(*) FROM game.jackpot_pop"));
            Assert.Equal(
                """{"tier": 6, "reason": "jackpot_off"}""",
                await off.Db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'jackpot.pop.refused'"));
            var board = JsonNode.Parse(await off.Admin.TableAsync(Keno, Ct))!;
            Assert.False((bool)board["jackpot"]!["on"]!);
            Assert.Equal("6:50000000,8:500000000", string.Join(',', board["jackpot"]!["pools"]!.AsArray().Select(pool => $"{(int)pool!["tier"]!}:{(long)pool["amount"]!}")));
        }

        await using var on = await Harness.CreateAsync(fixture, jackpot: true);
        var admin = await on.InsertAdminAsync();
        var closed = await on.Admin.AskJackpotAsync(Keno, 8, admin, "smokeadmin", "thử", Ip, Ct);
        Assert.Equal((JackpotPopAskResult.NotAsked, "closed"), (closed.Result, closed.Refused));
        Assert.Equal(
            """{"tier": 8, "refused": "closed"}""",
            await on.Db.ScalarAsync<string>("SELECT detail::text FROM audit.event WHERE action = 'jackpot.pop.not_asked'"));
        Assert.True((bool)JsonNode.Parse(await on.Admin.TableAsync(Keno, Ct))!["jackpot"]!["on"]!);
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db, bool registrationOpen, bool jackpot)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [IdentityOptions.RegistrationOpenKey] = registrationOpen ? "true" : "false",
                    ["Jackpot:Games:415:Enabled"] = jackpot ? "true" : "false",
                })
                .Build();
            Admin = new KenoResultAdmin(Backoffice, configuration);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public KenoResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool registrationOpen = false, bool jackpot = false) =>
            new(await fixture.CreateDatabaseAsync(), registrationOpen, jackpot);

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForKenoTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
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
