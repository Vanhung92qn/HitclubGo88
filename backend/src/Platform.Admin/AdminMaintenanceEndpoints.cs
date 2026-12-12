using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// Hệ thống › Bảo trì (docs/THIET-KE-VONG-DOI-DU-LIEU.md §7.7, §7.8, step 15; the owner's alert channel, Q9):
/// <list type="bullet">
/// <item><c>GET /api/admin/maintenance</c> — <see cref="MaintenanceView"/>: the newest host reports of the nightly maintenance, the
///   database's size and growth, the newest compaction, reconciliation and retention runs, and what they warn of.</item>
/// </list>
/// A read needs a session; nothing is written here.
/// </summary>
public static class AdminMaintenanceEndpoints
{
    public const string Path = "/api/admin/maintenance";

    public static WebApplication MapAdminMaintenanceEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, MaintenanceAdmin maintenance, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Json(await maintenance.ReadAsync(ct).ConfigureAwait(false), AdminHttp.Json);
    }
}
