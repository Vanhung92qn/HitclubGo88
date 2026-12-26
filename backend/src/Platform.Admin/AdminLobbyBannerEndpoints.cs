using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Lobby;

namespace Platform.Admin;

/// <summary>
/// The lobby's banners and customer-care links at the admin panel ("Banner &amp; CSKH", V530, V531; the owner 2026-11-27). The admin host
/// writes through SECURITY DEFINER functions with an audit row; the Api reads the tables and serves the players — nothing to deploy, nothing
/// to build.
/// <list type="bullet">
/// <item><c>GET /api/admin/lobby/banners</c> — the banners (no bytes), the links, and the rules the page shows (sizes, the lobby's games).</item>
/// <item><c>POST /api/admin/lobby/banners</c> — the body IS the picture (PNG or JPEG, at most 2 MB): a banner added at the end, off. 200 {id};
///   400 {code} when the picture cannot be one; 409 when there are 10.</item>
/// <item><c>POST /api/admin/lobby/banners/{id}/image</c> — the body is a new picture. 200/400/404.</item>
/// <item><c>POST /api/admin/lobby/banners/{id}/tap</c> {tap, argument?, enabled, startsAt?, endsAt?} — what a tap does on the generation-B
///   wire (V831), on/off, window. The page of this line sends this one.</item>
/// <item><c>POST /api/admin/lobby/banners/{id}/update</c> {action, link?, gameId?, enabled, startsAt?, endsAt?} — the same on Sunwin's wire,
///   which no portal of this line serves: left in place, no page here sends it.</item>
/// <item><c>POST /api/admin/lobby/banners/{id}/move</c> {up} · <c>POST /api/admin/lobby/banners/{id}/delete</c> — either list's row: a move
///   walks the row's own list (V834), a delete names one row.</item>
/// <item><c>POST /api/admin/lobby/events?title=…</c> — the body IS the picture: an event of the lobby's event popup added at the end, off,
///   with a dead button (V834). 200 {id}; 400 {code} for the picture or the line; 409 when there are 10.</item>
/// <item><c>POST /api/admin/lobby/events/{id}/image</c> — a new picture, the popup's frame at the most. 200/400/404 (a banner's id is 404).</item>
/// <item><c>POST /api/admin/lobby/events/{id}/update</c> {title, tap, argument?, enabled, startsAt?, endsAt?} — the line, what the button
///   opens, on/off, window.</item>
/// <item><c>GET /api/admin/lobby/banners/{id}/image</c> — the picture, for the page's preview (the admin site's CSP shows its own origin's only).</item>
/// <item><c>POST /api/admin/lobby/support</c> {chatUrl?, vipChatUrl?} — the live-chat button's links; "" unsets one.</item>
/// </list>
/// Every write needs a session, a superadmin and the CSRF token, and is audited; every read needs a session.
/// </summary>
public static class AdminLobbyBannerEndpoints
{
    private const string DeniedKey = "lobbybanner.denied";

    public static WebApplication MapAdminLobbyBannerEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/admin/lobby/banners", ListAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/banners", AddAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/lobby/banners/{id:long}/image", ImageAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/banners/{id:long}/image", SetImageAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/banners/{id:long}/tap", SetTapAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/banners/{id:long}/update", UpdateAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/banners/{id:long}/move", MoveAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/banners/{id:long}/delete", DeleteAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/events", AddEventAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/events/{id:long}/image", SetEventImageAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/events/{id:long}/update", SetEventAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/lobby/support", SetSupportAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ListAsync(HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var list = await banners.ListAsync(ct).ConfigureAwait(false);
        var support = await banners.SupportAsync(ct).ConfigureAwait(false);
        var rules = System.Text.Json.JsonSerializer.Serialize(new
        {
            mostBanners = LobbyBannerAdmin.MostBanners,
            mostShown = LobbyBannerAdmin.MostShown,
            mostBytes = BannerImages.MostBytes,
            heavyBytes = BannerImages.HeavyBytes,
            leastSide = BannerImages.LeastSide,
            mostSide = BannerImages.MostSide,
            frameWidth = BannerImages.FrameWidth,
            frameHeight = BannerImages.FrameHeight,
            suggestedWidth = BannerImages.SuggestedWidth,
            suggestedHeight = BannerImages.SuggestedHeight,
            framePercent = BannerImages.FramePercent,
            mostLinkLength = BannerCommands.MostLinkLength,
            // The event popup's (V834): its own cap, its frame — a picture is drawn at its own pixels there, never stretched — its line's
            // length, and the taps its button knows.
            mostEvents = LobbyBannerAdmin.MostEvents,
            mostTitleLength = LobbyBannerAdmin.MostTitleLength,
            eventWidth = BannerImages.EventWidth,
            eventHeight = BannerImages.EventHeight,
            eventTaps = BannerTapTargets.EventTaps.Select(tap => (short)tap).Order().ToArray(),
            // The generation-B wire's (V831): the lobby tiles a tap may open and the settings its popup scrolls to.
            lobbyTiles = BannerTapTargets.Tiles.Order(StringComparer.Ordinal).ToArray(),
            settingKeys = BannerTapTargets.Settings.Order(StringComparer.Ordinal).ToArray(),
            // Sunwin's, which no page of this line reads: left for its own.
            lobbyGames = BannerCommands.LobbyGames.Order().ToArray(),
        });
        return Results.Content($"{{\"rules\":{rules},\"support\":{support},\"banners\":{list}}}", "application/json");
    }

    private static async Task<IResult> ImageAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (await banners.ImageAsync(id, ct).ConfigureAwait(false) is not { } image)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        // The page names the picture by its hash (?h=…): a new picture is a new URL, so the browser may keep this one.
        http.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(image.Bytes, image.MediaType);
    }

    private static async Task<IResult> AddAsync(HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await PictureAsync(http, ct).ConfigureAwait(false) is not { } picture)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "too_large");
        }

        return Changed(await banners.AddAsync(picture, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetImageAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await PictureAsync(http, ct).ConfigureAwait(false) is not { } picture)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "too_large");
        }

        return Changed(await banners.SetImageAsync(id, picture, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> AddEventAsync(HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        // The body is the picture, so the line comes in the query string.
        var title = http.Request.Query["title"].ToString();
        if (await PictureAsync(http, ct).ConfigureAwait(false) is not { } picture)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "too_large");
        }

        return Changed(await banners.AddEventAsync(picture, title, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetEventImageAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await PictureAsync(http, ct).ConfigureAwait(false) is not { } picture)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "too_large");
        }

        return Changed(await banners.SetEventImageAsync(id, picture, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetEventAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<EventUpdateRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // "" is no argument: the page clears a field rather than removing it.
        var argument = string.IsNullOrWhiteSpace(request.Argument) ? null : request.Argument.Trim();
        var settings = new LobbyEventSettings(request.Title ?? "", (BannerTap)request.Tap, argument, request.Enabled, request.StartsAt, request.EndsAt);
        return Changed(await banners.SetEventAsync(id, settings, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> UpdateAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<BannerUpdateRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var settings = new LobbyBannerSettings((BannerAction)request.Action, request.Link, request.GameId, request.Enabled, request.StartsAt, request.EndsAt);
        return Changed(await banners.UpdateAsync(id, settings, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetTapAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<BannerTapRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // "" is no argument: the page clears a field rather than removing it.
        var argument = string.IsNullOrWhiteSpace(request.Argument) ? null : request.Argument.Trim();
        var settings = new LobbyBannerTapSettings((BannerTap)request.Tap, argument, request.Enabled, request.StartsAt, request.EndsAt);
        return Changed(await banners.SetTapAsync(id, settings, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> MoveAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<BannerMoveRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Changed(await banners.MoveAsync(id, request.Up, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> DeleteAsync(long id, HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        return Changed(await banners.DeleteAsync(id, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetSupportAsync(HttpContext http, BackofficeAuth auth, LobbyBannerAdmin banners, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<SupportRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Changed(await banners.SetSupportAsync(
            request.ChatUrl, request.VipChatUrl, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    // A change's outcome as HTTP: done, with the banner's id (200); no such banner (404); a refusal's code (400); the list full (409).
    private static IResult Changed(LobbyBannerResult result) => result.Outcome switch
    {
        LobbyBannerOutcome.Done => TypedResults.Json(new BannerResponse(result.Id ?? 0), AdminHttp.Json),
        LobbyBannerOutcome.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
        LobbyBannerOutcome.Refused => AdminHttp.Error(StatusCodes.Status400BadRequest, result.Reason ?? "bad_request"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "full"),
    };

    // The request's body, read to at most one byte past the ceiling: null when it is larger (nothing more is read).
    private static async Task<byte[]?> PictureAsync(HttpContext http, CancellationToken ct)
    {
        var buffer = new byte[BannerImages.MostBytes + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await http.Request.Body.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return buffer[..read];
            }

            read += n;
        }

        return null;
    }

    private static async Task<AdminSession?> WriterAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null || !session.Principal.IsSuperadmin || !AdminHttp.CsrfOk(http, session))
        {
            http.Items[DeniedKey] = session is null ? "unauthenticated" : !session.Principal.IsSuperadmin ? "forbidden" : "csrf";
            return null;
        }

        return session;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse> Denied(HttpContext http) => (http.Items[DeniedKey] as string) switch
    {
        "unauthenticated" => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
        "csrf" => AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"),
        _ => AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"),
    };

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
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

    public sealed record BannerUpdateRequest(short Action, string? Link, int? GameId, bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

    public sealed record BannerTapRequest(short Tap, string? Argument, bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

    public sealed record EventUpdateRequest(string? Title, short Tap, string? Argument, bool Enabled, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);

    public sealed record BannerMoveRequest(bool Up);

    public sealed record SupportRequest(string? ChatUrl, string? VipChatUrl);

    public sealed record BannerResponse(long Id);
}
