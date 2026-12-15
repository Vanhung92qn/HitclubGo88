using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Giftcodes;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.MoneyAdjustments;
using Platform.Ledger.Tests.TaiXiu;
using static Platform.Ledger.Tests.Giftcodes.GiftcodeStoreTests;

namespace Platform.Ledger.Tests.Giftcodes;

/// <summary>
/// What V520 and V521 hold by themselves, whoever writes (docs/THIET-KE-GIFTCODE.md §2): the caps as CHECKs, what never changes as
/// assert-only triggers — even for the owner of the database —, a person's code by its foreign key, and who may do what: the runtime
/// role moves only the counters, the admin host reads no table and no secret, the writer role is NOLOGIN and a member of nothing.
/// </summary>
public sealed class GiftcodeSchemaTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_writer_role_is_nologin_a_member_of_nothing_and_owns_the_writes_only()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal("false false false", await db.ScalarAsync<string>(
            "SELECT rolcanlogin || ' ' || rolsuper || ' ' || rolinherit FROM pg_roles WHERE rolname = 'giftcode_admin'"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members WHERE member = 'giftcode_admin'::regrole OR roleid = 'giftcode_admin'::regrole"));
        Assert.Equal(
            "admin_add_giftcodes giftcode_admin t,admin_create_giftcode_campaign giftcode_admin t,admin_giftcode_campaign admin_board_reader t,"
            + "admin_giftcode_campaigns admin_board_reader t,admin_giftcode_codes admin_board_reader t,admin_giftcode_redemptions admin_board_reader t,"
            + "admin_player_giftcodes admin_board_reader t,admin_revoke_giftcode giftcode_admin t,admin_set_giftcode_campaign_status giftcode_admin t,admin_update_giftcode_campaign giftcode_admin t",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(p.proname || ' ' || p.proowner::regrole || ' ' || CASE WHEN p.prosecdef THEN 't' ELSE 'f' END, ',' ORDER BY p.proname)
                  FROM pg_proc AS p
                 WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE 'admin\_%giftcode%'
                """));
        // The admin host executes them; nobody else (the triggers' functions run only as triggers). Saw them: 12 functions (V540's
        // player detail reads a player's giftcodes, admin_board_reader's like the other reads).
        Assert.Equal(12L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_proc AS p WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE '%giftcode%' AND p.prorettype <> 'trigger'::regtype"));
        Assert.Equal(0L, await db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.pronamespace = 'game'::regnamespace AND p.proname LIKE '%giftcode%' AND p.prorettype <> 'trigger'::regtype
               AND (has_function_privilege('platform_app', p.oid, 'EXECUTE') OR has_function_privilege('public', p.oid, 'EXECUTE'))
            """));
    }

    /// <summary>
    /// 🔴 A campaign's kind, amounts and secret never change — not even by the database's owner, after a use or before (mutation: drop the
    /// trigger, and the amount changes under the uses already paid); an ended campaign stays ended, counters never go down, a use is never
    /// changed nor deleted.
    /// </summary>
    [Theory]
    [InlineData("UPDATE game.giftcode_campaign SET amount_least = 1000")]
    [InlineData("UPDATE game.giftcode_campaign SET amount_most = 90000")]
    [InlineData("UPDATE game.giftcode_campaign SET kind = 2")]
    [InlineData("UPDATE game.giftcode_campaign SET secret = decode(repeat('ab', 32), 'hex')")]
    [InlineData("UPDATE game.giftcode_campaign SET used = 0, paid = 0")]
    [InlineData("UPDATE game.giftcode_code SET code = 'OTHER2027'")]
    [InlineData("UPDATE game.giftcode_code SET most_uses = 5")]
    [InlineData("UPDATE game.giftcode_code SET used = 0")]
    [InlineData("UPDATE game.giftcode_redemption SET amount = 1")]
    [InlineData("DELETE FROM game.giftcode_redemption")]
    public async Task What_never_changes_is_refused_even_to_the_owner(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(0, Ct);
        await CampaignAsync(db, "Bất biến", Shared("KEEP2027", uses: 10), await RulesAsync(db, 50_000));
        Assert.IsType<GiftcodeOutcome.Taken>(await TakeAsync(db, player.Id, "KEEP2027"));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>($"WITH x AS ({sql} RETURNING 1) SELECT 1"));

        Assert.Equal("GFT01", refused.SqlState);
        Assert.Equal("50000 50000 1 50000", await db.ScalarAsync<string>("SELECT amount_least || ' ' || amount_most || ' ' || used || ' ' || paid FROM game.giftcode_campaign"));
    }

    [Fact]
    public async Task An_ended_campaign_stays_ended()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var campaign = await CampaignAsync(db, "Hết", Shared("ENDS2027", uses: 10), await RulesAsync(db, 1_000));
        await StatusAsync(db, campaign, GiftcodeCampaignStatus.Ended);

        Assert.Equal("GFT01", (await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>("WITH x AS (UPDATE game.giftcode_campaign SET status = 1 RETURNING 1) SELECT 1"))).SqlState);
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);
        var admin = Admin(backoffice);
        var actor = await MoneyAdjustmentTests.AdminUserAsync(db);
        Assert.Equal(GiftcodeAdminResult.Ended, (await admin.SetStatusAsync(campaign, GiftcodeCampaignStatus.Active, actor, "owner", null, Ct)).Result);
        Assert.Equal(GiftcodeAdminResult.Ended, (await admin.AddCodesAsync(Guid.NewGuid(), campaign, Shared("MORE2027", 1), actor, "owner", null, Ct)).Result);
        Assert.Equal(GiftcodeAdminResult.Ended, (await admin.ChangeAsync(campaign, new GiftcodeCampaignChange("Hết", null, await RulesAsync(db, 1_000), true), actor, "owner", null, Ct)).Result);
    }

    /// <summary>🔴 The caps are constraints, not conventions: whoever writes cannot pass them (mutation: drop a CHECK and its line turns red).</summary>
    [Theory]
    [InlineData("UPDATE game.giftcode_campaign SET most_uses = 1, used = 2, paid = 2000", "ck_giftcode_campaign_uses")]
    [InlineData("UPDATE game.giftcode_campaign SET budget = 5000, used = 6, paid = 6000", "ck_giftcode_campaign_budget")]
    [InlineData("UPDATE game.giftcode_campaign SET used = 1, paid = 999", "ck_giftcode_campaign_paid")]
    [InlineData("UPDATE game.giftcode_code SET used = 11", "ck_giftcode_code_uses")]
    public async Task The_caps_are_constraints(string sql, string constraint)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await CampaignAsync(db, "Trần", Shared("CAPS2027", uses: 10), await RulesAsync(db, 1_000));

        var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>($"WITH x AS ({sql} RETURNING 1) SELECT 1"));

        Assert.Equal((PostgresErrorCodes.CheckViolation, constraint), (refused.SqlState, refused.ConstraintName));
    }

    /// <summary>One player takes one code once; a use is of a code of its campaign; a personal code is a person's.</summary>
    [Fact]
    public async Task A_use_is_once_of_its_campaigns_code_and_a_personal_code_is_a_persons()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var player = await world.PlayerAsync(0, Ct);
        var bot = await world.PlayerAsync(0, Ct);
        await db.ScalarAsync<int>($"WITH x AS (UPDATE identity.player SET kind = 2 WHERE id = {bot.Id}) SELECT 1");
        var first = await CampaignAsync(db, "Một", Shared("ONCE2027", uses: 10), await RulesAsync(db, 1_000));
        var second = await CampaignAsync(db, "Hai", Shared("TWO2027X", uses: 10), await RulesAsync(db, 1_000));
        var code = await CodeIdAsync(db, "ONCE2027");

        await db.ScalarAsync<int>($"WITH x AS (INSERT INTO game.giftcode_redemption (campaign_id, code_id, player_id, amount) VALUES ({first}, {code}, {player.Id}, 1000) RETURNING 1) SELECT 1");
        Assert.Equal(
            (PostgresErrorCodes.UniqueViolation, "uq_giftcode_redemption"),
            await ErrorOfAsync(db, $"INSERT INTO game.giftcode_redemption (campaign_id, code_id, player_id, amount) VALUES ({first}, {code}, {player.Id}, 1000)"));
        Assert.Equal(
            (PostgresErrorCodes.ForeignKeyViolation, "fk_giftcode_redemption_code"),
            await ErrorOfAsync(db, $"INSERT INTO game.giftcode_redemption (campaign_id, code_id, player_id, amount) VALUES ({second}, {code}, {bot.Id}, 1000)"));
        var personal = await CampaignAsync(db, "Riêng", new GiftcodeCodesInput(null, 0, 10, null, 1, [$"user{player.Id}"]), await RulesAsync(db, 1_000), GiftcodeKind.Personal);
        Assert.Equal(
            (PostgresErrorCodes.ForeignKeyViolation, "fk_giftcode_code_player"),
            await ErrorOfAsync(db, $"INSERT INTO game.giftcode_code (campaign_id, kind, code, player_id, most_uses, request_id) VALUES ({personal}, 3, 'BOTCODE27', {bot.Id}, 1, gen_random_uuid())"));
        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, "ck_giftcode_code_named"),
            await ErrorOfAsync(db, $"INSERT INTO game.giftcode_code (campaign_id, kind, code, most_uses, request_id) VALUES ({personal}, 3, 'NOBODY27', 1, gen_random_uuid())"));
    }

    /// <summary>The runtime role moves the counters and writes uses and misses — nothing else of a campaign or a code.</summary>
    [Theory]
    [InlineData("UPDATE game.giftcode_campaign SET amount_least = 1")]
    [InlineData("UPDATE game.giftcode_campaign SET budget = NULL")]
    [InlineData("UPDATE game.giftcode_campaign SET status = 1")]
    [InlineData("UPDATE game.giftcode_code SET revoked_at = now(), revoked_by = 'x'")]
    [InlineData("INSERT INTO game.giftcode_code (campaign_id, kind, code, most_uses, request_id) SELECT id, kind, 'MINE2027', 1, gen_random_uuid() FROM game.giftcode_campaign")]
    [InlineData("DELETE FROM game.giftcode_redemption")]
    [InlineData("DELETE FROM game.giftcode_code")]
    public async Task The_runtime_role_moves_only_the_counters(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await CampaignAsync(db, "Quyền", Shared("ROLE2027", uses: 10), await RulesAsync(db, 1_000));

        await using var command = db.App.CreateCommand(sql);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    /// <summary>The admin host reads no giftcode table, and the admin's reader never a secret (nor its reads return one).</summary>
    [Fact]
    public async Task The_admin_host_reads_no_table_and_no_secret()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var campaign = await CampaignAsync(db, "Bí mật", Shared("HUSH2027", uses: 10), await RulesAsync(db, 1_000));
        await using var backoffice = MoneyAdjustmentTests.Backoffice(db);

        foreach (var table in new[] { "game.giftcode_campaign", "game.giftcode_code", "game.giftcode_redemption", "game.giftcode_miss" })
        {
            await using var read = backoffice.CreateCommand($"SELECT count(*) FROM {table}");
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync(Ct))).SqlState);
        }

        await using (var connection = await db.Admin.OpenConnectionAsync(Ct))
        await using (var transaction = await connection.BeginTransactionAsync(Ct))
        {
            await using (var role = new NpgsqlCommand("SET LOCAL ROLE admin_board_reader", connection, transaction))
            {
                await role.ExecuteNonQueryAsync(Ct);
            }

            await using var secret = new NpgsqlCommand("SELECT secret FROM game.giftcode_campaign", connection, transaction);
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Assert.ThrowsAsync<PostgresException>(() => secret.ExecuteScalarAsync(Ct))).SqlState);
        }

        var admin = Admin(backoffice);
        var line = await admin.CampaignAsync(campaign, Ct);
        Assert.NotNull(line);
        Assert.Contains("\"name\": \"Bí mật\"", line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", await admin.CampaignsAsync(null, 50, Ct), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<(string SqlState, string? Constraint)> ErrorOfAsync(TestDatabase db, string sql)
    {
        var refused = await Assert.ThrowsAsync<PostgresException>(() => db.ScalarAsync<int>($"WITH x AS ({sql} RETURNING 1) SELECT 1"));
        return (refused.SqlState, refused.ConstraintName);
    }
}
