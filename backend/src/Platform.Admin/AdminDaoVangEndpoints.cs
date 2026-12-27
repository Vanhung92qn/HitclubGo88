using System.Globalization;
using System.Text.Json;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Đào Vàng page, "Chỉnh cầu → Đào Vàng" (607, the Hitclub and Go88 vgmn_230; docs/cong/go88/HOP-DONG-DAO-VANG.md §11):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/607/daovang-board[?day=yyyy-MM-dd]</c> — the day's board: its totals, its totals per bomb count, the
///   sessions standing open, the day's last 200 that ended, the orders, and the real players. Needs a session.</item>
/// <item><c>GET …/daovang-session/{sessionId}</c> — one session whole: its board, the rocks broken in order, the ladder of factors, and
///   the order that set it. Needs a session; 404 when there is no such session.</item>
/// <item><c>POST …/daovang-order</c> {playerId, mines?, stake?, gold?, note?} — the order waiting for that player's next session, replacing
///   the one that waits; <c>gold</c> null means the whole board. <c>DELETE …/daovang-order?playerId=</c> cancels it. Superadmin + CSRF;
///   audited; the set is 409 <c>disabled</c> while public sign-up is open, the cancel is a brake and is never refused.</item>
/// </list>
/// The auto-lose dial is the shell's (<c>/api/admin/games/607/auto-lose</c>, the Auto thua page alone) and the switch is Games.tsx's.
/// Any other game id is 404: the page is Đào Vàng's alone.
/// </summary>
public static class AdminDaoVangEndpoints
{
    public const string BoardPath = "/api/admin/games/{id:int}/daovang-board";
    public const string SessionPath = "/api/admin/games/{id:int}/daovang-session/{sessionId:long}";
    public const string OrderPath = "/api/admin/games/{id:int}/daovang-order";

    public static WebApplication MapAdminDaoVangEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SessionPath, SessionAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(OrderPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(OrderPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>The board of the business day asked for, or of today when none is (the business calendar's, CLAUDE.md rule 14).</summary>
    private static async Task<IResult> BoardAsync(
        int id, string? day, HttpContext http, BackofficeAuth auth, DaoVangAdmin daoVang, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != DaoVangAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var today = AdminDays.Today(calendar, time);
        if (DayOf(day, today) is not { } asked)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await daoVang.BoardAsync(asked, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SessionAsync(
        int id, long sessionId, HttpContext http, BackofficeAuth auth, DaoVangAdmin daoVang, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != DaoVangAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return await daoVang.SessionAsync(sessionId, ct).ConfigureAwait(false) is { } session
            ? Results.Content(session, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, DaoVangAdmin daoVang, CancellationToken ct)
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

        if (id != DaoVangAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetDaoVangOrderRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetDaoVangOrderRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { PlayerId: > 0 }
            || !DaoVangAdmin.IsSettable(request.Mines, request.Stake, request.Gold)
            || request.Note is { Length: > DaoVangAdmin.MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await daoVang.SetAsync(
            request.PlayerId, request.Mines, request.Stake, request.Gold, session.Principal.UserId, session.Principal.Username,
            request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return outcome.Result switch
        {
            DaoVangOrderResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
            DaoVangOrderResult.NoPlayer => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            _ => TypedResults.Ok(new DaoVangOrderResponse(outcome.Id!.Value)),
        };
    }

    private static async Task<IResult> ClearAsync(int id, long playerId, HttpContext http, BackofficeAuth auth, DaoVangAdmin daoVang, CancellationToken ct)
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

        if (id != DaoVangAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (playerId <= 0)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var cleared = await daoVang.ClearAsync(playerId, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>The business day asked for: a day the page answers (<see cref="AdminDays"/>), or today when none is asked.</summary>
    private static DateOnly? DayOf(string? text, DateOnly today)
    {
        if (string.IsNullOrEmpty(text))
        {
            return today;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            && AdminDays.Answers(day, day, today)
            ? day
            : null;
    }

    /// <param name="Mines">The session must have this many bombs; null: whatever the player picks.</param>
    /// <param name="Stake">…and exactly this stake; null: whatever they stake.</param>
    /// <param name="Gold">How many rocks of gold before the bomb — 0 blows the first one; null: the whole board, no bomb at all.</param>
    public sealed record SetDaoVangOrderRequest(long PlayerId, int? Mines, long? Stake, int? Gold, string? Note);

    public sealed record DaoVangOrderResponse(long Id);
}

/// <summary>Đào Vàng's admin block: its back-office service and endpoints.</summary>
internal sealed class DaoVangAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<DaoVangAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminDaoVangEndpoints();
}
