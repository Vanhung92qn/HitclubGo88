using Games.TaiXiu.Md5;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Tài Xỉu MD5 board (V770; the owner, 2026-12-17: the house pays the game out of its capital, no fund) — for the game
/// where this portal's hosts serve it (<see cref="PortalGames"/>; docs/cong/README.md §6): any other game, or a portal that does not
/// serve it, is 404 here, whatever the page shows.
/// <list type="bullet">
/// <item><c>GET /api/admin/games/{id}/taixiu-md5</c> — the live round's sid, md5 and book (what Tài and Xỉu would return, its reserve
///   and stakes; never its drawn dice), and what the house won over the settled rounds of the business day and of the seven business
///   days to today. Needs a session; read-only.</item>
/// </list>
/// </summary>
public static class AdminTaiXiuMd5Endpoints
{
    public const string BoardPath = "/api/admin/games/{id:int}/taixiu-md5";

    /// <summary>The business days the "seven days" of the board counts, today among them.</summary>
    public const int WeekDays = 7;

    public static WebApplication MapAdminTaiXiuMd5Endpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(
        int id, HttpContext http, BackofficeAuth auth, PortalGames games, TaiXiuMd5Admin md5, BusinessCalendar calendar, TimeProvider time,
        CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != TaiXiuMd5Game.GameId || !games.Serves(TaiXiuMd5Game.GameId))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var today = AdminDays.Today(calendar, time);
        var board = await md5.BoardAsync(
                TaiXiuMd5Game.GameId, calendar.StartOf(today), calendar.StartOf(today.AddDays(1 - WeekDays)), ct)
            .ConfigureAwait(false);
        return Results.Content(board, "application/json");
    }
}
