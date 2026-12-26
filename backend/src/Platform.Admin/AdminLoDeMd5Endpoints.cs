using System.Text.Json;
using Games.LoDe;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Lô Đề Siêu Tốc MD5 page, "Chỉnh cầu → Lô Đề Siêu Tốc" (2303; docs/cong/go88/HOP-DONG-LO-DE.md §7.1):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/2303/lode-md5?history=1|3|5</c> — the board: each stream's draw on sale with its md5, its sheet (drawn and
///   committed to at its opening) and its money number by number; the draws bought ahead; the next draw a set is for; the pending sets; the
///   60 last draws of the history stream.</item>
/// <item><c>GET …/lode-md5-draw?stream=&amp;key=</c> — one draw: its tickets, its sheet and, once settled, the string its md5 is of.</item>
/// <item><c>POST …/lode-md5-result</c> {stream, special, numbers?, note?} — sets the result of the stream's next draw to open; <c>DELETE
///   …?stream=</c> clears it. Superadmin + CSRF; audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The reads are a superadmin's, as Aviator's: they tell the result of a draw still on sale. The day's statistics are the family's board
/// (<see cref="AdminGameEndpoints.LoDeBoardPath"/>). Any other game, or a portal whose hosts do not serve this one
/// (<see cref="PortalGames"/>), is 404.
/// </summary>
public static class AdminLoDeMd5Endpoints
{
    public const string BoardPath = "/api/admin/games/{id:int}/lode-md5";
    public const string DrawPath = "/api/admin/games/{id:int}/lode-md5-draw";
    public const string ResultPath = "/api/admin/games/{id:int}/lode-md5-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminLoDeMd5Endpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DrawPath, DrawAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(
        int id, string? history, HttpContext http, BackofficeAuth auth, PortalGames games, LoDeMd5ResultAdmin lode, CancellationToken ct)
    {
        var (_, refusal) = await SuperadminAsync(id, http, auth, games, write: false, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        return LoDeMd5ResultAdmin.IsStream(history)
            ? Results.Content(await lode.BoardAsync(history!, ct).ConfigureAwait(false), "application/json")
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> DrawAsync(
        int id, string? stream, string? key, HttpContext http, BackofficeAuth auth, PortalGames games, LoDeMd5ResultAdmin lode, CancellationToken ct)
    {
        var (_, refusal) = await SuperadminAsync(id, http, auth, games, write: false, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        if (!LoDeMd5ResultAdmin.IsStream(stream) || !DrawStreamSchedule.TryParseKey(key, out _, out _))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await lode.DrawAsync(stream!, key!, ct).ConfigureAwait(false) is { } draw
            ? Results.Content(draw, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> SetAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, LoDeMd5ResultAdmin lode, CancellationToken ct)
    {
        var (session, refusal) = await SuperadminAsync(id, http, auth, games, write: true, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        SetLoDeMd5ResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetLoDeMd5ResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Stream is not { } stream || request.Special is not { } special || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var set = await lode.SetAsync(
            stream, special, request.Numbers, new CryptoRandomSource(), session!.Principal.UserId, session.Principal.Username, request.Note,
            http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return set.Outcome switch
        {
            LoDeMd5SetOutcome.Ok => TypedResults.Ok(new LoDeMd5ResultResponse(stream, set.Special!, set.Numbers)),
            LoDeMd5SetOutcome.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
            _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request"),
        };
    }

    private static async Task<IResult> ClearAsync(
        int id, string? stream, HttpContext http, BackofficeAuth auth, PortalGames games, LoDeMd5ResultAdmin lode, CancellationToken ct)
    {
        var (session, refusal) = await SuperadminAsync(id, http, auth, games, write: true, ct).ConfigureAwait(false);
        if (refusal is not null)
        {
            return refusal;
        }

        if (!LoDeMd5ResultAdmin.IsStream(stream))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var cleared = await lode.ClearAsync(stream!, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>The superadmin's session (its CSRF token too for a write) for this game on a portal that serves it, or the refusal to answer.</summary>
    private static async Task<(AdminSession? Session, IResult? Refusal)> SuperadminAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, bool write, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return (null, AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"));
        }

        if (!session.Principal.IsSuperadmin)
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"));
        }

        if (write && !AdminHttp.CsrfOk(http, session))
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"));
        }

        return id == LoDeMd5ResultAdmin.GameId && games.Serves(LoDeMd5ResultAdmin.GameId)
            ? (session, null)
            : (null, AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"));
    }

    /// <param name="Special">The special prize's five digits, or its last two to four: the ones before them are drawn.</param>
    /// <param name="Numbers">
    /// Null — the 26 other numbers are drawn at the opening — or the sheet's 27 in its order, the special's place empty, an empty one drawn now.
    /// </param>
    public sealed record SetLoDeMd5ResultRequest(string? Stream, string? Special, IReadOnlyList<string?>? Numbers, string? Note);

    /// <summary>The set as stored: what the stream's next draw to open is given.</summary>
    public sealed record LoDeMd5ResultResponse(string Stream, string Special, IReadOnlyList<string>? Numbers);
}

/// <summary>Lô Đề Siêu Tốc MD5's admin block: its back-office service and endpoints.</summary>
internal sealed class LoDeMd5AdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<LoDeMd5ResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminLoDeMd5Endpoints();
}
