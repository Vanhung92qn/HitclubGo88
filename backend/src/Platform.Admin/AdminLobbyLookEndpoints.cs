using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;
using Platform.Infrastructure.Lobby;

namespace Platform.Admin;

/// <summary>
/// How the lobby is dressed and where its support menu leads, at the admin panel ("Mùa &amp; link sảnh", V830; the owner, 2026-12-26): the
/// Api puts both in the profile a page loads, so a change reaches a player at their next load — nothing to deploy, nothing to build.
/// <list type="bullet">
/// <item><c>GET /api/admin/lobby/look</c> — <c>{"pictures", "mostHotlines", "look": {…}}</c>: the folder of its own client's pictures of the
///   seasons (public/season/) and the look as set (<see cref="LobbyLookAdmin.ReadAsync"/>).</item>
/// <item><c>POST /api/admin/lobby/season</c> {season} — 0..7, the clients' own numbers; 400 <c>bad_season</c>.</item>
/// <item><c>POST /api/admin/lobby/links</c> {liveChatUrl?, hotlines?, telegramUrl?, facebookUrl?} — "" unsets one; 400 with the refused
///   one's code (<see cref="LobbyLookAdmin.SetLinksAsync"/>).</item>
/// </list>
/// A write needs a session, a superadmin and the CSRF token, and is audited; the read needs a session.
/// </summary>
public static class AdminLobbyLookEndpoints
{
    public static WebApplication MapAdminLobbyLookEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var pictures = ClientPictures.FolderOf(app.Configuration);
        app.MapGet("/api/admin/lobby/look", (HttpContext http, BackofficeAuth auth, LobbyLookAdmin look, CancellationToken ct) => ReadAsync(pictures, http, auth, look, ct))
            .Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/season", SetSeasonAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/links", SetLinksAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ReadAsync(string pictures, HttpContext http, BackofficeAuth auth, LobbyLookAdmin look, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var now = await look.ReadAsync(ct).ConfigureAwait(false);
        return Results.Content($"{{\"pictures\":\"{pictures}\",\"mostHotlines\":{LobbyLookRules.MostHotlines},\"look\":{now}}}", "application/json");
    }

    private static async Task<IResult> SetSeasonAsync(HttpContext http, BackofficeAuth auth, LobbyLookAdmin look, CancellationToken ct)
    {
        var (writer, denied) = await WriterAsync(http, auth, ct).ConfigureAwait(false);
        if (writer is null)
        {
            return denied!;
        }

        return await BodyAsync<SeasonRequest>(http, ct).ConfigureAwait(false) is not { } request
            ? AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request")
            : Answer(await look.SetSeasonAsync(
                request.Season, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetLinksAsync(HttpContext http, BackofficeAuth auth, LobbyLookAdmin look, CancellationToken ct)
    {
        var (writer, denied) = await WriterAsync(http, auth, ct).ConfigureAwait(false);
        if (writer is null)
        {
            return denied!;
        }

        return await BodyAsync<LinksRequest>(http, ct).ConfigureAwait(false) is not { } request
            ? AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request")
            : Answer(await look.SetLinksAsync(
                request.LiveChatUrl, request.Hotlines, request.TelegramUrl, request.FacebookUrl, writer.Principal.UserId, writer.Principal.Username,
                http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static IResult Answer(string? refused) =>
        refused is null ? Results.Json(new { ok = true }, AdminHttp.Json) : AdminHttp.Error(StatusCodes.Status400BadRequest, refused);

    private static async Task<(AdminSession? Writer, IResult? Denied)> WriterAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        return session is null ? (null, AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"))
            : !session.Principal.IsSuperadmin ? (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"))
            : !AdminHttp.CsrfOk(http, session) ? (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"))
            : (session, null);
    }

    // The body, read only once the caller may write; null when it is not one.
    private static async Task<T?> BodyAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <param name="Season">The clients' ThemeType, 0..7.</param>
    public sealed record SeasonRequest(int Season);

    /// <param name="Hotlines">One a line, or separated by commas.</param>
    public sealed record LinksRequest(string? LiveChatUrl, string? Hotlines, string? TelegramUrl, string? FacebookUrl);
}
