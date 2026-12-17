using System.Net;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin panel's game open/close (GameAdmin over V036), connected as backoffice_app. The switch rows are the ones the
/// migrations seed (gid 1 Tiến Lên — table-hosted; 100 Tài Xỉu open; the rest closed); the lease epoch is set as the OWNER
/// to stand in for "a host has driven it". Proves the API-side rule: opening a table-hosted or never-driven game is
/// refused with no change (dropping that check turns the two refusal tests red), while closing is always allowed, and
/// every open/close path audits.
/// </summary>
public sealed class GameAdminTests(PostgresFixture fixture)
{
    private const string ActorName = "smokeadmin";
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lists_games_with_driven_and_table_hosted_signals()
    {
        await using var h = await Harness.CreateAsync(fixture);
        await h.SetLeaseEpochAsync(100, 5);   // Tài Xỉu: a host has driven it
        await h.ClearLeaseAsync(407);          // Sicbo: no driver

        var byId = (await h.Games.ListAsync(Ct)).ToDictionary(r => r.GameId);

        Assert.True(byId.ContainsKey(1) && byId.ContainsKey(100) && byId.ContainsKey(407));
        Assert.True(byId[1].TableHosted);      // card game (game.card_game)
        Assert.False(byId[407].TableHosted);
        Assert.True(byId[100].Driven);         // epoch 5
        Assert.False(byId[407].Driven);        // no lease
    }

    [Fact]
    public async Task Opens_a_driven_game_and_audits()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.SetLeaseEpochAsync(407, 3);

        var outcome = await h.Games.SetAsync(407, open: true, actor, ActorName, "mở để kiểm thử", Ip, Ct);

        Assert.Equal(GameSwitchResult.Ok, outcome.Result);
        Assert.True(outcome.Changed);
        Assert.True(outcome.Row!.Open);
        Assert.Equal("admin:smokeadmin", outcome.Row.ChangedBy);
        Assert.True(await h.OpenAsync(407));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'game.open' AND target = 'game_switch:407'"));
    }

    [Fact]
    public async Task Refuses_opening_a_table_hosted_game_even_when_driven()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.SetLeaseEpochAsync(1, 9);   // driven, but table-hosted wins

        var outcome = await h.Games.SetAsync(1, open: true, actor, ActorName, null, Ip, Ct);

        Assert.Equal(GameSwitchResult.NotOpenable, outcome.Result);
        Assert.Equal("table_hosted", outcome.Reason);
        Assert.False(await h.OpenAsync(1));   // unchanged
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'game.open.refused' AND target = 'game_switch:1'"));
    }

    [Fact]
    public async Task Refuses_opening_a_game_with_no_driver()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.ClearLeaseAsync(2009);   // Xóc Đĩa 2009: no driver

        var outcome = await h.Games.SetAsync(2009, open: true, actor, ActorName, null, Ip, Ct);

        Assert.Equal(GameSwitchResult.NotOpenable, outcome.Result);
        Assert.Equal("no_driver", outcome.Reason);
        Assert.False(await h.OpenAsync(2009));
    }

    [Fact]
    public async Task Closes_any_game_even_without_a_driver()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.ClearLeaseAsync(100);   // Tài Xỉu is open by default; close it, no driver check on close

        var outcome = await h.Games.SetAsync(100, open: false, actor, ActorName, "tạm dừng", Ip, Ct);

        Assert.Equal(GameSwitchResult.Ok, outcome.Result);
        Assert.True(outcome.Changed);
        Assert.False(outcome.Row!.Open);
        Assert.False(await h.OpenAsync(100));
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'game.close' AND target = 'game_switch:100'"));
    }

    [Fact]
    public async Task Setting_a_missing_game_is_not_found()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        Assert.Equal(GameSwitchResult.NotFound, (await h.Games.SetAsync(999, open: false, actor, ActorName, null, Ip, Ct)).Result);
    }

    [Fact]
    public async Task Repeating_an_open_does_not_change_or_re_audit()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.SetLeaseEpochAsync(407, 3);

        Assert.True((await h.Games.SetAsync(407, open: true, actor, ActorName, null, Ip, Ct)).Changed);
        var again = await h.Games.SetAsync(407, open: true, actor, ActorName, null, Ip, Ct);

        Assert.Equal(GameSwitchResult.Ok, again.Result);
        Assert.False(again.Changed);
        Assert.Equal(1, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'game.open' AND target = 'game_switch:407'"));
    }

    private sealed class Harness : IAsyncDisposable
    {
        private Harness(TestDatabase db)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Games = new GameAdmin(Backoffice);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public GameAdmin Games { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture) => new(await fixture.CreateDatabaseAsync());

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        public Task<bool> OpenAsync(short gameId) => Db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {gameId}");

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

        public async Task SetLeaseEpochAsync(short gameId, long epoch)
        {
            await using var upsert = Db.Admin.CreateCommand(
                "INSERT INTO game.lease (game_id, epoch) VALUES ($1, $2) ON CONFLICT (game_id) DO UPDATE SET epoch = $2");
            upsert.Parameters.Add(new NpgsqlParameter { Value = gameId });
            upsert.Parameters.Add(new NpgsqlParameter { Value = epoch });
            await upsert.ExecuteNonQueryAsync(Ct);
        }

        public async Task ClearLeaseAsync(short gameId)
        {
            await using var delete = Db.Admin.CreateCommand("DELETE FROM game.lease WHERE game_id = $1");
            delete.Parameters.Add(new NpgsqlParameter { Value = gameId });
            await delete.ExecuteNonQueryAsync(Ct);
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
