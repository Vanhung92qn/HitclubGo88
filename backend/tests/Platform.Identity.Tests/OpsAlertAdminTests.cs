using System.Security.Cryptography;
using System.Text;
using Npgsql;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The page "Cảnh báo vận hành" against real PostgreSQL, through the admin host's role (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556): a
/// token and a ping URL are checked and sealed before any SQL; the switch is on only with a token and a chat, and a new token or an unbind
/// turns it off; a binding keeps only its code's SHA-256; each change is audited without its secret; the roles are what V556 says — the
/// definer role has no member and is a member of nothing, the runtime role cannot touch the token, the switch, the ping URL or the quiet
/// hours, and the admin host cannot write the table but through the functions.
/// </summary>
public sealed class OpsAlertAdminTests(PostgresFixture fixture)
{
    private const string NewToken = "555666777:AAEnewtokennewtokennewtokennewtoken_";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_switch_is_on_only_with_a_token_and_a_chat_and_a_new_token_or_an_unbind_turns_it_off()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        var empty = (await w.Admin.ReadAsync(Ct)).Bot;
        Assert.Equal(("no-token", false, true, 23, 7), (empty.Status, empty.Enabled, empty.HostHasKey, empty.QuietFrom, empty.QuietUntil));
        Assert.Equal(OpsAlertAdminOutcome.NoToken, await w.Admin.SetEnabledAsync(true, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.NoToken, await w.Admin.AskTestAsync(w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.NoToken, (await w.Admin.StartBindAsync(w.Actor, OpsAlertWorld.Ip, Ct)).Outcome);
        Assert.Equal(OpsAlertAdminOutcome.NotAToken, await w.Admin.SetTokenAsync("not a token", w.Actor, OpsAlertWorld.Ip, Ct));

        // Pasted with spaces: trimmed and sealed; "checking" until the worker's getMe; no bot name to link to before that.
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetTokenAsync("  " + OpsAlertWorld.Token + "\r\n", w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal("checking", (await w.Admin.ReadAsync(Ct)).Bot.Status);
        Assert.Equal(OpsAlertWorld.Token, w.Secrets.OpenToken((await w.Bots.ReadAsync(Ct)).SealedToken!));
        Assert.Equal(OpsAlertAdminOutcome.NotChecked, (await w.Admin.StartBindAsync(w.Actor, OpsAlertWorld.Ip, Ct)).Outcome);
        Assert.Equal(OpsAlertAdminOutcome.NoChat, await w.Admin.SetEnabledAsync(true, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.NoChat, await w.Admin.AskTestAsync(w.Actor, OpsAlertWorld.Ip, Ct));

        // Checked: a binding whose link carries a code the database keeps only as its SHA-256, live 15 minutes.
        Assert.True(await w.Bots.RecordCheckAsync(1, OpsAlertWorld.BotId, OpsAlertWorld.Username, null, Ct));
        Assert.Equal(("no-chat", OpsAlertWorld.Username), ((await w.Admin.ReadAsync(Ct)).Bot.Status, (await w.Admin.ReadAsync(Ct)).Bot.Username));
        var (outcome, started) = await w.Admin.StartBindAsync(w.Actor, OpsAlertWorld.Ip, Ct);
        Assert.Equal(OpsAlertAdminOutcome.Done, outcome);
        Assert.StartsWith($"https://t.me/{OpsAlertWorld.Username}?start=", started!.Link, StringComparison.Ordinal);
        var code = OpsAlertWorld.CodeOf(started);
        Assert.Matches("^[A-Za-z0-9_-]{32}$", code);
        Assert.True(await w.Db.ScalarAsync<bool>(
            $"SELECT bind_hash = sha256(convert_to('{code}', 'UTF8')) AND bind_expires_at BETWEEN now() + interval '14 minutes' AND now() + interval '16 minutes' FROM report.ops_bot"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>($"SELECT count(*) FROM report.ops_bot WHERE position(convert_to('{code}', 'UTF8') IN bind_hash) > 0"));
        Assert.NotNull((await w.Admin.ReadAsync(Ct)).Bot.BindExpiresAt);

        // The worker binds; on, a test asked; a new token: off, the chat forgotten, "checking" again.
        Assert.True(await w.Bots.BindAsync(1, SHA256.HashData(Encoding.UTF8.GetBytes(code)), 777, Ct));
        Assert.False(await w.Bots.BindAsync(1, SHA256.HashData(Encoding.UTF8.GetBytes(code)), 778, Ct)); // a code binds once
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetEnabledAsync(true, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.AskTestAsync(w.Actor, OpsAlertWorld.Ip, Ct));
        var on = (await w.Admin.ReadAsync(Ct)).Bot;
        Assert.Equal(("ok", true, true), (on.Status, on.ChatBound, on.TestAskedAt is not null));
        Assert.True((await w.Bots.ReadAsync(Ct)).TestDue);

        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetTokenAsync(NewToken, w.Actor, OpsAlertWorld.Ip, Ct));
        var renewed = (await w.Admin.ReadAsync(Ct)).Bot;
        Assert.Equal(("checking", false, false, 2), (renewed.Status, renewed.Enabled, renewed.ChatBound, renewed.Version));
        Assert.False(await w.Bots.BindAsync(1, SHA256.HashData(Encoding.UTF8.GetBytes(code)), 777, Ct)); // the old version binds nothing

        // An unbind turns the switch off too.
        await w.Bots.RecordCheckAsync(2, 555666777, "new_ops_bot", null, Ct);
        var (_, again) = await w.Admin.StartBindAsync(w.Actor, OpsAlertWorld.Ip, Ct);
        Assert.True(await w.Bots.BindAsync(2, SHA256.HashData(Encoding.UTF8.GetBytes(OpsAlertWorld.CodeOf(again!))), 779, Ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetEnabledAsync(true, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.UnbindAsync(w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(("no-chat", false), ((await w.Admin.ReadAsync(Ct)).Bot.Status, (await w.Admin.ReadAsync(Ct)).Bot.Enabled));

        // Audited, each without its secret: versions, switches, a binding's end, a test.
        Assert.Equal(
            ["ops.bot.token", "ops.bot.bind", "ops.bot.switch", "ops.test", "ops.bot.token", "ops.bot.bind", "ops.bot.switch", "ops.bot.unbind"],
            await AuditAsync(w));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM audit.event WHERE detail::text LIKE '%{OpsAlertWorld.Secret}%' OR detail::text LIKE '%{code}%' OR detail::text LIKE '%123456789:%'"));
    }

    [Fact]
    public async Task Only_a_healthchecks_ping_url_is_taken_sealed_and_an_empty_one_takes_it_away()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        foreach (var bad in new[]
                 {
                     "http://hc-ping.com/" + OpsAlertWorld.PingUuid,
                     "https://hc-ping.com.evil.test/" + OpsAlertWorld.PingUuid,
                     "https://evil.test/" + OpsAlertWorld.PingUuid,
                     OpsAlertWorld.PingUrl + "/fail",
                     OpsAlertWorld.PingUrl + "?x=1",
                     "https://hc-ping.com/not-a-uuid",
                     "https://hc-ping.com/" + OpsAlertWorld.PingUuid + "\nhttps://evil.test/",
                 })
        {
            Assert.Equal(OpsAlertAdminOutcome.NotAPingUrl, await w.Admin.SetPingAsync(bad, w.Actor, OpsAlertWorld.Ip, Ct));
        }

        Assert.False((await w.Admin.ReadAsync(Ct)).Bot.HasPing);
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetPingAsync(" " + OpsAlertWorld.PingUrl + "\n", w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertWorld.PingUrl, w.Secrets.OpenPing((await w.Bots.ReadAsync(Ct)).SealedPing!));
        Assert.Null(w.Secrets.OpenToken((await w.Bots.ReadAsync(Ct)).SealedPing!)); // a purpose of its own
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetPingAsync("https://hc-ping.com/AbCdEfGhIjKlMnOpQrStUv/platform-worker", w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.True((await w.Admin.ReadAsync(Ct)).Bot.HasPing);
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetPingAsync("", w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.False((await w.Admin.ReadAsync(Ct)).Bot.HasPing);

        var keyless = new OpsAlertAdmin(w.Backoffice, new OpsSecrets(OpsAlertWorld.Options(null)));
        Assert.Equal(OpsAlertAdminOutcome.NoKey, await keyless.SetPingAsync(OpsAlertWorld.PingUrl, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.NoKey, await keyless.SetTokenAsync(OpsAlertWorld.Token, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.False((await keyless.ReadAsync(Ct)).Bot.HostHasKey);

        Assert.Equal(OpsAlertAdminOutcome.BadHours, await w.Admin.SetQuietHoursAsync(24, 7, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.BadHours, await w.Admin.SetQuietHoursAsync(22, -1, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetQuietHoursAsync(22, 6, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal((22, 6), ((await w.Admin.ReadAsync(Ct)).Bot.QuietFrom, (await w.Admin.ReadAsync(Ct)).Bot.QuietUntil));

        Assert.Equal(["ops.ping.set {\"set\": true}", "ops.ping.set {\"set\": true}", "ops.ping.set {\"set\": false}", "ops.quiet {\"from\": 22, \"until\": 6}"],
            await AuditAsync(w, withDetail: true));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>($"SELECT count(*) FROM audit.event WHERE detail::text LIKE '%{OpsAlertWorld.PingUuid}%'"));
    }

    [Fact]
    public async Task The_roles_are_what_V556_says()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            "SELECT count(*) FROM pg_auth_members AS m WHERE m.member = 'ops_alert_admin'::regrole OR m.roleid = 'ops_alert_admin'::regrole"));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_roles WHERE rolname = 'ops_alert_admin'
               AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls OR rolinherit)
            """));
        Assert.Equal(8L, await w.Db.ScalarAsync<long>(
            """
            SELECT count(*) FROM pg_proc AS p
             WHERE p.pronamespace = 'report'::regnamespace AND p.proname LIKE 'admin\_%ops%' AND p.prosecdef
               AND p.proowner = 'ops_alert_admin'::regrole AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
               AND has_function_privilege('backoffice_app', p.oid, 'EXECUTE')
               AND NOT has_function_privilege('platform_app', p.oid, 'EXECUTE')
               AND NOT EXISTS (SELECT 1 FROM aclexplode(p.proacl) AS a WHERE a.grantee = 0)
            """));

        // The runtime role writes what it learns and does — never the token, the version, the switch, the ping URL or the quiet hours.
        foreach (var sql in new[]
                 {
                     "UPDATE report.ops_bot SET token_sealed = NULL",
                     "UPDATE report.ops_bot SET version = version + 1",
                     "UPDATE report.ops_bot SET enabled = false",
                     "UPDATE report.ops_bot SET ping_sealed = NULL",
                     "UPDATE report.ops_bot SET quiet_from = 0",
                     "UPDATE report.ops_bot SET test_asked_at = now()",
                     "SELECT report.admin_set_ops_bot_enabled(1, false)",
                     "UPDATE report.ops_alert_message SET body = 'x'",
                 })
        {
            await using var command = w.Db.App.CreateCommand(sql);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        // The admin host reads the alerts and the messages, and writes the bot only through the functions.
        foreach (var sql in new[]
                 {
                     "UPDATE report.ops_bot SET enabled = false",
                     "SELECT count(*) FROM report.ops_bot",
                     "INSERT INTO report.ops_alert_message (purpose, loud, keys, body) VALUES (2, true, '{}', 'x')",
                     "DELETE FROM report.ops_alert",
                 })
        {
            await using var command = w.Backoffice.CreateCommand(sql);
            Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await using (var reads = w.Backoffice.CreateCommand("SELECT (SELECT count(*) FROM report.ops_alert) + (SELECT count(*) FROM report.ops_alert_message)"))
        {
            Assert.Equal(0L, await reads.ExecuteScalarAsync(Ct));
        }

        // The switch cannot be on without a chat, whoever writes it.
        await using var on = w.Db.Admin.CreateCommand("UPDATE report.ops_bot SET token_sealed = decode(repeat('00', 80), 'hex'), enabled = true");
        Assert.Equal("ck_ops_bot_enabled", (await Assert.ThrowsAsync<PostgresException>(() => on.ExecuteNonQueryAsync(Ct))).ConstraintName);
    }

    [Fact]
    public void Each_sealed_secret_opens_only_for_its_purpose_and_the_players_token_seals_as_before()
    {
        var key = Convert.FromHexString(OpsAlertWorld.Key);
        var options = OpsAlertWorld.Options(OpsAlertWorld.Key);
        var ops = new OpsSecrets(options);
        var players = new TelegramTokenSealer(options);

        // The players' sealer is the shared one under its own purpose: what it sealed before opens the same way.
        var playerSealed = players.Seal(OpsAlertWorld.Token);
        Assert.Equal(OpsAlertWorld.Token, SealedSecrets.Open(key, "platform/telegram-bot-token/v1"u8.ToArray(), playerSealed));
        Assert.Equal(12 + Encoding.UTF8.GetByteCount(OpsAlertWorld.Token) + 16, playerSealed.Length);

        Assert.Null(ops.OpenToken(playerSealed));
        Assert.Null(ops.OpenPing(ops.SealToken(OpsAlertWorld.Token)));
        Assert.Null(players.Open(ops.SealToken(OpsAlertWorld.Token)));
        Assert.Equal(OpsAlertWorld.PingUrl, ops.OpenPing(ops.SealPing(OpsAlertWorld.PingUrl)));
        Assert.Null(new OpsSecrets(OpsAlertWorld.Options(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)))).OpenPing(ops.SealPing(OpsAlertWorld.PingUrl)));
        Assert.NotEqual(ops.SealToken(OpsAlertWorld.Token), ops.SealToken(OpsAlertWorld.Token)); // a fresh nonce each time
    }

    private static async Task<List<string>> AuditAsync(OpsAlertWorld w, bool withDetail = false)
    {
        await using var command = w.Db.Admin.CreateCommand(
            (withDetail ? "SELECT action || ' ' || detail::text" : "SELECT action")
            + " FROM audit.event WHERE action LIKE 'ops.%' AND target = 'ops_bot' AND actor_user_id = $1 ORDER BY id");
        command.Parameters.Add(new NpgsqlParameter { Value = w.Actor });
        var lines = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }
}
