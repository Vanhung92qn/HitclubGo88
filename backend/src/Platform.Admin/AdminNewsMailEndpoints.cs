using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The lobby's news and mail at the admin panel (docs/HOP-DONG-TAI-KHOAN-SANH.md §3, V480; News &amp; Mail lane). The admin host
/// writes an order through a SECURITY DEFINER function (it never touches the lobby schema); the worker carries it out, and the page
/// polls the order's list until it is answered.
/// <list type="bullet">
/// <item><c>POST /api/admin/news/publish</c> {requestId, title, content, url?} — order a news published. 202 {orderId}; 409 when the
///   request id is an order with another content.</item>
/// <item><c>POST /api/admin/news/retract</c> {requestId, newsId} — order a news retracted. 202/409.</item>
/// <item><c>POST /api/admin/mail/send</c> {requestId, title, content, audience, usernames?} — order a mail sent to a list (audience 1)
///   or to all the people (2). 202/409.</item>
/// <item><c>POST /api/admin/news/schedules</c> {requestId, title, content, url?, cadence, runAt?, minuteOfDay?, dayOfWeek?, graceMinutes}
///   — create a news schedule (once/daily/weekly, local time). 202/409.</item>
/// <item><c>POST /api/admin/news/schedules/{id}/cancel</c> — stop a schedule's future fires. 204; 409 when none active by that id.</item>
/// <item><c>GET /api/admin/news/orders?id&amp;before&amp;limit</c> — the posting orders (the page polls <c>?id</c> after a click).</item>
/// <item><c>GET /api/admin/news/schedules?before&amp;limit</c> — the news schedules.</item>
/// <item><c>GET /api/admin/news/in-view</c> — the ≤ 20 news a player's list shows now (preview, and retract targets).</item>
/// </list>
/// Every write needs a session, a superadmin and the CSRF token, and is audited; every read needs a session.
/// </summary>
public static class AdminNewsMailEndpoints
{
    public static WebApplication MapAdminNewsMailEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost("/api/admin/news/publish", PublishAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/news/retract", RetractAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/mail/send", SendMailAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/news/schedules", CreateScheduleAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/news/schedules/{id:long}/cancel", CancelScheduleAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/news/orders", OrdersAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/news/schedules", SchedulesAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/news/in-view", InViewAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/news/auto-settings", AutoSettingsAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/news/auto-settings", SetAutoSettingsAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> PublishAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<PublishRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.RequestId == Guid.Empty || request.Title is null || request.Content is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await OrderedAsync(() => posting.OrderPublishNewsAsync(
            request.RequestId, request.Title.Trim(), request.Content.Trim(), Trimmed(request.Url), writer.Principal.UserId, writer.Principal.Username,
            http.Connection.RemoteIpAddress, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> RetractAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<RetractRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.RequestId == Guid.Empty || request.NewsId <= 0)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await OrderedAsync(() => posting.OrderRetractNewsAsync(
            request.RequestId, request.NewsId, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> SendMailAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<SendMailRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.RequestId == Guid.Empty || request.Title is null || request.Content is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await OrderedAsync(() => posting.OrderSendMailAsync(
            request.RequestId, request.Title.Trim(), request.Content.Trim(), request.Audience, request.Usernames, writer.Principal.UserId,
            writer.Principal.Username, http.Connection.RemoteIpAddress, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> CreateScheduleAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<ScheduleRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.RequestId == Guid.Empty || request.Title is null || request.Content is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var plan = new LobbyNewsSchedulePlan(
            request.Title.Trim(), request.Content.Trim(), Trimmed(request.Url), request.Cadence, request.RunAt, request.MinuteOfDay, request.DayOfWeek,
            request.GraceMinutes);
        return await OrderedAsync(() => posting.OrderScheduleAsync(
            request.RequestId, plan, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct)).ConfigureAwait(false);
    }

    private static async Task<IResult> CancelScheduleAsync(long id, HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        return await posting.CancelScheduleAsync(id, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : AdminHttp.Error(StatusCodes.Status409Conflict, "not_active");
    }

    private static async Task<IResult> OrdersAsync(long? id, long? before, int? limit, HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await posting.ListOrdersAsync(id, before, limit ?? 50, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SchedulesAsync(long? before, int? limit, HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await posting.ListSchedulesAsync(before, limit ?? 50, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> InViewAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await posting.NewsInViewAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> AutoSettingsAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await posting.AutoNewsSettingsAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetAutoSettingsAsync(HttpContext http, BackofficeAuth auth, LobbyPostingAdmin posting, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<AutoSettingsRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await posting.SetAutoNewsSettingsAsync(
                request.JackpotOn, request.Threshold, request.PerHour, request.GoldenOn, request.RetractHours,
                writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_settings");
    }

    // Writes the order, turning its result into 202 / 409, and an invalid input into 400.
    private static async Task<IResult> OrderedAsync(Func<Task<LobbyPostOrdered>> order)
    {
        try
        {
            var ordered = await order().ConfigureAwait(false);
            return ordered.Result == LobbyPostResultKind.Ordered
                ? TypedResults.Json(new OrderedResponse(ordered.Id!.Value), AdminHttp.Json, statusCode: StatusCodes.Status202Accepted)
                : AdminHttp.Error(StatusCodes.Status409Conflict, "conflict");
        }
        catch (ArgumentException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }
    }

    private static string? Trimmed(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    // A superadmin with the CSRF token, or null — the reason is said by Denied.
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

    private const string DeniedKey = "newsmail.denied";

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse> Denied(HttpContext http) => (http.Items[DeniedKey] as string) switch
    {
        "unauthenticated" => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
        "csrf" => AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"),
        _ => AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"),
    };

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    public sealed record PublishRequest(Guid RequestId, string? Title, string? Content, string? Url);

    public sealed record RetractRequest(Guid RequestId, long NewsId);

    public sealed record SendMailRequest(Guid RequestId, string? Title, string? Content, short Audience, string[]? Usernames);

    public sealed record ScheduleRequest(
        Guid RequestId, string? Title, string? Content, string? Url, short Cadence, DateTimeOffset? RunAt, short? MinuteOfDay, short? DayOfWeek, int GraceMinutes);

    public sealed record OrderedResponse(long OrderId);

    public sealed record AutoSettingsRequest(bool JackpotOn, long Threshold, int PerHour, bool GoldenOn, int RetractHours);
}
