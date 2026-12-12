using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The operations alerts at the admin panel — Hệ thống › Cảnh báo vận hành (docs/THIET-KE-VONG-DOI-DU-LIEU.md §17, V556).
/// <list type="bullet">
/// <item><c>GET /api/admin/ops-alerts</c> — <see cref="OpsAlertsView"/>: the bot, the alerts open now, the newest messages; never the
///   token, the chat, the binding's code or the ping URL.</item>
/// <item><c>POST …/token</c> {token} — a new token, sealed by this host (it forgets the chat and turns the switch off). 204; 400
///   <c>not_a_token</c>; 409 <c>player_bot</c>, <c>no_key</c>.</item>
/// <item><c>POST …/enabled</c> {enabled} — the switch. 204; 409 <c>no_token</c>, <c>no_chat</c>.</item>
/// <item><c>POST …/bind</c> — a binding: 200 <see cref="OpsBindStarted"/> (the link to open on the phone); 409 <c>no_token</c>,
///   <c>not_checked</c>.</item>
/// <item><c>POST …/unbind</c> — the chat forgotten. 204.</item>
/// <item><c>POST …/ping</c> {url} — healthchecks.io's ping URL, sealed; empty takes it away. 204; 400 <c>not_a_ping_url</c>; 409 <c>no_key</c>.</item>
/// <item><c>POST …/quiet</c> {from, until} — the quiet hours. 204; 400 <c>bad_hours</c>.</item>
/// <item><c>POST …/test</c> — a test message. 204; 409 <c>no_token</c>, <c>no_chat</c>.</item>
/// </list>
/// Every write needs a session, a superadmin and the CSRF token, and is audited; a read needs a session. Every write but the test message
/// changes a setting, a dangerous write (B6): it needs a step-up too — 403 <c>step_up_required</c> without one, before the body is read. A
/// token or a URL in a request body is read once, sealed, and dropped: no answer, refusal or log line repeats it (this host logs no request
/// body at all).
/// </summary>
public static class AdminOpsAlertEndpoints
{
    public const string Path = "/api/admin/ops-alerts";

    private const string DeniedKey = "opsalerts.denied";

    public static WebApplication MapAdminOpsAlertEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/token", SetTokenAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/enabled", SetEnabledAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/bind", BindAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/unbind", UnbindAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/ping", SetPingAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/quiet", SetQuietAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/test", TestAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(await admin.ReadAsync(ct).ConfigureAwait(false), AdminHttp.Json);
    }

    private static async Task<IResult> SetTokenAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await SettingWriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadBodyAsync<TokenRequest>(http, ct).ConfigureAwait(false);
        return Answer(await admin.SetTokenAsync(request?.Token, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetEnabledAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await SettingWriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadBodyAsync<EnabledRequest>(http, ct).ConfigureAwait(false) is not { Enabled: { } enabled })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetEnabledAsync(enabled, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> BindAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await SettingWriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var (outcome, started) = await admin.StartBindAsync(writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return outcome == OpsAlertAdminOutcome.Done ? Results.Json(started, AdminHttp.Json) : Answer(outcome);
    }

    private static async Task<IResult> UnbindAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await SettingWriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        return Answer(await admin.UnbindAsync(writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetPingAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await SettingWriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadBodyAsync<PingRequest>(http, ct).ConfigureAwait(false) is not { } request)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetPingAsync(request.Url, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetQuietAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await SettingWriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadBodyAsync<QuietRequest>(http, ct).ConfigureAwait(false) is not { From: { } from, Until: { } until })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetQuietHoursAsync(from, until, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> TestAsync(HttpContext http, BackofficeAuth auth, OpsAlertAdmin admin, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        return Answer(await admin.AskTestAsync(writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static IResult Answer(OpsAlertAdminOutcome outcome) => outcome switch
    {
        OpsAlertAdminOutcome.Done => Results.NoContent(),
        OpsAlertAdminOutcome.NotAToken => AdminHttp.Error(StatusCodes.Status400BadRequest, "not_a_token"),
        OpsAlertAdminOutcome.NotAPingUrl => AdminHttp.Error(StatusCodes.Status400BadRequest, "not_a_ping_url"),
        OpsAlertAdminOutcome.BadHours => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_hours"),
        OpsAlertAdminOutcome.PlayerBot => AdminHttp.Error(StatusCodes.Status409Conflict, "player_bot"),
        OpsAlertAdminOutcome.NoKey => AdminHttp.Error(StatusCodes.Status409Conflict, "no_key"),
        OpsAlertAdminOutcome.NoToken => AdminHttp.Error(StatusCodes.Status409Conflict, "no_token"),
        OpsAlertAdminOutcome.NotChecked => AdminHttp.Error(StatusCodes.Status409Conflict, "not_checked"),
        OpsAlertAdminOutcome.NoChat => AdminHttp.Error(StatusCodes.Status409Conflict, "no_chat"),
        _ => throw new InvalidOperationException($"A change came to {outcome}, which no answer is written for."),
    };

    private static async Task<AdminSession?> WriterAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null || !session.Principal.IsSuperadmin || !AdminHttp.CsrfOk(http, session))
        {
            http.Items[DeniedKey] = session is null ? "unauthenticated" : !session.Principal.IsSuperadmin ? "forbidden" : "csrf";
            return null;
        }

        return session;
    }

    // A writer of a setting — the alerts' settings are dangerous writes (B6): a writer that holds a step-up too, before the body is read.
    private static async Task<AdminSession?> SettingWriterAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return null;
        }

        if (!writer.SteppedUp)
        {
            http.Items[DeniedKey] = AdminHttp.StepUpRequired;
            return null;
        }

        return writer;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse> Denied(HttpContext http) => (http.Items[DeniedKey] as string) switch
    {
        "unauthenticated" => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
        "csrf" => AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"),
        AdminHttp.StepUpRequired => AdminHttp.Error(StatusCodes.Status403Forbidden, AdminHttp.StepUpRequired),
        _ => AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"),
    };

    private static async Task<T?> ReadBodyAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            // The exception's message may quote the body: it is dropped, and so is the body.
            return null;
        }
    }

    public sealed record TokenRequest(string? Token)
    {
        /// <summary>Never shows the token (a record's ToString would).</summary>
        public override string ToString() => "TokenRequest";
    }

    public sealed record PingRequest(string? Url)
    {
        /// <summary>Never shows the URL: it is a key.</summary>
        public override string ToString() => "PingRequest";
    }

    public sealed record EnabledRequest(bool? Enabled);

    public sealed record QuietRequest(int? From, int? Until);
}
