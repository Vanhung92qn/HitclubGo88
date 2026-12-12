using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Maintenance;

namespace Platform.Admin;

/// <summary>
/// Hệ thống › Tác vụ nền (docs/THIET-KE-VONG-DOI-DU-LIEU.md §20, V560): the two nightly tasks that delete data — the ledger compaction and
/// the data retention — run, tried and paused from the panel, each click an order the worker carries out.
/// <list type="bullet">
/// <item><c>GET /api/admin/background-tasks</c> — <see cref="BackgroundTasksView"/>: the tasks (schedule, pause, lock), what they last did,
///   the orders of the last 30 days.</item>
/// <item><c>POST …/{compaction|retention}/{dry-run|run|pause|resume}</c> {requestId, note?} — an order: 200 {order, replayed}; 400
///   <c>bad_request</c>, <c>bad_note</c>; 404 <c>task_not_found</c>, <c>action_not_found</c>; 409 <c>request_conflict</c> (another order was
///   sent under this request id).</item>
/// </list>
/// A read needs a session. An order needs a session, a superadmin and the CSRF token, and is audited with the admin the session says. A run
/// now (it deletes data) and a pause (it stops the deletion the database needs) are dangerous writes (B6): they need a step-up too — 403
/// <c>step_up_required</c> without one, before the body is read. A dry run changes nothing, a resume gives the schedule back: no step-up.
/// </summary>
public static class AdminBackgroundTaskEndpoints
{
    public const string Path = "/api/admin/background-tasks";

    public static WebApplication MapAdminBackgroundTaskEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(Path + "/{task}/{action}", OrderAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Sometimes).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>Whether an action is a dangerous write (B6): a run now deletes data, a pause stops the deletion the database needs.</summary>
    public static bool NeedsStepUp(BackgroundAction action) => action is BackgroundAction.Run or BackgroundAction.Pause;

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, BackgroundTaskAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(await admin.ReadAsync(ct).ConfigureAwait(false), AdminHttp.Json);
    }

    private static async Task<IResult> OrderAsync(string task, string action, HttpContext http, BackofficeAuth auth, BackgroundTaskAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        if (!BackgroundTasks.TryParseTask(task, out var which))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "task_not_found");
        }

        if (!BackgroundTasks.TryParseAction(action, out var what))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "action_not_found");
        }

        if (NeedsStepUp(what) && AdminHttp.StepUpRefusal(session) is { } refusal)
        {
            return refusal;
        }

        OrderRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<OrderRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException)
        {
            request = null;
        }

        if (request is not { RequestId: { } requestId } || requestId == Guid.Empty)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await admin.OrderAsync(which, what, requestId, request.Note, session.Principal, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result.Outcome switch
        {
            BackgroundOrderOutcome.Ordered => Results.Json(new OrderAnswer(result.Order!, Replayed: false), AdminHttp.Json),
            BackgroundOrderOutcome.Replayed => Results.Json(new OrderAnswer(result.Order!, Replayed: true), AdminHttp.Json),
            BackgroundOrderOutcome.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "request_conflict"),
            BackgroundOrderOutcome.BadNote => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_note"),
            _ => throw new InvalidOperationException($"An order came to {result.Outcome}, which no answer is written for."),
        };
    }

    private sealed record OrderRequest(Guid? RequestId, string? Note);

    private sealed record OrderAnswer(BackgroundOrderLine Order, bool Replayed);
}
