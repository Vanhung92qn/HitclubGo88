using System.Text.Json;
using Games.XiDach;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Xì Dách page, "Chỉnh cầu → Xì Hoàng Gia" (docs/THIET-KE-XI-HOANG-GIA.md §18), for each version of
/// <see cref="XiDachVariants.All"/> by its gid — Xì Hoàng Gia's is 422 (docs/cong/THIET-KE-XI-DACH-DOI-B.md §3.2):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/{id}/xidach-table</c> — the board: every public table and every solo table in use, each with its newest
///   round (the dealer's cards, the hands, the bets), its pending set result; the people; the newest set results; sixty settled rounds.
///   Needs a session.</item>
/// <item><c>GET /api/admin/games/{id}/xidach-day</c> — the business day so far (from 00:00 Asia/Ho_Chi_Minh, the business calendar): the
///   rounds real money was in, their totals, each gate's stake, the levers, each player's, the dealer's outcomes. Needs a session.</item>
/// <item><c>GET /api/admin/games/{id}/xidach-round/{gn}</c> — one round by its number, as the page opens it from the history: the dealer, every
///   hand with its result, the bets with their returns, the people, the moves; 404 when there is none (or P7b compacted it).</item>
/// <item><c>POST /api/admin/games/{id}/xidach-result</c> — {tableId, kind, points?, pair, note?}: the dealer's hand at the end of its turn
///   (Games.XiDach.HandKind: 0 a plain hand of <c>points</c> 15–21, 1 a bust, 3 a Ngũ Linh, 4 a Xì Dách, 5 a Xì Bàng) and its pair, for
///   the table's next deal. <c>DELETE …?table=</c> cancels the table's pending one.</item>
/// </list>
/// Writes need a superadmin and the CSRF token and are audited; a set is refused while public sign-up is open. Any game id that names no
/// version of Xì Dách is 404.
/// </summary>
public static class AdminXiDachEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/xidach-table";
    public const string ResultPath = "/api/admin/games/{id:int}/xidach-result";
    public const string DayPath = "/api/admin/games/{id:int}/xidach-day";
    public const string RoundPath = "/api/admin/games/{id:int}/xidach-round/{gn:long}";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminXiDachEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DayPath, DayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundPath, RoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, XiDachResultAdmin xiDach, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return XiDachVariants.Find(id) is { } variant
            ? Results.Content(await xiDach.TableAsync(variant.GameId, ct).ConfigureAwait(false), "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    // The business day so far: the rounds real money was in since its start, which the business calendar gives (CLAUDE.md rule 14).
    private static async Task<IResult> DayAsync(
        int id, HttpContext http, BackofficeAuth auth, XiDachResultAdmin xiDach, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (XiDachVariants.Find(id) is not { } variant)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await xiDach.DayAsync(variant.GameId, since, ct).ConfigureAwait(false), "application/json");
    }

    // One round by its number, as the page opens it from the history.
    private static async Task<IResult> RoundAsync(int id, long gn, HttpContext http, BackofficeAuth auth, XiDachResultAdmin xiDach, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var round = XiDachVariants.Find(id) is { } variant && gn >= 1 ? await xiDach.RoundAsync(variant.GameId, gn, ct).ConfigureAwait(false) : null;
        return round is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(round, "application/json");
    }

    private static async Task<IResult> SetResultAsync(int id, HttpContext http, BackofficeAuth auth, XiDachResultAdmin xiDach, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        var gameId = XiDachVariants.Of(id).GameId;
        SetXiDachResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetXiDachResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { TableId: { } tableId } || TargetOf(request) is not { } target || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await xiDach.SetAsync(gameId, tableId, target, session!.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return outcome.Result switch
        {
            XiDachResultSetResult.Ok => TypedResults.Ok(new XiDachResultResponse(outcome.Id!.Value)),
            XiDachResultSetResult.NoTable => AdminHttp.Error(StatusCodes.Status409Conflict, "table"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearResultAsync(int id, long? table, HttpContext http, BackofficeAuth auth, XiDachResultAdmin xiDach, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (table is not { } tableId)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var cleared = await xiDach.ClearAsync(XiDachVariants.Of(id).GameId, tableId, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(cleared));
    }

    /// <summary>A write's gate: a session, a superadmin, the CSRF token, the id of a version of Xì Dách. Null when it may go on.</summary>
    private static JsonHttpResult<AdminHttp.ErrorResponse>? Refuse(int id, HttpContext http, AdminSession? session)
    {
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

        return XiDachVariants.Find(id) is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : null;
    }

    /// <summary>The request as the game's rules take it (<see cref="DealerTarget.Of"/>): null for anything they refuse.</summary>
    private static DealerTarget? TargetOf(SetXiDachResultRequest request)
    {
        if (request is not { Kind: { } kind, Pair: { } pair } || !Enum.IsDefined((HandKind)kind))
        {
            return null;
        }

        try
        {
            return DealerTarget.Of((HandKind)kind, request.Points, pair);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public sealed record SetXiDachResultRequest(long? TableId, int? Kind, int? Points, bool? Pair, string? Note);

    public sealed record XiDachResultResponse(long Id);
}

/// <summary>Xì Dách Hoàng Gia's admin block: its back-office service and endpoints.</summary>
internal sealed class XiDachAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<XiDachResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminXiDachEndpoints();
}
