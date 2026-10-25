using System.Net;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The admin player directory (PlayerDirectory over V034), connected as backoffice_app like the admin host: the filtered,
/// paged list with balances and the effective label (COALESCE of label and kind), and setting / clearing a player's
/// label with an audit row. Players and balances are inserted as the OWNER (the admin role cannot); the queries then run
/// as backoffice_app, so they also prove the Phase 2 grants are enough.
/// </summary>
public sealed class PlayerDirectoryTests(PostgresFixture fixture)
{
    private static readonly IPAddress Ip = IPAddress.Parse("203.0.113.9");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lists_players_with_balance_and_effective_label()
    {
        await using var h = await Harness.CreateAsync(fixture);
        await h.InsertPlayerAsync(1, kind: 1, label: null, status: 1, main: 10_000_000, safe: 0);
        await h.InsertPlayerAsync(2, kind: 1, label: 4, status: 1, main: 5_000_000, safe: 0);           // marketing
        await h.InsertPlayerAsync(3, kind: 2, label: null, status: 1, main: 1_000, safe: 0);            // bot
        await h.InsertPlayerAsync(5, kind: 1, label: 7, status: 1, main: 2_000_000, safe: 500_000);     // vip, main + safe

        var page = await h.Directory.ListAsync(new PlayerFilter(null, null, null, null, 1, 50), Ct);

        Assert.Equal(4, page.Total);
        var byId = page.Items.ToDictionary(p => p.Id);
        Assert.Equal(10_000_000, byId[1].Balance);
        Assert.Equal(2_500_000, byId[5].Balance);              // main + safe (kind 1 + 2)
        Assert.Equal((short)1, byId[1].EffectiveLabel);        // human, label unset -> kind
        Assert.Null(byId[1].Label);
        Assert.Equal((short)4, byId[2].EffectiveLabel);        // explicit marketing
        Assert.Equal((short)2, byId[3].EffectiveLabel);        // bot, label unset -> kind
        Assert.Equal((short)7, byId[5].EffectiveLabel);        // explicit vip
    }

    [Fact]
    public async Task Filters_by_kind_effective_label_status_and_search()
    {
        await using var h = await Harness.CreateAsync(fixture);
        await h.InsertPlayerAsync(1, kind: 1, label: null, status: 1, main: 0, safe: 0);
        await h.InsertPlayerAsync(2, kind: 1, label: 4, status: 1, main: 0, safe: 0);   // marketing
        await h.InsertPlayerAsync(3, kind: 2, label: null, status: 1, main: 0, safe: 0); // bot
        await h.InsertPlayerAsync(4, kind: 3, label: null, status: 2, main: 0, safe: 0); // crowd, disabled

        Assert.Equal([1L, 2L], (await h.Directory.ListAsync(new PlayerFilter(null, 1, null, null, 1, 50), Ct)).Items.Select(p => p.Id).Order());
        Assert.Equal([2L], (await h.Directory.ListAsync(new PlayerFilter(null, null, 4, null, 1, 50), Ct)).Items.Select(p => p.Id)); // effective label marketing
        Assert.Equal([3L], (await h.Directory.ListAsync(new PlayerFilter(null, null, 2, null, 1, 50), Ct)).Items.Select(p => p.Id)); // bot via COALESCE(label,kind)
        Assert.Equal([4L], (await h.Directory.ListAsync(new PlayerFilter(null, null, null, 2, 1, 50), Ct)).Items.Select(p => p.Id)); // disabled
        Assert.Equal([3L], (await h.Directory.ListAsync(new PlayerFilter("pdir0003", null, null, null, 1, 50), Ct)).Items.Select(p => p.Id)); // search username
    }

    [Fact]
    public async Task Paginates_with_a_total_over_all_matches()
    {
        await using var h = await Harness.CreateAsync(fixture);
        for (var id = 1; id <= 5; id++)
        {
            await h.InsertPlayerAsync(id, kind: 1, label: null, status: 1, main: 0, safe: 0);
        }

        var first = await h.Directory.ListAsync(new PlayerFilter(null, null, null, null, Page: 1, PageSize: 2), Ct);
        var third = await h.Directory.ListAsync(new PlayerFilter(null, null, null, null, Page: 3, PageSize: 2), Ct);

        Assert.Equal(5, first.Total);
        Assert.Equal([1L, 2L], first.Items.Select(p => p.Id));
        Assert.Equal([5L], third.Items.Select(p => p.Id));     // last page: one left over
    }

    [Fact]
    public async Task Sets_clears_and_audits_a_label()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();
        await h.InsertPlayerAsync(1, kind: 1, label: null, status: 1, main: 0, safe: 0);

        Assert.True(await h.Directory.SetLabelAsync(1, label: 4, actorUserId: actor, Ip, Ct));
        var afterSet = (await h.Directory.ListAsync(new PlayerFilter(null, null, null, null, 1, 50), Ct)).Items.Single();
        Assert.Equal((short)4, afterSet.Label);
        Assert.Equal((short)4, afterSet.EffectiveLabel);

        Assert.True(await h.Directory.SetLabelAsync(1, label: null, actorUserId: actor, Ip, Ct));   // clear -> inherit from kind
        var afterClear = (await h.Directory.ListAsync(new PlayerFilter(null, null, null, null, 1, 50), Ct)).Items.Single();
        Assert.Null(afterClear.Label);
        Assert.Equal((short)1, afterClear.EffectiveLabel);

        Assert.Equal(2, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'player.label.set' AND target = 'player:1'"));
    }

    [Fact]
    public async Task Setting_a_label_on_a_missing_player_changes_nothing()
    {
        await using var h = await Harness.CreateAsync(fixture);
        var actor = await h.InsertAdminAsync();

        Assert.False(await h.Directory.SetLabelAsync(999, label: 4, actorUserId: actor, Ip, Ct));
        Assert.Equal(0, await h.CountAsync("SELECT count(*) FROM audit.event WHERE action = 'player.label.set'"));
    }

    private sealed class Harness : IAsyncDisposable
    {
        private const string Alphabet = "23456789abcdefghjkmnpqrstuvwxyz"; // matches ck_player_invite_code

        private Harness(TestDatabase db)
        {
            Db = db;
            Backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            Directory = new PlayerDirectory(Backoffice);
        }

        public TestDatabase Db { get; }

        public NpgsqlDataSource Backoffice { get; }

        public PlayerDirectory Directory { get; }

        public static async Task<Harness> CreateAsync(PostgresFixture fixture) => new(await fixture.CreateDatabaseAsync());

        public Task<long> CountAsync(string sql) => Db.ScalarAsync<long>(sql);

        public async Task InsertPlayerAsync(long id, short kind, short? label, short status, long main, long safe)
        {
            await using (var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, status, label)
                VALUES ($1, $2, $3, $4, 'AQAAAAIAAYagAAAAEPlaceholderHashForDirTestsOnly==', $5, $1::text::ltree, $6, $7)
                """))
            {
                insert.Parameters.Add(new NpgsqlParameter { Value = id });
                insert.Parameters.Add(new NpgsqlParameter { Value = kind });
                insert.Parameters.Add(new NpgsqlParameter { Value = $"pdir{id:D4}" });
                insert.Parameters.Add(new NpgsqlParameter { Value = $"pshow{id:D4}" });
                insert.Parameters.Add(new NpgsqlParameter { Value = InviteCode(id) });
                insert.Parameters.Add(new NpgsqlParameter { Value = status });
                insert.Parameters.Add(new NpgsqlParameter { Value = label.HasValue ? label.Value : DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Smallint });
                await insert.ExecuteNonQueryAsync(Ct);
            }

            if (main > 0)
            {
                await AddAccountAsync(id, kind: 1, main);
            }

            if (safe > 0)
            {
                await AddAccountAsync(id, kind: 2, safe);
            }
        }

        public async Task<long> InsertAdminAsync()
        {
            await using var insert = Db.Admin.CreateCommand(
                """
                INSERT INTO backoffice.admin_user (username, display_name, password_hash, totp_secret, status)
                VALUES ('actor', 'actor', 'AQAAAAIAAYagAAAAEPlaceholderHashForDirTestsOnly==', decode(repeat('00', 40), 'hex'), 1)
                RETURNING id
                """);
            return (long)(await insert.ExecuteScalarAsync(Ct))!;
        }

        private async Task AddAccountAsync(long ownerId, short kind, long balance)
        {
            await using var insert = Db.Admin.CreateCommand(
                "INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id, asset, balance) VALUES ($1, false, false, $2, 1, $3)");
            insert.Parameters.Add(new NpgsqlParameter { Value = kind });
            insert.Parameters.Add(new NpgsqlParameter { Value = ownerId });
            insert.Parameters.Add(new NpgsqlParameter { Value = balance });
            await insert.ExecuteNonQueryAsync(Ct);
        }

        private static string InviteCode(long id)
        {
            var chars = new char[8];
            var n = id + 1_000_000;
            for (var i = 7; i >= 0; i--)
            {
                chars[i] = Alphabet[(int)(n % Alphabet.Length)];
                n /= Alphabet.Length;
            }

            return new string(chars);
        }

        public async ValueTask DisposeAsync()
        {
            await Backoffice.DisposeAsync();
            await Db.DisposeAsync();
        }
    }
}
