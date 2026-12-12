using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The page "Tác vụ nền" (B7, V560, docs/THIET-KE-VONG-DOI-DU-LIEU.md §20) through the real admin host and database, signed in with a real
/// TOTP code: any admin reads it; a superadmin orders, with the CSRF header — a dry run or a resume at once, a run now or a pause after a
/// fresh code (B6), the same request id unchanged; sent again, the first answer; another order under its id, 409. Every refusal by its name,
/// before anything is written; every order audited once, by the admin of the session.
/// </summary>
public sealed class BackgroundTaskEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/background-tasks";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_dry_run_and_a_resume_pass_at_once_and_a_run_or_a_pause_waits_for_a_fresh_code()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        using var client = await admin.SignedInAsync(Ct);

        using (var view = await ReadAsync(client))
        {
            var tasks = view.RootElement.GetProperty("tasks");
            Assert.Equal(["compaction", "retention"], tasks.EnumerateArray().Select(t => t.GetProperty("task").GetString()));
            Assert.All(tasks.EnumerateArray(), t => Assert.Equal(JsonValueKind.Null, t.GetProperty("pausedAt").ValueKind));
            Assert.Empty(view.RootElement.GetProperty("orders").EnumerateArray());
            Assert.Equal(10, view.RootElement.GetProperty("limits").GetProperty("waitLimitMinutes").GetDouble());
        }

        var dry = Guid.NewGuid();
        using (var ordered = await OrderAsync(client, admin.Csrf, "retention/dry-run", new { requestId = dry, note = "thử" }))
        {
            Assert.Equal(HttpStatusCode.OK, ordered.StatusCode);
            using var body = JsonDocument.Parse(await ordered.Content.ReadAsStringAsync(Ct));
            Assert.False(body.RootElement.GetProperty("replayed").GetBoolean());
            var order = body.RootElement.GetProperty("order");
            Assert.Equal(("retention", "dry-run", "waiting", "labadmin", "thử"),
                (order.GetProperty("task").GetString(), order.GetProperty("action").GetString(), order.GetProperty("status").GetString(),
                    order.GetProperty("orderedBy").GetString(), order.GetProperty("note").GetString()));
        }

        using (var again = await OrderAsync(client, admin.Csrf, "retention/dry-run", new { requestId = dry, note = "thử" }))
        {
            using var body = JsonDocument.Parse(await again.Content.ReadAsStringAsync(Ct));
            Assert.Equal((HttpStatusCode.OK, true), (again.StatusCode, body.RootElement.GetProperty("replayed").GetBoolean()));
        }

        // A run now and a pause: a code first, nothing written meanwhile. A resume (nothing paused: unchanged) asks none.
        var run = Guid.NewGuid();
        var pause = Guid.NewGuid();
        await AnswersAsync(client, admin.Csrf, "compaction/run", new { requestId = run }, HttpStatusCode.Forbidden, "step_up_required");
        await AnswersAsync(client, admin.Csrf, "compaction/pause", new { requestId = pause, note = "soát" }, HttpStatusCode.Forbidden, "step_up_required");
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.background_order"));
        Assert.False(await db.ScalarAsync<bool>("SELECT bool_or(paused_at IS NOT NULL) FROM report.background_task"));
        Assert.Equal("unchanged", await StatusOfAsync(client, admin.Csrf, "compaction/resume", new { requestId = Guid.NewGuid() }));

        await admin.StepUpAsync(client, Ct);
        Assert.Equal("waiting", await StatusOfAsync(client, admin.Csrf, "compaction/run", new { requestId = run }));
        Assert.Equal("done", await StatusOfAsync(client, admin.Csrf, "compaction/pause", new { requestId = pause, note = "soát" }));
        using (var view = await ReadAsync(client))
        {
            var compaction = view.RootElement.GetProperty("tasks")[0];
            Assert.Equal(("labadmin", "soát"), (compaction.GetProperty("pausedBy").GetString(), compaction.GetProperty("pauseNote").GetString()));
            Assert.Equal(4, view.RootElement.GetProperty("orders").GetArrayLength());
        }

        // Every order audited once, by the admin of the session; the replay and the refusals wrote none.
        Assert.Equal(
            "dry-run waiting,resume unchanged,run waiting,pause done",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg((e.detail::jsonb ->> 'action') || ' ' || (e.detail::jsonb ->> 'status'), ',' ORDER BY e.id)
                  FROM audit.event AS e
                  JOIN backoffice.admin_user AS a ON a.id = e.actor_user_id
                 WHERE e.action = 'background.order' AND a.username = 'labadmin'
                """));
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'background.order'"));
    }

    [Fact]
    public async Task Every_refusal_is_answered_by_its_name_before_anything_is_written()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using (var anonymous = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        {
            using var read = await anonymous.GetAsync(Page, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, read.StatusCode);
            await AnswersAsync(anonymous, null, "retention/dry-run", new { requestId = Guid.NewGuid() }, HttpStatusCode.Unauthorized, "unauthenticated");
        }

        using var client = await admin.SignedInAsync(Ct);
        var csrf = admin.Csrf;
        await admin.StepUpAsync(client, Ct);
        await AnswersAsync(client, null, "retention/dry-run", new { requestId = Guid.NewGuid() }, HttpStatusCode.Forbidden, "csrf");
        await AnswersAsync(client, csrf, "vacuum/run", new { requestId = Guid.NewGuid() }, HttpStatusCode.NotFound, "task_not_found");
        await AnswersAsync(client, csrf, "retention/stop", new { requestId = Guid.NewGuid() }, HttpStatusCode.NotFound, "action_not_found");
        await AnswersAsync(client, csrf, "retention/dry-run", new { }, HttpStatusCode.BadRequest, "bad_request");
        await AnswersAsync(client, csrf, "retention/dry-run", new { requestId = Guid.Empty }, HttpStatusCode.BadRequest, "bad_request");
        await AnswersAsync(client, csrf, "retention/dry-run", new { requestId = "nope" }, HttpStatusCode.BadRequest, "bad_request");
        await AnswersAsync(client, csrf, "retention/dry-run", new { requestId = Guid.NewGuid(), note = new string('x', 201) }, HttpStatusCode.BadRequest, "bad_note");

        var request = Guid.NewGuid();
        Assert.Equal("waiting", await StatusOfAsync(client, csrf, "retention/dry-run", new { requestId = request }));
        await AnswersAsync(client, csrf, "retention/run", new { requestId = request }, HttpStatusCode.Conflict, "request_conflict");
        await AnswersAsync(client, csrf, "retention/dry-run", new { requestId = request, note = "khác" }, HttpStatusCode.Conflict, "request_conflict");

        // Not a superadmin: reads the page, orders nothing.
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        await AnswersAsync(viewer, admin.Csrf, "retention/dry-run", new { requestId = Guid.NewGuid() }, HttpStatusCode.Forbidden, "forbidden");
        using (var view = await ReadAsync(viewer))
        {
            Assert.Equal(1, view.RootElement.GetProperty("orders").GetArrayLength());
        }

        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM report.background_order"));
        Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'background.order'"));
    }

    private static async Task<JsonDocument> ReadAsync(HttpClient client)
    {
        using var answer = await client.GetAsync(Page, Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<string?> StatusOfAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var answer = await OrderAsync(client, csrf, path, body);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{path} answered {(int)answer.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("order").GetProperty("status").GetString();
    }

    private static async Task AnswersAsync(HttpClient client, string? csrf, string path, object body, HttpStatusCode status, string error)
    {
        using var answer = await OrderAsync(client, csrf, path, body);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == status, $"{path} answered {(int)answer.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        Assert.Equal(error, document.RootElement.GetProperty("error").GetString());
    }

    private static async Task<HttpResponseMessage> OrderAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Page}/{path}") { Content = JsonContent.Create(body) };
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }
}
