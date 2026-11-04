using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin's own section for the card games (docs/THIET-KE-ADMIN-GAME-BAI.md), read-only:
/// <list type="bullet">
/// <item><c>GET /api/admin/card-tables/overview</c> — every card game at a glance: now (tables, rounds in play, who sits), and
///   since 00:00 of the business day (Vietnam time) the rounds that ended, the rake and what the people and the bots took.</item>
/// <item><c>GET /api/admin/card-tables</c> — every open table: its round in play, if any, and every seat taken there.</item>
/// </list>
/// Each needs a session.
/// </summary>
public static class AdminCardTableEndpoints
{
    public const string OverviewPath = "/api/admin/card-tables/overview";
    public const string TablesPath = "/api/admin/card-tables";

    public static WebApplication MapAdminCardTableEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(OverviewPath, OverviewAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TablesPath, TablesAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> OverviewAsync(HttpContext http, BackofficeAuth auth, CardTablesAdmin cards, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var now = time.GetUtcNow();
        var since = calendar.StartOf(calendar.BusinessDayOf(now));
        var games = await cards.GlanceAsync(since, ct).ConfigureAwait(false);
        return TypedResults.Ok(new OverviewResponse(now, since, games));
    }

    private static async Task<IResult> TablesAsync(HttpContext http, BackofficeAuth auth, CardTablesAdmin cards, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var tables = await cards.OpenTablesAsync(ct).ConfigureAwait(false);
        return TypedResults.Ok(new TablesResponse(time.GetUtcNow(), tables));
    }

    /// <summary>The games at a glance, the moment of the read, and the business day's start the "today" numbers count from.</summary>
    public sealed record OverviewResponse(DateTimeOffset At, DateTimeOffset Since, IReadOnlyList<CardGameGlance> Games);

    /// <summary>Every open table, and the moment of the read.</summary>
    public sealed record TablesResponse(DateTimeOffset At, IReadOnlyList<CardOpenTable> Tables);
}
