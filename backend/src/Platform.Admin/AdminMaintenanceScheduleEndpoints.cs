using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// Hệ thống › Lịch bảo trì (docs/THIET-KE-VONG-DOI-DU-LIEU.md §23, V561): windows that close one game, or the whole site, from a time to a
/// time — the worker closes and reopens the game, or ends the logins of everyone not on the pass list — and the pass list itself.
/// <list type="bullet">
/// <item><c>GET /api/admin/maintenance-schedule</c> — <see cref="MaintenanceScheduleView"/>.</item>
/// <item><c>POST …/windows</c> {requestId, gameId?, startsAt, endsAt, note?} — a window: 200 {window, replayed}; 400 <c>bad_request</c>,
///   <c>bad_note</c>, <c>starts_past</c>, <c>bad_period</c>, <c>no_game</c>; 409 <c>request_conflict</c>, <c>overlaps</c> {overlapping}.</item>
/// <item><c>POST …/windows/{id}/cancel</c> — 200 {window, outcome: cancelled | already_cancelled | already_over}; 404 <c>window_not_found</c>.</item>
/// <item><c>POST …/passes</c> {username, note?} — 200 {playerId, outcome: added | unchanged}; 400 <c>bad_request</c>; 404 <c>player_not_found</c>.</item>
/// <item><c>POST …/passes/{id}/remove</c> — 200 {playerId, outcome: removed | unchanged}.</item>
/// </list>
/// A read needs a session. Every write needs a session, a superadmin, the CSRF token and a step-up (B6): a window closes a game or ends the
/// logins of the whole site, a cancel opens it again, the pass list decides who stays in — 403 <c>step_up_required</c> before the body is
/// read. Each write is audited with the admin the session says.
/// </summary>
public static class AdminMaintenanceScheduleEndpoints
{
    public const string Path = "/api/admin/maintenance-schedule";

    public static WebApplication MapAdminMaintenanceScheduleEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/windows", CreateAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/windows/{id:long}/cancel", CancelAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always)
            .RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/passes", AddPassAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/passes/{id:long}/remove", RemovePassAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always)
            .RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, MaintenanceScheduleAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(await admin.ReadAsync(ct).ConfigureAwait(false), AdminHttp.Json);
    }

    private static async Task<IResult> CreateAsync(HttpContext http, BackofficeAuth auth, MaintenanceScheduleAdmin admin, CancellationToken ct)
    {
        var (session, refusal) = await GuardAsync(http, auth, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        var request = await ReadBodyAsync<WindowRequest>(http, ct).ConfigureAwait(false);
        if (request is not { RequestId: { } requestId, StartsAt: { } startsAt, EndsAt: { } endsAt } || requestId == Guid.Empty)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await admin.CreateAsync(requestId, request.GameId, startsAt, endsAt, request.Note, session!.Principal, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false);
        return result.Outcome switch
        {
            MaintenanceCreateOutcome.Created => Results.Json(new WindowAnswer(result.Window!, Replayed: false), AdminHttp.Json),
            MaintenanceCreateOutcome.Replayed => Results.Json(new WindowAnswer(result.Window!, Replayed: true), AdminHttp.Json),
            MaintenanceCreateOutcome.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "request_conflict"),
            MaintenanceCreateOutcome.Overlaps => Results.Json(new OverlapAnswer("overlaps", result.Overlapping), AdminHttp.Json, statusCode: StatusCodes.Status409Conflict),
            MaintenanceCreateOutcome.StartsPast => AdminHttp.Error(StatusCodes.Status400BadRequest, "starts_past"),
            MaintenanceCreateOutcome.BadPeriod => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_period"),
            MaintenanceCreateOutcome.NoGame => AdminHttp.Error(StatusCodes.Status400BadRequest, "no_game"),
            MaintenanceCreateOutcome.BadNote => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_note"),
            _ => throw new InvalidOperationException($"A window came to {result.Outcome}, which no answer is written for."),
        };
    }

    private static async Task<IResult> CancelAsync(long id, HttpContext http, BackofficeAuth auth, MaintenanceScheduleAdmin admin, CancellationToken ct)
    {
        var (session, refusal) = await GuardAsync(http, auth, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        var (outcome, window) = await admin.CancelAsync(id, session!.Principal, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return outcome switch
        {
            MaintenanceCancelOutcome.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "window_not_found"),
            MaintenanceCancelOutcome.Cancelled => Results.Json(new CancelAnswer(window!, "cancelled"), AdminHttp.Json),
            MaintenanceCancelOutcome.AlreadyCancelled => Results.Json(new CancelAnswer(window!, "already_cancelled"), AdminHttp.Json),
            MaintenanceCancelOutcome.AlreadyOver => Results.Json(new CancelAnswer(window!, "already_over"), AdminHttp.Json),
            _ => throw new InvalidOperationException($"A cancel came to {outcome}, which no answer is written for."),
        };
    }

    private static async Task<IResult> AddPassAsync(HttpContext http, BackofficeAuth auth, MaintenanceScheduleAdmin admin, CancellationToken ct)
    {
        var (session, refusal) = await GuardAsync(http, auth, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        var request = await ReadBodyAsync<PassRequest>(http, ct).ConfigureAwait(false);
        var result = await admin.AddPassAsync(request?.Username, request?.Note, session!.Principal, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result.Outcome switch
        {
            MaintenancePassOutcome.Done => Results.Json(new PassAnswer(result.PlayerId!.Value, "added"), AdminHttp.Json),
            MaintenancePassOutcome.Unchanged => Results.Json(new PassAnswer(result.PlayerId!.Value, "unchanged"), AdminHttp.Json),
            MaintenancePassOutcome.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "player_not_found"),
            MaintenancePassOutcome.BadRequest => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request"),
            _ => throw new InvalidOperationException($"A pass came to {result.Outcome}, which no answer is written for."),
        };
    }

    private static async Task<IResult> RemovePassAsync(long id, HttpContext http, BackofficeAuth auth, MaintenanceScheduleAdmin admin, CancellationToken ct)
    {
        var (session, refusal) = await GuardAsync(http, auth, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        var result = await admin.RemovePassAsync(id, session!.Principal, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Results.Json(new PassAnswer(id, result.Outcome == MaintenancePassOutcome.Done ? "removed" : "unchanged"), AdminHttp.Json);
    }

    /// <summary>A write's guards, in their order: a session (401), a superadmin (403 forbidden), the CSRF token (403 csrf), a step-up (403).</summary>
    private static async Task<(AdminSession? Session, IResult? Refusal)> GuardAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return (null, AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"));
        }

        if (!session.Principal.IsSuperadmin)
        {
            return (session, AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"));
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return (session, AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"));
        }

        return (session, AdminHttp.StepUpRefusal(session));
    }

    private static async Task<T?> ReadBodyAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException)
        {
            return null;
        }
    }

    private sealed record WindowRequest(Guid? RequestId, short? GameId, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt, string? Note);

    private sealed record WindowAnswer(MaintenanceWindowLine Window, bool Replayed);

    private sealed record OverlapAnswer(string Error, long? Overlapping);

    private sealed record CancelAnswer(MaintenanceWindowLine Window, string Outcome);

    private sealed record PassRequest(string? Username, string? Note);

    private sealed record PassAnswer(long PlayerId, string Outcome);
}
