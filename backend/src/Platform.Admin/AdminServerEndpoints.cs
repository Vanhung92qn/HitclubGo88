using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// Hệ thống › Máy chủ (docs/THIET-KE-VONG-DOI-DU-LIEU.md §15; the owner, 2026-11-27):
/// <list type="bullet">
/// <item><c>GET /api/admin/server?range=hour|day|week</c> — <see cref="ServerView"/>: the machine's newest sample (CPU, memory, swap, load,
///   network, disk I/O, every container, the busiest processes), the charts of the range, and what they warn of. No range: the hour.</item>
/// </list>
/// A read needs a session; nothing is written here.
/// </summary>
public static class AdminServerEndpoints
{
    public const string Path = "/api/admin/server";

    public static WebApplication MapAdminServerEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(Path, ReadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(HttpContext http, BackofficeAuth auth, ServerAdmin server, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (ServerRange.Of(http.Request.Query["range"].ToString()) is not { } range)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_range", "range is hour, day or week");
        }

        return Results.Json(await server.ReadAsync(range, ct).ConfigureAwait(false), AdminHttp.Json);
    }
}
