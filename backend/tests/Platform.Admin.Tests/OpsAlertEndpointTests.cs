using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Platform.Infrastructure.Identity;
using Platform.Infrastructure.Maintenance;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// Hệ thống › Cảnh báo vận hành over HTTP, through the real admin host and database (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556): a read
/// needs a session; a write a superadmin and the CSRF token; every route answers its refusals by name; a token or a ping URL sent is never
/// in an answer; the page shows "checking" until the worker's getMe, then a binding's link to open on the phone.
/// </summary>
public sealed class OpsAlertEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/ops-alerts";
    private const string Token = "123456789:AAEopsbotopsbotopsbotopsbotopsbot-_x";
    private const string PingUrl = "https://hc-ping.com/0f3b9c2e-1a4d-4e5f-9a8b-7c6d5e4f3a2b";

    private static readonly string Key = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_needs_a_session_and_a_write_a_superadmin_with_the_csrf_token()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using (var anonymous = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        using (var answer = await anonymous.GetAsync(Page, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        }

        using var client = await admin.SignedInAsync(Ct);
        using (var noCsrf = await client.PostAsJsonAsync(Page + "/quiet", new { from = 22, until = 6 }, Ct))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "csrf"), (noCsrf.StatusCode, await ErrorOf(noCsrf)));
        }

        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        using (var forbidden = await PostAsync(viewer, admin.Csrf, "/quiet", new { from = 22, until = 6 }))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "forbidden"), (forbidden.StatusCode, await ErrorOf(forbidden)));
        }

        using var view = await ReadAsync(viewer);
        Assert.Equal(23, view.RootElement.GetProperty("bot").GetProperty("quietFrom").GetInt32());
    }

    [Fact]
    public async Task Every_route_answers_its_refusals_by_name_and_a_host_without_the_key_seals_nothing()
    {
        await using var admin = new AdminOverDatabase(await fixture.CreateDatabaseAsync(), new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);
        // Every route but the test message changes a setting: a dangerous write (B6), so the session steps up first.
        await admin.StepUpAsync(client, Ct);
        var csrf = admin.Csrf;

        await AnswersAsync(client, csrf, "/token", new { token = "not a token" }, HttpStatusCode.BadRequest, "not_a_token");
        await AnswersAsync(client, csrf, "/token", new { token = Token }, HttpStatusCode.Conflict, "no_key");
        await AnswersAsync(client, csrf, "/ping", new { url = "https://evil.test/x" }, HttpStatusCode.BadRequest, "not_a_ping_url");
        await AnswersAsync(client, csrf, "/ping", new { url = PingUrl }, HttpStatusCode.Conflict, "no_key");
        await AnswersAsync(client, csrf, "/ping", new { url = "" }, HttpStatusCode.NoContent, null);
        await AnswersAsync(client, csrf, "/enabled", new { enabled = true }, HttpStatusCode.Conflict, "no_token");
        await AnswersAsync(client, csrf, "/enabled", new { }, HttpStatusCode.BadRequest, "bad_request");
        await AnswersAsync(client, csrf, "/bind", new { }, HttpStatusCode.Conflict, "no_token");
        await AnswersAsync(client, csrf, "/test", new { }, HttpStatusCode.Conflict, "no_token");
        await AnswersAsync(client, csrf, "/unbind", new { }, HttpStatusCode.NoContent, null);
        await AnswersAsync(client, csrf, "/quiet", new { from = 24, until = 7 }, HttpStatusCode.BadRequest, "bad_hours");
        await AnswersAsync(client, csrf, "/quiet", new { from = 22 }, HttpStatusCode.BadRequest, "bad_request");
        await AnswersAsync(client, csrf, "/quiet", new { from = 22, until = 6 }, HttpStatusCode.NoContent, null);

        using var view = await ReadAsync(client);
        var bot = view.RootElement.GetProperty("bot");
        Assert.Equal(("no-token", false, 22, 6), (bot.GetProperty("status").GetString(), bot.GetProperty("hostHasKey").GetBoolean(),
            bot.GetProperty("quietFrom").GetInt32(), bot.GetProperty("quietUntil").GetInt32()));
        Assert.Equal(OpsAlertPolicy.MostMessagesPerHour, view.RootElement.GetProperty("rules").GetProperty("mostMessagesPerHour").GetInt32());
    }

    [Fact]
    public async Task A_token_is_checked_by_the_worker_then_a_binding_gives_the_link_and_no_answer_repeats_a_secret()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow),
            new Dictionary<string, string?> { [TelegramOptions.BotKeyConfigKey] = Key });
        using var client = await admin.SignedInAsync(Ct);
        await admin.StepUpAsync(client, Ct);
        var answers = new List<string>();

        using (var set = await PostAsync(client, admin.Csrf, "/token", new { token = " " + Token + "\n" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
            answers.Add(await set.Content.ReadAsStringAsync(Ct));
        }

        using (var ping = await PostAsync(client, admin.Csrf, "/ping", new { url = PingUrl }))
        {
            Assert.Equal(HttpStatusCode.NoContent, ping.StatusCode);
        }

        using (var checking = await ReadAsync(client))
        {
            Assert.Equal("checking", checking.RootElement.GetProperty("bot").GetProperty("status").GetString());
            Assert.True(checking.RootElement.GetProperty("bot").GetProperty("hasPing").GetBoolean());
            answers.Add(checking.RootElement.GetRawText());
        }

        await AnswersAsync(client, admin.Csrf, "/bind", new { }, HttpStatusCode.Conflict, "not_checked");

        // The worker's getMe, as the worker writes it.
        Assert.True(await new OpsBotStore(db.App).RecordCheckAsync(1, 123456789, "ops_test_bot", null, Ct));
        using (var bind = await PostAsync(client, admin.Csrf, "/bind", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, bind.StatusCode);
            using var started = JsonDocument.Parse(await bind.Content.ReadAsStringAsync(Ct));
            Assert.Matches("^https://t\\.me/ops_test_bot\\?start=[A-Za-z0-9_-]{32}$", started.RootElement.GetProperty("link").GetString());
            Assert.True(started.RootElement.GetProperty("expiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(14));
        }

        await AnswersAsync(client, admin.Csrf, "/enabled", new { enabled = true }, HttpStatusCode.Conflict, "no_chat");
        using (var ready = await ReadAsync(client))
        {
            var bot = ready.RootElement.GetProperty("bot");
            Assert.Equal(("no-chat", "ops_test_bot", true), (bot.GetProperty("status").GetString(), bot.GetProperty("username").GetString(),
                bot.GetProperty("hostHasKey").GetBoolean()));
            Assert.Equal(JsonValueKind.Array, ready.RootElement.GetProperty("alerts").ValueKind);
            answers.Add(ready.RootElement.GetRawText());
        }

        Assert.All(answers, answer =>
        {
            Assert.DoesNotContain("AAEopsbot", answer, StringComparison.Ordinal);
            Assert.DoesNotContain("0f3b9c2e", answer, StringComparison.Ordinal);
        });
    }

    private static async Task AnswersAsync(HttpClient client, string? csrf, string route, object body, HttpStatusCode status, string? error)
    {
        using var answer = await PostAsync(client, csrf, route, body);
        Assert.Equal(status, answer.StatusCode);
        if (error is not null)
        {
            Assert.Equal(error, await ErrorOf(answer));
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? csrf, string route, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Page + route) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage answer)
    {
        using var body = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
        return body.RootElement.GetProperty("error").GetString();
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client)
    {
        using var answer = await client.GetAsync(Page, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
    }
}
