using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Cờ Úp page, "Chỉnh cầu → Cờ Úp" (gid 402; docs/THIET-KE-CO-UP.md §11.2):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/402/coup-table</c> — the board: every open table with its seats and its live round (every piece of it, the
///   face-down ones as what they really are — Q18), the bias, the bots' settings, the orders, the last sixty rounds, the business day and
///   each player's part. Needs a session.</item>
/// <item><c>GET …/coup-round?round=</c> — one round in full: the opening, every move and the board after it. Needs a session.</item>
/// <item><c>GET …/coup-day</c> — the business day: totals and each end reason, the money, every ended round with its levers, every
///   player. Needs a session.</item>
/// </list>
/// The writes are in AdminCoUpEndpoints.Write.cs. Any other game id is 404: the page is Cờ Úp's alone.
/// </summary>
public static partial class AdminCoUpEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/coup-table";
    public const string RoundPath = "/api/admin/games/{id:int}/coup-round";
    public const string DayPath = "/api/admin/games/{id:int}/coup-day";

    public static WebApplication MapAdminCoUpEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundPath, RoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DayPath, DayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app.MapAdminCoUpWrites();
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != CoUpAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await coup.BoardAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> DayAsync(int id, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != CoUpAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await coup.DayAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> RoundAsync(int id, long? round, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != CoUpAdmin.GameId || round is not { } roundId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return await coup.RoundAsync(roundId, ct).ConfigureAwait(false) is { } body
            ? Results.Content(body, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }
}

/// <summary>Cờ Úp's admin block: its back-office service and endpoints (this file and AdminCoUpEndpoints.Write.cs).</summary>
internal sealed class CoUpAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<CoUpAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminCoUpEndpoints();
}
