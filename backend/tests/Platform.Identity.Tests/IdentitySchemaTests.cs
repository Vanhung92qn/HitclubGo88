using Npgsql;
using Platform.Core.Identity;
using Platform.Infrastructure.Identity;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// What the database itself guarantees about identity (V003_identity.sql), whatever the application does: the referral
/// tree cannot loop, a path matches its referrer, names follow the rules, and the runtime role cannot rewrite who a
/// player is, delete one, or store a password or a token in clear.
/// </summary>
public sealed class IdentitySchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_referrer_must_be_an_older_player_so_the_tree_cannot_loop()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var older = await h.SignUpAsync("older0001", "oldershow1");

        // A younger player as referrer — the only way a loop could start — and oneself as referrer.
        var younger = await InsertAsAdminAsync(h, id: older.PlayerId - 1, referrerId: older.PlayerId, path: $"{older.PlayerId}.{older.PlayerId - 1}");
        var self = await InsertAsAdminAsync(h, id: older.PlayerId + 100, referrerId: older.PlayerId + 100, path: $"{older.PlayerId + 100}");

        Assert.Equal("ck_player_referrer_is_older", younger?.ConstraintName);
        // Oneself as referrer: refused before the CHECK, by the path check (the referrer row does not exist yet).
        Assert.Contains(self?.SqlState, new[] { "IDN01", PostgresErrorCodes.CheckViolation, PostgresErrorCodes.ForeignKeyViolation });
    }

    [Fact]
    public async Task Player_ids_come_out_of_the_sequence_in_order_across_connections()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        // Sign-up finds the referrer BEFORE drawing its own id and relies on the referrer's id being the smaller one
        // (ck_player_referrer_is_older). With a sequence cache, two connections draw from different ranges and a valid
        // invite code would intermittently fail (review round 3).
        Assert.Equal(1, await h.CountAsync("SELECT seqcache FROM pg_sequence WHERE seqrelid = 'identity.player_id_seq'::regclass"));
    }

    [Fact]
    public async Task A_referral_path_deeper_than_the_limit_is_refused_by_the_database_too()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var chain = await h.BuildReferralChainAsync(IdentityRules.MaxReferralDepth);
        var deepest = chain[^1];
        var path = string.Join('.', chain) + "." + (deepest + 1);

        var tooDeep = await InsertAsAdminAsync(h, id: deepest + 1, referrerId: deepest, path: path);

        Assert.Equal("ck_player_referral_depth", tooDeep?.ConstraintName);
    }

    [Fact]
    public async Task A_referral_path_must_be_the_referrers_path_plus_the_player()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var root = await h.SignUpAsync("pathroot01", "pathshow01");
        var id = root.PlayerId + 100;

        var detached = await InsertAsAdminAsync(h, id, root.PlayerId, path: $"{id}");
        var foreign = await InsertAsAdminAsync(h, id, root.PlayerId, path: $"999.{id}");
        var right = await InsertAsAdminAsync(h, id, root.PlayerId, path: $"{root.PlayerId}.{id}");

        Assert.Equal("IDN01", detached?.SqlState);
        Assert.Equal("IDN01", foreign?.SqlState);
        Assert.Null(right);
    }

    [Theory]
    [InlineData("Upper001", "display01")]
    [InlineData("dealer_x1", "display01")]
    [InlineData("short", "display01")]
    [InlineData("player0001", "UPPERCASE1")]
    [InlineData("player0001", "player0001")]
    public async Task Names_outside_the_rules_are_refused_by_the_database_too(string username, string displayName)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);

        var error = await InsertAsAdminAsync(h, id: 1000, referrerId: null, path: "1000", username, displayName);

        Assert.Equal(PostgresErrorCodes.CheckViolation, error?.SqlState);
    }

    [Theory]
    [InlineData("UPDATE identity.player SET username = 'renamed01'")]
    [InlineData("UPDATE identity.player SET display_name = 'renamed01'")]
    [InlineData("UPDATE identity.player SET kind = 2")]
    [InlineData("UPDATE identity.player SET referrer_id = NULL")]
    [InlineData("UPDATE identity.player SET referral_path = '1'")]
    [InlineData("UPDATE identity.player SET status = 2")]
    [InlineData("DELETE FROM identity.player")]
    [InlineData("UPDATE identity.login SET player_id = 1")]
    [InlineData("UPDATE identity.access_token SET expires_at = now() + interval '10 years'")]
    [InlineData("UPDATE identity.login SET expires_at = now() + interval '10 years'")]
    [InlineData("UPDATE identity.socket_signature SET login_id = 1")]
    public async Task The_runtime_role_cannot_rewrite_who_a_player_is_or_delete_one(string sql)
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        await h.SignUpAsync("rights001", "rightsshow1");

        await using var command = h.Db.App.CreateCommand(sql);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }

    [Fact]
    public async Task No_password_or_token_is_stored_in_clear()
    {
        await using var h = await IdentityHarness.CreateAsync(fixture);
        var signedIn = await h.SignUpAsync("clear0001", "clearshow1", "secret123");
        var t = signedIn.Tokens;

        // Every text and bytea column of the schema, searched for the password and each secret credential.
        var stored = await h.Db.ScalarAsync<string>(
            """
            SELECT string_agg(row_to_json(x)::text, ' ')
              FROM (SELECT * FROM identity.player) AS x
            """)
            + await h.Db.ScalarAsync<string>("SELECT string_agg(encode(hash, 'escape'), ' ') FROM identity.refresh_token")
            + await h.Db.ScalarAsync<string>("SELECT string_agg(encode(hash, 'escape'), ' ') FROM identity.access_token")
            + await h.Db.ScalarAsync<string>("SELECT string_agg(encode(hash, 'escape'), ' ') FROM identity.socket_signature");

        Assert.Contains("clear0001", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("secret123", stored, StringComparison.Ordinal);
        Assert.DoesNotContain(t.AccessToken, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(t.RefreshToken, stored, StringComparison.Ordinal);
        Assert.DoesNotContain(t.Signature, stored, StringComparison.Ordinal);
        Assert.Equal(1, await h.CountAsync($"SELECT count(*) FROM identity.refresh_token WHERE hash = decode('{Convert.ToHexString(Credentials.Hash(t.RefreshToken))}', 'hex')"));
    }

    /// <summary>Inserts as the OWNER (whom privileges do not stop) to reach the constraints themselves.</summary>
    private static async Task<PostgresException?> InsertAsAdminAsync(
        IdentityHarness h,
        long id,
        long? referrerId,
        string path,
        string username = "schema0001",
        string displayName = "schemashow1")
    {
        await using var command = h.Db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referrer_id, referral_path)
            VALUES ($1, 1, $2, $3, 'AQAAAAIAAYagAAAAEPlaceholderHashForSchemaTestsOnly==', 'abcdefgh', $4, $5::ltree)
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = username });
        command.Parameters.Add(new NpgsqlParameter { Value = displayName });
        command.Parameters.Add(new NpgsqlParameter { Value = referrerId is { } r ? r : DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint });
        command.Parameters.Add(new NpgsqlParameter { Value = path });
        try
        {
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex;
        }
    }
}
