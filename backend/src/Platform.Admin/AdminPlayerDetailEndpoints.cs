using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin's player detail page, part A (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2) — reads, each needing a session:
/// <list type="bullet">
/// <item><c>GET /api/admin/players/{id}/detail</c> — one snapshot: the profile, the money outside the rounds, the seats held, the nets of
///   today and this week by game, the lifetime by game. 404 when there is no such player.</item>
/// <item><c>GET /api/admin/players/{id}/statement?before=&amp;limit=</c> — the main account's entries, newest first, before an account
///   sequence number.</item>
/// <item><c>GET …/logins?before=&amp;limit=</c> — the logins, newest first, before a login id.</item>
/// <item><c>GET …/mail?before=&amp;limit=</c> — the mail in the box, newest first, before a mail id.</item>
/// <item><c>GET …/giftcodes?before=&amp;limit=</c> — the giftcodes taken (a superadmin's: a code is coins, as the giftcode page's uses).</item>
/// <item><c>GET …/audit?before=&amp;limit=</c> — the admins' acts on the player, newest first.</item>
/// </list>
/// The full number and email, the addresses and the devices are a superadmin's (the owner, 2026-11-27): <see cref="PlayerDetailAdmin"/>
/// masks or drops them for anyone else. The money orders, the phone and its unlink stay at <see cref="AdminPlayerEndpoints"/>.
/// </summary>
public static class AdminPlayerDetailEndpoints
{
    public const string DetailPath = "/api/admin/players/{id:long}/detail";
    public const string StatementPath = "/api/admin/players/{id:long}/statement";
    public const string LoginsPath = "/api/admin/players/{id:long}/logins";
    public const string MailPath = "/api/admin/players/{id:long}/mail";
    public const string GiftcodesPath = "/api/admin/players/{id:long}/giftcodes";
    public const string AuditPath = "/api/admin/players/{id:long}/audit";

    public static WebApplication MapAdminPlayerDetailEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(DetailPath, DetailAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(StatementPath, StatementAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(LoginsPath, LoginsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(MailPath, MailAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(GiftcodesPath, GiftcodesAsync).Access(AdminLevel.SuperadminRead).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AuditPath, AuditAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> DetailAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDetailAdmin players, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is not { } session)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return await players.DetailAsync(id, session.Principal.IsSuperadmin, ct).ConfigureAwait(false) is { } detail
            ? Json(detail)
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> StatementAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDetailAdmin players, CancellationToken ct) =>
        await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : Json(await players.StatementAsync(id, Before(http), Limit(http), ct).ConfigureAwait(false));

    private static async Task<IResult> LoginsAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDetailAdmin players, CancellationToken ct) =>
        await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is not { } session
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : Json(await players.LoginsAsync(id, Before(http), Limit(http), session.Principal.IsSuperadmin, ct).ConfigureAwait(false));

    private static async Task<IResult> MailAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDetailAdmin players, CancellationToken ct) =>
        await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : Json(await players.MailAsync(id, Before(http), Limit(http), ct).ConfigureAwait(false));

    private static async Task<IResult> GiftcodesAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDetailAdmin players, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is not { } session)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return session.Principal.IsSuperadmin
            ? Json(await players.GiftcodesAsync(id, Before(http), Limit(http), ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
    }

    private static async Task<IResult> AuditAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDetailAdmin players, CancellationToken ct) =>
        await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is not { } session
            ? AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated")
            : Json(await players.AuditAsync(id, Before(http), Limit(http), session.Principal.IsSuperadmin, ct).ConfigureAwait(false));

    private static IResult Json(JsonNode node) => Results.Content(node.ToJsonString(), "application/json");

    private static long? Before(HttpContext http) =>
        long.TryParse(http.Request.Query["before"], NumberStyles.None, CultureInfo.InvariantCulture, out var before) ? before : null;

    private static int Limit(HttpContext http) =>
        int.TryParse(http.Request.Query["limit"], NumberStyles.None, CultureInfo.InvariantCulture, out var limit) ? limit : PlayerDetailAdmin.DefaultPage;
}
