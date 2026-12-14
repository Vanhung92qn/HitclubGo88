using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;

namespace Platform.Admin;

/// <summary>
/// The games only some portals serve that this portal's hosts serve (<see cref="PortalGames"/>; the portals' lead, approving the M4 plan of Tài Xỉu MD5):
/// <list type="bullet">
/// <item><c>GET /api/admin/portal-games</c> — <c>{"games":[…]}</c>, canonical ids ascending, from the portal layer's one table the game
///   host composes them from. The panel shows such a game's page only when its id is here; the game's own routes still answer for
///   themselves when called straight.</item>
/// </list>
/// A read needs a session; nothing is written here.
/// </summary>
public static class AdminPortalGameEndpoints
{
    public const string Path = "/api/admin/portal-games";

    public static WebApplication MapAdminPortalGameEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, PortalGames games, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(new PortalGamesResponse(games.Ids), AdminHttp.Json);
    }

    /// <param name="Games">The canonical ids, ascending.</param>
    public sealed record PortalGamesResponse(IReadOnlyList<short> Games);
}
