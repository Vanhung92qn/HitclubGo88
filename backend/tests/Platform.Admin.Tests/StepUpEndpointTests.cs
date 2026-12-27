using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.MoneyAdjustments;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The step-up (B6, docs/THIET-KE-VONG-DOI-DU-LIEU.md §19) through the real admin host and database, signed in with a real TOTP code as the
/// panel signs in: every dangerous write answers 403 step_up_required and writes nothing until the session gives a fresh code at
/// /api/admin/step-up; then the same request — its request id unchanged — passes, for five minutes. A code works once, at the login or
/// at a step-up; and no answer, audit row or log line carries one.
/// </summary>
public sealed class StepUpEndpointTests(PostgresFixture fixture)
{
    private const long Player = 7_600_001;
    private const short TaiXiu = 100;
    private const short TienLen = 1;
    private const string BotToken = "123456789:AAEstepupstepupstepupstepupstepup-_x";

    // The word the panel waits for (AdminHttp.StepUpRequired), as it goes on the wire.
    private const string StepUpRequired = "step_up_required";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_dangerous_write_waits_for_a_code_and_writes_nothing_while_its_neighbours_do_not()
    {
        var db = await fixture.CreateDatabaseAsync();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var (large, refusable, small) = await PlayerWithRequestsAsync(db);
        using var client = await admin.SignedInAsync(Ct);
        var before = await StateAsync(db);

        foreach (var (path, body) in DangerousWrites(large))
        {
            using var answer = await PostAsync(client, admin.Csrf, path, body);
            Assert.True(
                (answer.StatusCode, await ErrorOf(answer)) == (HttpStatusCode.Forbidden, StepUpRequired),
                $"{path} answered {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync(Ct)}");
        }

        // Nothing written: the switches, the bots, the alerts' settings, the orders, the requests, the rules and the banks as they were; no
        // audit row but the admin's creation and its login.
        Assert.Equal(before, await StateAsync(db));
        Assert.Equal(["admin_user.create", "login.success"], await AuditActionsAsync(db));

        // Their neighbours ask no code: the test message, the players' bot's switch, an adjustment under the line, a refusal, a small approval,
        // a small move of the promotion budget, a dry run of a background task, a resume of its schedule (V560).
        await AnswersAsync(client, admin.Csrf, "/api/admin/ops-alerts/test", new { }, HttpStatusCode.Conflict, "no_token");
        await AnswersAsync(client, admin.Csrf, "/api/admin/telegram-bot/enabled", new { enabled = false }, HttpStatusCode.NoContent, null);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/players/{Player}/adjust",
            new { requestId = Guid.NewGuid(), amount = StepUp.LargeAmount - 1, reason = "dưới ngưỡng" }, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/players/{Player}/adjust",
            new { requestId = Guid.NewGuid(), amount = -(StepUp.LargeAmount - 1), reason = "dưới ngưỡng" }, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/money-adjustments/{refusable}/decide",
            new { approve = false, note = "không hợp lệ" }, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/money-adjustments/{small}/decide",
            new { approve = true, note = (string?)null }, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, "/api/admin/promo-budget/move",
            new { requestId = Guid.NewGuid(), amount = StepUp.LargeAmount - 1, note = "dưới ngưỡng" }, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, "/api/admin/background-tasks/compaction/dry-run", new { requestId = Guid.NewGuid() }, HttpStatusCode.OK, null);
        await AnswersAsync(client, admin.Csrf, "/api/admin/background-tasks/retention/resume", new { requestId = Guid.NewGuid() }, HttpStatusCode.OK, null);
        Assert.Equal(0L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action LIKE 'step_up.%'"));
    }

    [Fact]
    public async Task The_same_requests_pass_once_the_session_steps_up_and_for_five_minutes_only()
    {
        var db = await fixture.CreateDatabaseAsync();
        // On a whole second: the database keeps microseconds, the clock's ticks are finer.
        var clock = new FakeTimeProvider(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        await using var admin = new AdminOverDatabase(db, clock);
        var (large, _, _) = await PlayerWithRequestsAsync(db);
        using var client = await admin.SignedInAsync(Ct);

        var close = new { open = false, note = (string?)null };
        var adjust = new { requestId = Guid.NewGuid(), amount = StepUp.LargeAmount, reason = "thưởng lớn" };
        await AnswersAsync(client, admin.Csrf, $"/api/admin/games/{TaiXiu}/switch", close, HttpStatusCode.Forbidden, StepUpRequired);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/players/{Player}/adjust", adjust, HttpStatusCode.Forbidden, StepUpRequired);

        await admin.StepUpAsync(client, Ct);
        var stepped = await db.ScalarAsync<string>(
            "SELECT target || ' ' || (detail->>'until')::timestamptz::text FROM audit.event WHERE action = 'step_up.success'");
        var until = await db.ScalarAsync<DateTime>("SELECT elevated_until FROM backoffice.session");
        Assert.Equal(clock.GetUtcNow() + StepUp.Lifetime, new DateTimeOffset(until, TimeSpan.Zero));
        Assert.StartsWith("session:", stepped, StringComparison.Ordinal);

        // The very requests refused a moment ago, sent again unchanged: the same request id is a first order, not a conflict.
        await AnswersAsync(client, admin.Csrf, $"/api/admin/games/{TaiXiu}/switch", close, HttpStatusCode.OK, null);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/players/{Player}/adjust", adjust, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, $"/api/admin/money-adjustments/{large}/decide",
            new { approve = true, note = (string?)null }, HttpStatusCode.Accepted, null);
        await AnswersAsync(client, admin.Csrf, "/api/admin/ops-alerts/quiet", new { from = 22, until = 6 }, HttpStatusCode.NoContent, null);
        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {TaiXiu}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.admin_money_adjust WHERE source = 1 AND amount = {StepUp.LargeAmount}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.admin_money_adjust WHERE id = {large} AND decision = 1"));

        // Within its five minutes it holds; at their end, a dangerous write waits for a code again.
        clock.Advance(StepUp.Lifetime - TimeSpan.FromSeconds(1));
        await AnswersAsync(client, admin.Csrf, "/api/admin/ops-alerts/quiet", new { from = 21, until = 6 }, HttpStatusCode.NoContent, null);
        clock.Advance(TimeSpan.FromSeconds(1));
        await AnswersAsync(client, admin.Csrf, "/api/admin/ops-alerts/quiet", new { from = 20, until = 6 }, HttpStatusCode.Forbidden, StepUpRequired);
        Assert.Equal(21, await db.ScalarAsync<short>("SELECT quiet_from FROM report.ops_bot"));

        // A fresh code opens five more.
        await admin.StepUpAsync(client, Ct);
        await AnswersAsync(client, admin.Csrf, "/api/admin/ops-alerts/quiet", new { from = 20, until = 6 }, HttpStatusCode.NoContent, null);
        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM audit.event WHERE action = 'step_up.success'"));
    }

    [Fact]
    public async Task The_step_up_answers_its_refusals_by_name_and_a_code_works_once()
    {
        var db = await fixture.CreateDatabaseAsync();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var admin = new AdminOverDatabase(db, clock);
        using (var anonymous = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost") }))
        using (var nobody = await AdminOverDatabase.PostStepUpAsync(anonymous, null, "123456", Ct))
        {
            Assert.Equal((HttpStatusCode.Unauthorized, "unauthenticated"), (nobody.StatusCode, await ErrorOf(nobody)));
        }

        using var client = await admin.SignedInAsync(Ct);
        var login = admin.StepNow();
        using (var noCsrf = await AdminOverDatabase.PostStepUpAsync(client, null, admin.CodeAt(login + 1), Ct))
        {
            Assert.Equal((HttpStatusCode.Forbidden, "csrf"), (noCsrf.StatusCode, await ErrorOf(noCsrf)));
        }

        using (var text = new HttpRequestMessage(HttpMethod.Post, "/api/admin/step-up") { Content = new StringContent("totp=1") })
        {
            text.Headers.Add("X-CSRF-Token", admin.Csrf);
            using var notJson = await client.SendAsync(text, Ct);
            Assert.Equal((HttpStatusCode.BadRequest, "bad_request"), (notJson.StatusCode, await ErrorOf(notJson)));
        }

        // The login's own code: used. A code not the authenticator's: bad. The next one: good — once; the login cannot take it either.
        await StepsUpAsync(admin, client, admin.CodeAt(login), HttpStatusCode.Conflict, "totp_used");
        await StepsUpAsync(admin, client, NotACode(admin, login), HttpStatusCode.Forbidden, "bad_totp");
        await StepsUpAsync(admin, client, admin.CodeAt(login + 1), HttpStatusCode.OK, null);
        await StepsUpAsync(admin, client, admin.CodeAt(login + 1), HttpStatusCode.Conflict, "totp_used");
        using (var again = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true }))
        using (var replayed = await again.PostAsJsonAsync("/api/admin/login",
            new { username = "labadmin", password = "Lab-Admin-Pass-1!", totp = admin.CodeAt(login + 1) }, Ct))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, replayed.StatusCode);
        }

        Assert.Equal(
            ["totp-replay", "bad-totp", "totp-replay"],
            await ReasonsAsync(db, "step_up.failure"));
        Assert.Equal(["totp-replay"], await ReasonsAsync(db, "login.failure"));

        // Guesses count in the login's own budget (SignInThrottle): since the good step-up forgot the attempts before it, two were counted —
        // the used code sent again, the login that replayed it. Once the budget is spent, a code the host would take is refused, and so is a
        // login with the right password and that code.
        clock.Advance(TimeSpan.FromSeconds(30));
        var spent = LoginPolicy.FailedSignInsAllowed - 2;
        for (var i = 0; i < spent; i++)
        {
            await StepsUpAsync(admin, client, NotACode(admin, admin.StepNow()), HttpStatusCode.Forbidden, "bad_totp");
        }

        var good = admin.CodeAt(admin.StepNow() + 1);
        await StepsUpAsync(admin, client, good, HttpStatusCode.TooManyRequests, "throttled");
        using (var again = admin.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true }))
        using (var refused = await again.PostAsJsonAsync("/api/admin/login", new { username = "labadmin", password = "Lab-Admin-Pass-1!", totp = good }, Ct))
        {
            Assert.Equal((HttpStatusCode.TooManyRequests, "throttled"), (refused.StatusCode, await ErrorOf(refused)));
        }

        Assert.Equal(1L, await db.ScalarAsync<long>(
            "SELECT count(*) FROM audit.event WHERE action = 'step_up.failure' AND detail->>'reason' = 'throttled'"));
        Assert.Equal(["totp-replay", "throttled"], await ReasonsAsync(db, "login.failure"));
    }

    [Fact]
    public async Task No_answer_audit_row_or_log_line_carries_a_code()
    {
        var db = await fixture.CreateDatabaseAsync();
        var logs = new CapturedLogs();
        await using var admin = new AdminOverDatabase(db, new FakeTimeProvider(DateTimeOffset.UtcNow), logs: logs);
        using var client = await admin.SignedInAsync(Ct);
        var login = admin.StepNow();
        string[] codes = [admin.CodeAt(login), admin.CodeAt(login + 1), NotACode(admin, login)];
        var answers = new List<string>();
        foreach (var code in new[] { codes[0], codes[2], codes[1], codes[1] })
        {
            using var answer = await AdminOverDatabase.PostStepUpAsync(client, admin.Csrf, code, Ct);
            answers.Add(await answer.Content.ReadAsStringAsync(Ct));
        }

        using (var write = await PostAsync(client, admin.Csrf, "/api/admin/ops-alerts/quiet", new { from = 22, until = 6 }))
        {
            Assert.Equal(HttpStatusCode.NoContent, write.StatusCode);
        }

        var audit = await db.ScalarAsync<string>("SELECT string_agg(coalesce(target, '') || ' ' || coalesce(detail::text, ''), ' | ') FROM audit.event");
        // The sink saw the host at work: the requests, at every level — a quiet sink would prove nothing.
        Assert.True(logs.Lines.Count > 20, $"{logs.Lines.Count} log lines");
        Assert.Contains(logs.Lines, line => line.Contains("/api/admin/step-up", StringComparison.Ordinal));
        Assert.All(codes, code =>
        {
            Assert.DoesNotContain(logs.Lines, line => line.Contains(code, StringComparison.Ordinal));
            Assert.DoesNotContain(answers, answer => answer.Contains(code, StringComparison.Ordinal));
            Assert.DoesNotContain(code, audit, StringComparison.Ordinal);
        });
    }

    // Every dangerous write (StepUp), each with a body it would take.
    private static IEnumerable<(string Path, object Body)> DangerousWrites(long largeRequest) =>
    [
        ($"/api/admin/games/{TaiXiu}/switch", new { open = false, note = (string?)null }),
        ($"/api/admin/card-games/{TienLen}/switch", new { open = true, note = (string?)null }),
        ("/api/admin/telegram-bot/token", new { token = BotToken }),
        ("/api/admin/ops-alerts/token", new { token = BotToken }),
        ("/api/admin/ops-alerts/enabled", new { enabled = true }),
        ("/api/admin/ops-alerts/bind", new { }),
        ("/api/admin/ops-alerts/unbind", new { }),
        ("/api/admin/ops-alerts/ping", new { url = "" }),
        ("/api/admin/ops-alerts/quiet", new { from = 22, until = 6 }),
        ($"/api/admin/players/{Player}/adjust", new { requestId = Guid.NewGuid(), amount = StepUp.LargeAmount, reason = "lớn" }),
        ($"/api/admin/players/{Player}/adjust", new { requestId = Guid.NewGuid(), amount = -StepUp.LargeAmount, reason = "lớn" }),
        ($"/api/admin/money-adjustments/{largeRequest}/decide", new { approve = true, note = (string?)null }),
        ("/api/admin/promo-budget/move", new { requestId = Guid.NewGuid(), amount = StepUp.LargeAmount, note = "lớn" }),
        ("/api/admin/promo-budget/move", new { requestId = Guid.NewGuid(), amount = -StepUp.LargeAmount, note = "lớn" }),
        ("/api/admin/money-requests/settings", new
        {
            open = false, depositLeast = 10_000, depositMost = 400_000_000, withdrawLeast = 50_000, withdrawMost = 400_000_000, pendingMost = 3,
        }),
        ("/api/admin/money-requests/banks", new
        {
            key = "vietcombank", depositOpen = false, withdrawOpen = true, accountName = "", accountNumber = "", bankBranch = "", bankNote = "",
            sortOrder = 1,
        }),
        ("/api/admin/background-tasks/compaction/run", new { requestId = Guid.NewGuid() }),
        ("/api/admin/background-tasks/retention/pause", new { requestId = Guid.NewGuid(), note = "soát" }),
    ];

    // A person with a wallet and three deposit requests awaiting a decision: one of StepUp.LargeAmount, another as large, one small.
    private static async Task<(long Large, long Refusable, long Small)> PlayerWithRequestsAsync(TestDatabase db)
    {
        await using (var seed = db.Admin.CreateCommand(
            $"""
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES ({Player}, 1, 'stepup01', 'stepupname1', repeat('h', 20), 'stepabcd', text2ltree('{Player}'));
            UPDATE game.money_request_settings SET open = true, pending_most = 3;
            """))
        {
            await seed.ExecuteNonQueryAsync(Ct);
        }

        await db.Ledger.EnsureAccountAsync(AccountKind.PlayerMain, Player, Ct);
        var requests = new MoneyRequestStore(db.App, db.Ledger, TimeProvider.System, NullLogger<MoneyRequestStore>.Instance);
        var slip = new MoneyRequestSlip("Nguyễn A", "0123", "ghi chú");
        async Task<long> RequestAsync(long amount) =>
            Assert.IsType<MoneyRequestOutcome.Requested>(await requests.RequestAsync(Player, amount, slip, "vietcombank", Ct)).Id;
        return (await RequestAsync(StepUp.LargeAmount), await RequestAsync(StepUp.LargeAmount), await RequestAsync(StepUp.LargeAmount - 1));
    }

    // What the dangerous writes would change, read as one text.
    private static Task<string> StateAsync(TestDatabase db) => db.ScalarAsync<string>(
        """
        SELECT concat_ws(' | ',
            (SELECT string_agg(game_id || '=' || open, ',' ORDER BY game_id) FROM game.game_switch),
            (SELECT enabled || ' ' || version || ' ' || (token_sealed IS NULL) FROM identity.telegram_bot),
            (SELECT enabled || ' ' || version || ' ' || (chat_id IS NULL) || ' ' || (ping_sealed IS NULL) || ' ' || quiet_from || '-' || quiet_until
               FROM report.ops_bot),
            (SELECT count(*) FROM game.admin_money_adjust WHERE source = 1),
            (SELECT count(*) FROM lobby.promo_budget_move),
            (SELECT string_agg(id || ':' || status, ',' ORDER BY id) FROM game.admin_money_adjust WHERE source = 2),
            (SELECT open || ' ' || deposit_most || ' ' || withdraw_most FROM game.money_request_settings),
            (SELECT count(*) FROM game.money_request_bank),
            (SELECT count(*) FROM report.background_order),
            (SELECT bool_or(paused_at IS NOT NULL) FROM report.background_task))
        """);

    private static async Task<string[]> AuditActionsAsync(TestDatabase db) =>
        (await db.ScalarAsync<string>("SELECT string_agg(DISTINCT action, ',') FROM audit.event")).Split(',');

    private static async Task<string[]> ReasonsAsync(TestDatabase db, string action) =>
        (await db.ScalarAsync<string>($"SELECT string_agg(detail->>'reason', ',' ORDER BY id) FROM audit.event WHERE action = '{action}'"))
        .Split(',');

    // Six digits that are none of the codes the host's window takes around a step.
    private static string NotACode(AdminOverDatabase admin, long step)
    {
        var window = new[] { admin.CodeAt(step - 1), admin.CodeAt(step), admin.CodeAt(step + 1) };
        var guess = 0;
        while (window.Contains(guess.ToString("D6", System.Globalization.CultureInfo.InvariantCulture)))
        {
            guess++;
        }

        return guess.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task StepsUpAsync(AdminOverDatabase admin, HttpClient client, string code, HttpStatusCode status, string? error)
    {
        using var answer = await AdminOverDatabase.PostStepUpAsync(client, admin.Csrf, code, Ct);
        Assert.Equal((status, error), (answer.StatusCode, status == HttpStatusCode.OK ? null : await ErrorOf(answer)));
        if (status == HttpStatusCode.OK)
        {
            using var body = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Ct));
            Assert.Equal(JsonValueKind.String, body.RootElement.GetProperty("until").ValueKind);
        }
    }

    private static async Task AnswersAsync(HttpClient client, string? csrf, string path, object body, HttpStatusCode status, string? error)
    {
        using var answer = await PostAsync(client, csrf, path, body);
        var text = await answer.Content.ReadAsStringAsync(Ct);
        Assert.True(answer.StatusCode == status, $"{path} answered {(int)answer.StatusCode} {text}");
        if (error is not null)
        {
            Assert.Equal(error, await ErrorOf(answer));
        }
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string? csrf, string path, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", csrf);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<string?> ErrorOf(HttpResponseMessage answer)
    {
        var text = await answer.Content.ReadAsStringAsync(Ct);
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        using var body = JsonDocument.Parse(text);
        return body.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
    }

    /// <summary>A log sink that keeps every line, every structured value of it and its exception: all a real sink could write.</summary>
    private sealed class CapturedLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(categoryName, Lines);

        public void Dispose()
        {
        }

        private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
            {
                lines.Enqueue($"{category} scope {Values(state)}");
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Enqueue($"{category} {logLevel} {formatter(state, exception)} {Values(state)} {exception}");

            private static string Values<TState>(TState state) =>
                state is IEnumerable<KeyValuePair<string, object?>> pairs
                    ? string.Join(' ', pairs.Select(pair => $"{pair.Key}={pair.Value}"))
                    : state?.ToString() ?? string.Empty;
        }
    }
}
