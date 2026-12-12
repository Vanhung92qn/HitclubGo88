using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The page "Lịch bảo trì" (B10, V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23) through the real admin host and database, signed in with a real
/// TOTP code: any admin reads the schedule; a superadmin writes it, with the CSRF header and a fresh code (B6) for each of the four writes — a
/// window, a cancel, a person let in, a person taken off — nothing written before; every refusal by its name; every change audited once, by
/// the admin of the session.
/// </summary>
public sealed class MaintenanceScheduleEndpointTests(PostgresFixture fixture)
{
    private const string Page = "/api/admin/maintenance-schedule";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_write_waits_for_a_fresh_code_and_any_admin_reads_the_schedule()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var person = await PersonAsync(db, "passone01");
        using var client = await admin.SignedInAsync(Ct);
        var csrf = admin.Csrf;

        var t = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 1);
        var request = Guid.NewGuid();
        var window = new { requestId = request, gameId = 2, startsAt = t.AddHours(1), endsAt = t.AddHours(3), note = "Nâng cấp" };

        // A code first, for each of the four writes: nothing written meanwhile.
        await AnswersAsync(client, csrf, "windows", window, HttpStatusCode.Forbidden, "step_up_required");
        await AnswersAsync(client, csrf, "windows/1/cancel", new { }, HttpStatusCode.Forbidden, "step_up_required");
        await AnswersAsync(client, csrf, "passes", new { username = "passone01" }, HttpStatusCode.Forbidden, "step_up_required");
        await AnswersAsync(client, csrf, $"passes/{person}/remove", new { }, HttpStatusCode.Forbidden, "step_up_required");
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT (SELECT count(*) FROM game.maintenance_window) + (SELECT count(*) FROM game.maintenance_pass)"));

        await admin.StepUpAsync(client, Ct);
        long id;
        using (var created = await PostAsync(client, csrf, "windows", window))
        {
            using var body = await OkAsync(created);
            Assert.False(body.RootElement.GetProperty("replayed").GetBoolean());
            var line = body.RootElement.GetProperty("window");
            Assert.Equal(
                (2, "Sâm Lốc", "scheduled", "Nâng cấp", "labadmin"),
                (line.GetProperty("gameId").GetInt32(), line.GetProperty("target").GetString(), line.GetProperty("state").GetString(),
                    line.GetProperty("note").GetString(), line.GetProperty("createdBy").GetString()));
            id = line.GetProperty("id").GetInt64();
        }

        using (var again = await PostAsync(client, csrf, "windows", window))
        {
            using var body = await OkAsync(again);
            Assert.Equal((true, id), (body.RootElement.GetProperty("replayed").GetBoolean(), body.RootElement.GetProperty("window").GetProperty("id").GetInt64()));
        }

        await AnswersAsync(client, csrf, "windows", new { requestId = request, gameId = 2, startsAt = t.AddHours(1), endsAt = t.AddHours(4), note = "Nâng cấp" },
            HttpStatusCode.Conflict, "request_conflict");
        using (var overlap = await PostAsync(client, csrf, "windows", new { requestId = Guid.NewGuid(), gameId = 2, startsAt = t.AddHours(2), endsAt = t.AddHours(4) }))
        {
            var text = await overlap.Content.ReadAsStringAsync(Ct);
            Assert.True(overlap.StatusCode == HttpStatusCode.Conflict, text);
            using var body = JsonDocument.Parse(text);
            Assert.Equal(("overlaps", id), (body.RootElement.GetProperty("error").GetString(), body.RootElement.GetProperty("overlapping").GetInt64()));
        }

        await AnswersAsync(client, csrf, "windows", new { requestId = Guid.NewGuid(), startsAt = t.AddHours(-1), endsAt = t.AddHours(1) },
            HttpStatusCode.BadRequest, "starts_past");
        await AnswersAsync(client, csrf, "windows", new { requestId = Guid.NewGuid(), startsAt = t.AddHours(1), endsAt = t.AddDays(8) },
            HttpStatusCode.BadRequest, "bad_period");
        await AnswersAsync(client, csrf, "windows", new { requestId = Guid.NewGuid(), gameId = 9999, startsAt = t.AddHours(1), endsAt = t.AddHours(2) },
            HttpStatusCode.BadRequest, "no_game");
        await AnswersAsync(client, csrf, "windows", new { requestId = Guid.NewGuid(), startsAt = t.AddHours(1), endsAt = t.AddHours(2), note = new string('x', 201) },
            HttpStatusCode.BadRequest, "bad_note");
        await AnswersAsync(client, csrf, "windows", new { requestId = Guid.NewGuid(), gameId = 2 }, HttpStatusCode.BadRequest, "bad_request");
        await AnswersAsync(client, csrf, "windows", new { requestId = Guid.Empty, startsAt = t.AddHours(1), endsAt = t.AddHours(2) },
            HttpStatusCode.BadRequest, "bad_request");

        await AnswersAsync(client, csrf, "windows/999999/cancel", new { }, HttpStatusCode.NotFound, "window_not_found");
        Assert.Equal("cancelled", await OutcomeAsync(client, csrf, $"windows/{id}/cancel", new { }));
        Assert.Equal("already_cancelled", await OutcomeAsync(client, csrf, $"windows/{id}/cancel", new { }));

        Assert.Equal("added", await OutcomeAsync(client, csrf, "passes", new { username = " PASSONE01 ", note = "khách" }));
        Assert.Equal("unchanged", await OutcomeAsync(client, csrf, "passes", new { username = "passone01" }));
        await AnswersAsync(client, csrf, "passes", new { username = "nobody0001" }, HttpStatusCode.NotFound, "player_not_found");
        await AnswersAsync(client, csrf, "passes", new { username = "" }, HttpStatusCode.BadRequest, "bad_request");
        Assert.Equal("removed", await OutcomeAsync(client, csrf, $"passes/{person}/remove", new { }));
        Assert.Equal("unchanged", await OutcomeAsync(client, csrf, $"passes/{person}/remove", new { }));

        // Not a superadmin: reads the schedule, writes none of it.
        await db.ScalarAsync<long>("INSERT INTO backoffice.role (name, description, is_superadmin) VALUES ('viewer', 'Reads', false) RETURNING id");
        using var viewer = await admin.SignedInAsync(Ct, "labviewer", "viewer");
        await AnswersAsync(viewer, admin.Csrf, "passes", new { username = "passone01" }, HttpStatusCode.Forbidden, "forbidden");
        using (var read = await viewer.GetAsync(Page, Ct))
        {
            using var view = await OkAsync(read);
            var windows = view.RootElement.GetProperty("windows");
            Assert.Equal((1, "cancelled"), (windows.GetArrayLength(), windows[0].GetProperty("state").GetString()));
            Assert.Equal(0, view.RootElement.GetProperty("passes").GetArrayLength());
            Assert.Contains(view.RootElement.GetProperty("others").EnumerateArray(), other => other.GetProperty("username").GetString() == "passone01");
            Assert.Contains(view.RootElement.GetProperty("games").EnumerateArray(),
                game => game.GetProperty("gameId").GetInt32() == 2 && game.GetProperty("name").GetString() == "Sâm Lốc");
            Assert.Equal(2, view.RootElement.GetProperty("limits").GetProperty("noticeLeadHours").GetDouble());
        }

        // Every change audited once, by the admin of the session; the replay and the refusals wrote none.
        Assert.Equal(
            $"maintenance.window.create maintenance_window:{id},maintenance.window.cancel maintenance_window:{id},maintenance.pass.add player:{person},maintenance.pass.remove player:{person}",
            await db.ScalarAsync<string>(
                """
                SELECT string_agg(e.action || ' ' || e.target, ',' ORDER BY e.id)
                  FROM audit.event AS e
                  JOIN backoffice.admin_user AS u ON u.id = e.actor_user_id
                 WHERE e.action LIKE 'maintenance.%' AND u.username = 'labadmin'
                """));
        Assert.Equal(4L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'maintenance.%'"));
    }

    /// <summary>A person, written as the owner (the admin host's tests have no sign-up).</summary>
    private static async Task<long> PersonAsync(TestDatabase db, string username)
    {
        await using var insert = db.Admin.CreateCommand(
            $"""
            WITH v AS MATERIALIZED (SELECT nextval('identity.player_id_seq') AS id)
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            SELECT v.id, 1, '{username}', '{username}x', 'AQAAAAIAAYagAAAAEPlaceholderHashForAdminTestsOnly==',
                   'zz' || translate(lpad(v.id::text, 6, '0'), '01', 'ab'), text2ltree(v.id::text)
              FROM v
            RETURNING id
            """);
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<JsonDocument> OkAsync(HttpResponseMessage answer)
    {
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == HttpStatusCode.OK, $"answered {(int)answer.StatusCode} {text}");
        return JsonDocument.Parse(text);
    }

    private static async Task<string?> OutcomeAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var answer = await PostAsync(client, csrf, path, body);
        using var document = await OkAsync(answer);
        return document.RootElement.GetProperty("outcome").GetString();
    }

    private static async Task AnswersAsync(HttpClient client, string? csrf, string path, object body, HttpStatusCode status, string error)
    {
        using var answer = await PostAsync(client, csrf, path, body);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == status, $"{path} answered {(int)answer.StatusCode} {text}");
        using var document = JsonDocument.Parse(text);
        Assert.Equal(error, document.RootElement.GetProperty("error").GetString());
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Page}/{path}") { Content = JsonContent.Create(body) };
        if (csrf is not null)
        {
            request.Headers.Add("X-CSRF-Token", csrf);
        }

        return await client.SendAsync(request, Ct);
    }
}
