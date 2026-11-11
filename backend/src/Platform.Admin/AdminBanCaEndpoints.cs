using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Bắn Cá page (docs/THIET-KE-BAN-CA.md §11):
/// <list type="bullet">
/// <item><c>GET /api/admin/ban-ca</c> — the board: rooms and jackpots, the auto-lose dial, the orders, the open desks and their seats,
///   the people's day by room, the latest pops. Needs a session.</item>
/// <item><c>POST /api/admin/ban-ca/rtp</c> — a room's return, in parts of ten thousand.</item>
/// <item><c>POST /api/admin/ban-ca/pop</c> — an order that a player pop a room's jackpot at its next pop. <c>DELETE</c> cancels it.</item>
/// <item><c>POST /api/admin/ban-ca/virtual</c> — a jackpot room's virtual pops on or off (V347, docs §12.3); off is a brake.</item>
/// </list>
/// The auto-lose dial is the shared one (the "Auto thua" page). Writes need a superadmin and the CSRF token, are audited, and are
/// refused while public sign-up is open — but for cancelling a pop order, a brake.
/// </summary>
public static class AdminBanCaEndpoints
{
    public const string BoardPath = "/api/admin/ban-ca";
    public const string RtpPath = "/api/admin/ban-ca/rtp";
    public const string PopPath = "/api/admin/ban-ca/pop";
    public const string VirtualPath = "/api/admin/ban-ca/virtual";

    /// <summary>A room's return the page may set: never under half (the frog's stages need their share, GoldenFrog.StageShare), never over the bet.</summary>
    private const int LeastRtp = 5_000;

    private const int MostRtp = 10_000;

    private const int MaxNoteLength = 200;

    public static WebApplication MapAdminBanCaEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BoardPath, BoardAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RtpPath, SetRtpAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(PopPath, OrderPopAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(PopPath, CancelPopAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(VirtualPath, SetVirtualAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await admin.BoardAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetRtpAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        RtpRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<RtpRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Room: 1 or 3 or 4, RtpBp: >= LeastRtp and <= MostRtp })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetRtpAsync((short)request.Room.Value, request.RtpBp.Value, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderPopAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        PopRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<PopRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Room: 3 or 4, PlayerId: > 0 } || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.OrderPopAsync(
            (short)request.Room.Value, request.PlayerId.Value, request.Note, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelPopAsync(int room, HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (room is not (3 or 4))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.CancelPopAsync((short)room, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetVirtualAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        VirtualRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<VirtualRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Room: 3 or 4, Enabled: not null })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetVirtualAsync(
            (short)request.Room.Value, request.Enabled.Value, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse>? Refuse(HttpContext http, AdminSession? session)
    {
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        return AdminHttp.CsrfOk(http, session) ? null : AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
    }

    private static IResult Answer(BanCaAdminResult result) => result switch
    {
        BanCaAdminResult.Ok => TypedResults.Ok(new AnswerOk(true)),
        BanCaAdminResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "nothing"),
    };

    public sealed record RtpRequest(int? Room, int? RtpBp);

    public sealed record PopRequest(int? Room, long? PlayerId, string? Note);

    public sealed record VirtualRequest(int? Room, bool? Enabled);

    public sealed record AnswerOk(bool Ok);
}
