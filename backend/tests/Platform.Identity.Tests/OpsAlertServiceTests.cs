using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Identity.Tests;

/// <summary>
/// The operations bot in the worker against real PostgreSQL, a fake Bot API and a fake healthchecks.io (docs/THIET-KE-VONG-DOI-DU-LIEU.md
/// §17): it judges as the pages do (an empty database warns of no host report, no sample, no compaction, no reconciliation, no retention
/// pass), tells nobody until a chat is bound and the switch is on, then tells every open alert in one message and nothing more; a send
/// that fails keeps the alerts untold and, three rounds in a row or with a revoked token, pings healthchecks.io's /fail; the players' bot
/// is refused; a host without the key opens nothing; one worker per database judges. Nothing logged or stored carries the token, the ping
/// URL or the binding's code.
/// </summary>
public sealed class OpsAlertServiceTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_binds_a_chat_and_gets_the_pages_alerts_in_one_message_then_nothing_new()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        var code = await w.ReadyAsync(chat: 777);

        // Before the switch was on, the round judged and told nobody: the binding's confirmation is the only message.
        var bound = Assert.Single(w.Sent);
        Assert.Equal(777, bound.Chat);
        Assert.StartsWith("✅ Đã gắn chat này", bound.Text, StringComparison.Ordinal);
        Assert.Contains("Không có giờ yên lặng", bound.Text, StringComparison.Ordinal);
        Assert.Equal(("/" + OpsAlertWorld.PingUuid, "ok: 4 urgent, 4 warning"), Assert.Single(w.Pings.Pings));

        await w.RoundAsync();
        var told = w.Sent[^1];
        Assert.Equal(2, w.Sent.Count);
        Assert.Equal((777L, false), (told.Chat, told.Silent));
        var lines = told.Text.Split('\n');
        Assert.Equal("🔴 Cảnh báo vận hành · 4 khẩn · 4 chú ý", lines[0]);
        Assert.Contains("🔴 KHẨN [Bảo trì] Chưa có báo cáo máy nào: maintenance.sh chưa chạy đêm nào (cron chưa cài?).", lines);
        Assert.Contains("🔴 KHẨN [Máy chủ] Chưa có số đo nào của máy: lịch chạy host-sample.py chưa cài, hoặc worker chưa nhặt được.", lines);
        Assert.Contains("🔴 KHẨN [Bảo trì] Nén sổ cái (P7b) chưa chạy lần nào.", lines);
        Assert.Contains("🟡 CHÚ Ý [Bảo trì] Không có lượt dọn \"Chat Tài Xỉu\" thật nào trong 26 giờ qua (lịch 05:15).", lines);
        Assert.EndsWith(" giờ VN", lines[^1], StringComparison.Ordinal);

        Assert.Equal(8L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM report.ops_alert WHERE announced_level IS NOT NULL"));
        Assert.Equal("1:t:8 3:t:0", await w.Db.ScalarAsync<string>(
            "SELECT string_agg(purpose || ':' || left(loud::text, 1) || ':' || cardinality(keys), ' ' ORDER BY purpose) FROM report.ops_alert_message"));
        var bot = await w.Bots.ReadAsync(Ct);
        Assert.Null(bot.SendFailingSince);

        // The next rounds: nothing new to say, the heartbeat goes on.
        await w.RoundAsync();
        await w.RoundAsync();
        Assert.Equal(2, w.Sent.Count);
        Assert.Equal(4, w.Pings.Pings.Count);
        Assert.All(w.Pings.Pings, p => Assert.Equal("/" + OpsAlertWorld.PingUuid, p.Path));

        await NothingCarriesTheSecretsAsync(w, code);
    }

    [Fact]
    public async Task A_failing_send_keeps_the_alerts_untold_and_turns_the_heartbeat_into_fail()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        await w.ReadyAsync();
        w.Fake.Fail("sendMessage", 500, "Internal Server Error");

        await w.RoundAsync();
        await w.RoundAsync();
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM report.ops_alert WHERE announced_level IS NOT NULL"));
        Assert.EndsWith("ok: 4 urgent, 4 warning", w.Pings.Pings[^1].Body, StringComparison.Ordinal);
        var failing = await w.Bots.ReadAsync(Ct);
        Assert.NotNull(failing.SendFailingSince);
        Assert.Equal("server-error", await w.Db.ScalarAsync<string>("SELECT send_error FROM report.ops_bot"));

        await w.RoundAsync(); // the third in a row
        Assert.Equal(("/" + OpsAlertWorld.PingUuid + "/fail", "fail: telegram server-error"), w.Pings.Pings[^1]);

        // Delivered again: every alert told in one message, the heartbeat "alive", the failure forgotten.
        w.Fake.Heal("sendMessage");
        await w.RoundAsync();
        Assert.StartsWith("🔴 Cảnh báo vận hành · 4 khẩn · 4 chú ý", w.Sent[^1].Text, StringComparison.Ordinal);
        Assert.Equal(("/" + OpsAlertWorld.PingUuid, "ok: 4 urgent, 4 warning"), w.Pings.Pings[^1]);
        Assert.Null((await w.Bots.ReadAsync(Ct)).SendFailingSince);

        // A revoked token: found on the first send that fails, told as such, and the heartbeat fails at once.
        await using (var forget = w.Db.Admin.CreateCommand("DELETE FROM report.ops_alert WHERE key LIKE 'server/%'"))
        {
            await forget.ExecuteNonQueryAsync(Ct); // a new alert to tell
        }

        w.Fake.Fail("sendMessage", 401, "Unauthorized");
        await w.RoundAsync();
        await w.RoundAsync();
        Assert.Equal(OpsAlertService.UnauthorizedError, (await w.Bots.ReadAsync(Ct)).CheckError);
        Assert.Equal(("/" + OpsAlertWorld.PingUuid + "/fail", "fail: unauthorized"), w.Pings.Pings[^1]);
        Assert.Equal("unauthorized", (await w.Admin.ReadAsync(Ct)).Bot.Status);

        await NothingCarriesTheSecretsAsync(w, code: null);
    }

    /// <summary>
    /// A round that cannot judge (here the pages' reads refused) tells nothing and pings nothing: healthchecks.io's silence is the alarm
    /// (mutation: ping whatever the round did, and it turns red). Readable again, the next round tells and pings "alive".
    /// </summary>
    [Fact]
    public async Task A_round_that_cannot_judge_pings_nothing_so_the_silence_is_the_alarm()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        await w.ReadyAsync();
        var (pings, sent) = (w.Pings.Pings.Count, w.Sent.Count);

        await using (var revoke = w.Db.Admin.CreateCommand("REVOKE SELECT ON report.host_sample FROM platform_app"))
        {
            await revoke.ExecuteNonQueryAsync(Ct);
        }

        await Assert.ThrowsAnyAsync<NpgsqlException>(w.RoundAsync);
        Assert.Equal((pings, sent), (w.Pings.Pings.Count, w.Sent.Count));
        Assert.Equal(0L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM report.ops_alert WHERE announced_level IS NOT NULL"));

        await using (var grant = w.Db.Admin.CreateCommand("GRANT SELECT ON report.host_sample TO platform_app"))
        {
            await grant.ExecuteNonQueryAsync(Ct);
        }

        await w.RoundAsync();
        Assert.Equal(pings + 1, w.Pings.Pings.Count);
        Assert.Equal(("/" + OpsAlertWorld.PingUuid, "ok: 4 urgent, 4 warning"), w.Pings.Pings[^1]);
        Assert.StartsWith("🔴 Cảnh báo vận hành · 4 khẩn · 4 chú ý", w.Sent[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_players_bot_is_refused_by_the_page_by_its_id_and_by_the_worker_by_getMe()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        const string playerToken = "123456789:AAEplayerplayerplayerplayerplayer-_xy";
        await using (var set = w.Backoffice.CreateCommand("SELECT identity.admin_set_telegram_bot_token($1, $2)"))
        {
            set.Parameters.Add(new NpgsqlParameter { Value = w.Actor });
            set.Parameters.Add(new NpgsqlParameter { Value = new TelegramTokenSealer(OpsAlertWorld.Options(OpsAlertWorld.Key)).Seal(playerToken) });
            await set.ExecuteScalarAsync(Ct);
        }

        await new TelegramBotStore(w.Db.App, TimeProvider.System).RecordCheckAsync(1, OpsAlertWorld.BotId, "player_test_bot", null, Ct);

        // The same bot id before the colon: refused by the page, nothing written.
        Assert.Equal(OpsAlertAdminOutcome.PlayerBot, await w.Admin.SetTokenAsync(OpsAlertWorld.Token, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(0, (await w.Bots.ReadAsync(Ct)).Version);

        // Another token of the same bot as getMe says (the fake answers it with the players' bot's id): refused by the worker.
        const string sameBot = "555000555:AAEsamebotsamebotsamebotsamebotsame-x";
        w.Fake.Bot(sameBot, OpsAlertWorld.BotId, "player_test_bot");
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetTokenAsync(sameBot, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(TimeSpan.Zero, await w.Service.TurnAsync(Ct));
        var state = await w.Bots.ReadAsync(Ct);
        Assert.Equal((OpsAlertService.PlayerBotError, false), (state.CheckError, state.IsChecked));
        Assert.Equal("player-bot", (await w.Admin.ReadAsync(Ct)).Bot.Status);
        Assert.Equal((OpsAlertAdminOutcome.NotChecked, (OpsBindStarted?)null), await w.Admin.StartBindAsync(w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.DoesNotContain(w.Fake.Calls, c => c.Method is "getUpdates" or "sendMessage");
    }

    [Fact]
    public async Task A_host_without_the_key_opens_nothing_sends_nothing_and_pings_nothing()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture, workerHasKey: false);
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetTokenAsync(OpsAlertWorld.Token, w.Actor, OpsAlertWorld.Ip, Ct));
        Assert.Equal(OpsAlertAdminOutcome.Done, await w.Admin.SetPingAsync(OpsAlertWorld.PingUrl, w.Actor, OpsAlertWorld.Ip, Ct));

        Assert.Equal(TimeSpan.Zero, await w.Service.TurnAsync(Ct));
        Assert.Equal(OpsAlertService.KeyError, (await w.Bots.ReadAsync(Ct)).CheckError);
        await w.Service.TurnAsync(Ct);
        await w.RoundAsync();

        Assert.Empty(w.Fake.Calls);
        Assert.Empty(w.Pings.Pings);
        Assert.Equal(OpsAlertService.KeyError, await w.Db.ScalarAsync<string>("SELECT ping_error FROM report.ops_bot"));
        Assert.Equal("key", (await w.Admin.ReadAsync(Ct)).Bot.Status);
        Assert.Equal(8L, await w.Db.ScalarAsync<long>("SELECT count(*) FROM report.ops_alert WHERE announced_level IS NULL")); // judged, untold
    }

    [Fact]
    public async Task One_worker_per_database_judges_a_second_waits_for_the_lock()
    {
        await using var w = await OpsAlertWorld.CreateAsync(fixture);
        await w.Service.TurnAsync(Ct);

        var p = w.Provider;
        await using var lockSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(w.Db.AppConnectionString) { Pooling = false }.ConnectionString);
        var second = new OpsAlertService(
            p.GetRequiredService<OpsBotStore>(), p.GetRequiredService<OpsAlertStore>(), p.GetRequiredService<OpsSecrets>(),
            p.GetRequiredService<TelegramBotApi>(), p.GetRequiredService<OpsHeartbeat>(), new MaintenanceAdmin(w.Db.App), new ServerAdmin(w.Db.App),
            p.GetRequiredService<BusinessCalendar>(), lockSource, p.GetRequiredService<TelegramOptions>(), OpsAlertWorld.Fast, w.Clock,
            NullLogger<OpsAlertService>.Instance);
        Assert.Equal(OpsAlertWorld.Fast.LockRetry, await second.TurnAsync(Ct));

        await w.Service.ReleaseLockAsync();
        Assert.NotEqual(OpsAlertWorld.Fast.LockRetry, await second.TurnAsync(Ct));
        await second.ReleaseLockAsync();
    }

    [Fact]
    public void Only_a_private_start_with_a_code_from_a_person_is_a_binding()
    {
        static TelegramUpdate Update(string text, string chat = "private", bool bot = false) => new(
            1, new TelegramMessage(1, new TelegramUser(42, bot), new TelegramChat(42, chat), text, null));

        Assert.Equal<(long, string)?>((42L, "abc_DEF-123"), OpsAlertService.BindingOf(Update("/start abc_DEF-123")));
        Assert.Null(OpsAlertService.BindingOf(Update("/start")));
        Assert.Null(OpsAlertService.BindingOf(Update("/start abc def")));
        Assert.Null(OpsAlertService.BindingOf(Update("/start abc\n")));
        Assert.Null(OpsAlertService.BindingOf(Update("/start abc", chat: "group")));
        Assert.Null(OpsAlertService.BindingOf(Update("/start abc", bot: true)));
        Assert.Null(OpsAlertService.BindingOf(Update("/start " + new string('a', 65))));
    }

    // The token, its secret part, the ping URL's key and the binding's code: in no log line of any category, in no stored row.
    private static async Task NothingCarriesTheSecretsAsync(OpsAlertWorld w, string? code)
    {
        var secrets = new List<string> { OpsAlertWorld.Token, OpsAlertWorld.Secret, OpsAlertWorld.PingUuid, "hc-ping.com" };
        if (code is not null)
        {
            secrets.Add(code);
        }

        Assert.NotEmpty(w.Logs.Messages); // the lines were captured: a capture that saw nothing would pass the rest
        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(w.Logs.Messages, line => line.Contains(secret, StringComparison.Ordinal));
            Assert.Equal(0L, await w.Db.ScalarAsync<long>(
                $"""
                SELECT (SELECT count(*) FROM report.ops_bot
                         WHERE position(convert_to('{secret}', 'UTF8') IN coalesce(token_sealed, ''::bytea)) > 0
                            OR position(convert_to('{secret}', 'UTF8') IN coalesce(ping_sealed, ''::bytea)) > 0)
                     + (SELECT count(*) FROM report.ops_alert_message WHERE body LIKE '%{secret}%')
                     + (SELECT count(*) FROM audit.event WHERE detail::text LIKE '%{secret}%')
                """));
        }
    }
}
