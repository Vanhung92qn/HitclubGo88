using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Platform.Infrastructure.Games.Live.Relay;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.Live.Relay;

/// <summary>
/// A relay source's keys for its receiving servers on real PostgreSQL (docs/THIET-KE-NGUON-LIVE-CHUNG.md §10, V552): shown once, kept as
/// their SHA-256 alone, one live key a name, a revoked key never opening again; given and revoked only through the two SECURITY DEFINER
/// functions of a NOLOGIN live_relay_keeper that can do nothing else.
/// </summary>
public sealed class LiveRelayConsumerTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_key_is_shown_once_kept_as_its_hash_alone_and_opens_until_it_is_revoked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var consumers = new LiveRelayConsumers(db.App);

        var key = await consumers.AddAsync("vps-2", Ct);
        Assert.NotNull(key);
        Assert.Equal(43, key.Length);
        Assert.Equal(Hex(key), await db.ScalarAsync<string>("SELECT encode(key_hash, 'hex') FROM game.live_relay_consumer WHERE name = 'vps-2'"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            $"SELECT count(*) FROM game.live_relay_consumer AS c WHERE position('{key}' IN c::text) > 0"));
        Assert.Null(await consumers.AddAsync("vps-2", Ct));

        Assert.Equal(new LiveRelayConsumer("vps-2"), await consumers.ResolveAsync(key, Ct));
        var seen = await db.ScalarAsync<DateTime>("SELECT last_seen_at FROM game.live_relay_consumer WHERE name = 'vps-2'");
        Assert.Equal(new LiveRelayConsumer("vps-2"), await consumers.ResolveAsync(key, Ct));
        Assert.Equal(seen, await db.ScalarAsync<DateTime>("SELECT last_seen_at FROM game.live_relay_consumer WHERE name = 'vps-2'"));
        foreach (var wrong in new[] { null, "", key + "x", key[..^1], new string('a', LiveRelayConsumers.MostKeyLength + 1) })
        {
            Assert.Null(await consumers.ResolveAsync(wrong, Ct));
        }

        Assert.True(await consumers.RevokeAsync("vps-2", Ct));
        Assert.Null(await consumers.ResolveAsync(key, Ct));
        Assert.False(await consumers.RevokeAsync("vps-2", Ct));

        // The name takes a new key; the revoked one stays shut.
        var again = await consumers.AddAsync("vps-2", Ct);
        Assert.NotNull(again);
        Assert.NotEqual(key, again);
        Assert.Equal(new LiveRelayConsumer("vps-2"), await consumers.ResolveAsync(again, Ct));
        Assert.Null(await consumers.ResolveAsync(key, Ct));
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM game.live_relay_consumer WHERE name = 'vps-2'"));
        await Assert.ThrowsAsync<ArgumentException>(() => consumers.AddAsync("Bad Name", Ct));
    }

    [Fact]
    public async Task The_runtime_role_gives_and_revokes_keys_only_through_the_keepers_two_functions_and_the_keeper_can_do_nothing_else()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var key = await new LiveRelayConsumers(db.App).AddAsync("vps-2", Ct);
        Assert.NotNull(key);

        foreach (var statement in new[]
                 {
                     $"INSERT INTO game.live_relay_consumer (key_hash, name) VALUES ('\\x{new string('0', 64)}', 'other')",
                     "UPDATE game.live_relay_consumer SET revoked_at = NULL",
                     "UPDATE game.live_relay_consumer SET revoked_at = now()",
                     "DELETE FROM game.live_relay_consumer",
                 })
        {
            await using var command = db.App.CreateCommand(statement);
            var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        Assert.Equal(1L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles
             WHERE rolname = 'live_relay_keeper' AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreaterole AND NOT rolcreatedb
               AND NOT rolreplication AND NOT rolbypassrls AND NOT rolinherit
            """));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'live_relay_keeper'::regrole OR m.roleid = 'live_relay_keeper'::regrole"));
        Assert.Equal("live_relay_add_key live_relay_revoke_key", await db.ScalarAsync<string>(
            """
            SELECT string_agg(p.proname, ' ' ORDER BY p.proname)
              FROM pg_proc AS p
             WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE 'live_relay%key' AND p.prosecdef
               AND p.proowner = 'live_relay_keeper'::regrole AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
               AND NOT has_function_privilege('public', p.oid, 'EXECUTE')
            """));
        // The keeper owns these two and nothing else in the database; it holds no privilege beyond the table's three columns.
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT (SELECT count(*) FROM pg_class AS c WHERE c.relowner = 'live_relay_keeper'::regrole)
                 + (SELECT count(*) FROM pg_proc AS p WHERE p.proowner = 'live_relay_keeper'::regrole AND p.proname NOT IN ('live_relay_add_key', 'live_relay_revoke_key'))
                 + (SELECT count(*) FROM pg_class AS c CROSS JOIN LATERAL aclexplode(c.relacl) AS x WHERE x.grantee = 'live_relay_keeper'::regrole)
            """));
        Assert.Equal("key_hash:INSERT key_hash:SELECT name:INSERT name:SELECT revoked_at:SELECT revoked_at:UPDATE", await db.ScalarAsync<string>(
            """
            SELECT string_agg(a.attname || ':' || x.privilege_type, ' ' ORDER BY a.attname, x.privilege_type)
              FROM pg_class AS c
              JOIN pg_attribute AS a ON a.attrelid = c.oid
             CROSS JOIN LATERAL aclexplode(a.attacl) AS x
             WHERE x.grantee = 'live_relay_keeper'::regrole
            """));
    }

    private static string Hex(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
