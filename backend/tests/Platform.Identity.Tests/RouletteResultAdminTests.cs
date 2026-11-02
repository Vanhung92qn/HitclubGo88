using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin's Roulette set-result (chỉnh cầu) over V190 on a real PostgreSQL (docs/THIET-KE-ROULETTE.md §4.13): the admin host (<see cref="RouletteResultAdmin"/>, backoffice_app) sets a number
/// behind the lab gate, a new one replacing the one that waits, and clears it; every set, refusal and clear is audited; the admin host can never mark one applied — only the game host's close does
/// (RouletteRoundStoreTests).
/// </summary>
public sealed class RouletteResultAdminTests(PostgresFixture fixture)
{
    private const short ThreeD = 427;
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.7");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_set_replaces_the_one_that_waits_and_a_clear_cancels_it_all_audited()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        var first = await h.Admin.SetAsync(ThreeD, 17, actor, "smokeadmin", null, Ip, Ct);
        var second = await h.Admin.SetAsync(ThreeD, 0, actor, "smokeadmin", "ván sau", Ip, Ct);

        Assert.Equal(RouletteResultSetResult.Ok, first.Result);
        Assert.Equal((0, "admin:smokeadmin", "ván sau"), (second.Pending!.Number, second.Pending.CreatedBy, second.Pending.Note));
        Assert.Equal(second.Pending, await h.Admin.PendingAsync(ThreeD, Ct));
        Assert.Equal("1,3", await h.Db.ScalarAsync<string>("SELECT string_agg(status::text, ',' ORDER BY status) FROM game.roulette_result_override"));

        Assert.True(await h.Admin.ClearAsync(ThreeD, actor, "smokeadmin", Ip, Ct));
        Assert.False(await h.Admin.ClearAsync(ThreeD, actor, "smokeadmin", Ip, Ct));
        Assert.Null(await h.Admin.PendingAsync(ThreeD, Ct));
        Assert.Equal(
            "roulette.result.clear,roulette.result.set,roulette.result.set",
            await h.Db.ScalarAsync<string>("SELECT string_agg(action, ',' ORDER BY action) FROM audit.event WHERE action LIKE 'roulette.%'"));
    }

    [Fact]
    public async Task A_set_is_refused_and_audited_while_public_sign_up_is_open()
    {
        await using var h = await Harness.CreateAsync(fixture, registrationOpen: true);
        var actor = await h.InsertAdminAsync();

        var refused = await h.Admin.SetAsync(ThreeD, 17, actor, "smokeadmin", null, Ip, Ct);

        Assert.Equal(RouletteResultSetResult.Disabled, refused.Result);
        Assert.Equal(0L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM game.roulette_result_override"));
        Assert.Equal(1L, await h.Db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'roulette.result.set.refused'"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(37)]
    public async Task A_number_off_the_wheel_is_refused(int number)
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Admin.SetAsync(ThreeD, number, actor, "smokeadmin", null, Ip, Ct));
    }

    [Fact]
    public async Task The_admin_host_cannot_mark_a_result_applied()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.Admin.SetAsync(ThreeD, 17, actor, "smokeadmin", null, Ip, Ct);

        await using var command = h.Backoffice.CreateCommand("UPDATE game.roulette_result_override SET status = 2, applied_round_id = 1, applied_at = now()");
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task The_board_of_a_game_with_no_round_is_empty_and_says_every_number_leaves_nothing()
    {
        await using var h = await Harness.CreateAsync(fixture);

        var board = JsonNode.Parse(await h.Admin.TableAsync(ThreeD, Ct))!;

        Assert.Null(board["round"]);
        Assert.Null(board["pending"]);
        Assert.Empty(board["gates"]!.AsArray());
        Assert.Empty(board["hot"]!.AsArray());
        Assert.Equal(37, board["numbers"]!.AsArray().Count);
        Assert.All(board["numbers"]!.AsArray(), line => Assert.Equal(0, (long)line!["houseNet"]!));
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
            Admin = new RouletteResultAdmin(Backoffice, configuration);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public RouletteResultAdmin Admin { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture, bool registrationOpen = false) =>
            new(await fixture.CreateDatabaseAsync(), registrationOpen);

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('smokeadmin', 'smokeadmin', 'AQAAAAIAAYagAAAAEPlaceholderHashForRouletteTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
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
