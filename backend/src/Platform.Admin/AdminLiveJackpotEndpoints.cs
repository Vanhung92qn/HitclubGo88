using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's pages "Hũ Tài Xỉu Live" (2305) and "Hũ Xóc Đĩa Live" (2306), the gen-B Live tables' own jackpots (docs/THIET-KE-HU.md
/// §13.10): <c>GET /api/admin/games/{id}/live-jackpot-table</c>, the board. Needs a session. The result is the dealer's: there is none to
/// set; the pop is the shell's (<c>/api/admin/games/{id}/jackpot-pop</c>, gates 1..2 and 1..7). Any other game id is 404.
/// </summary>
public static class AdminLiveJackpotEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/live-jackpot-table";

    public static WebApplication MapAdminLiveJackpotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, LiveJackpotAdmin live, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return LiveJackpotAdmin.Gates(id) == 0
            ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found")
            : Results.Content(await live.TableAsync((short)id, ct).ConfigureAwait(false), "application/json");
    }
}

/// <summary>The gen-B Live tables' jackpots' admin block: their board's service and endpoint.</summary>
internal sealed class LiveJackpotAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<LiveJackpotAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminLiveJackpotEndpoints();
}
