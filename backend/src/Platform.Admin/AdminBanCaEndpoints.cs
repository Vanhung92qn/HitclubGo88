using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Bắn Cá page (docs/THIET-KE-BAN-CA.md §11):
/// <list type="bullet">
/// <item><c>GET /api/admin/ban-ca</c> — the board: rooms and jackpots, the auto-lose dial, the orders, the open desks and their seats,
///   the people's day by room, the latest pops. Needs a session.</item>
/// <item><c>POST /api/admin/ban-ca/rtp</c> — a room's return, in parts of ten thousand.</item>
/// <item><c>POST /api/admin/ban-ca/pop</c> — an order that a player pop a room's jackpot at its next pop. <c>DELETE</c> cancels it.</item>
/// <item><c>POST /api/admin/ban-ca/virtual</c> — a jackpot room's virtual pops on or off (V347, docs §12.3); off is a brake.</item>
/// <item>An order, its cancel and the virtual pops name the jackpot by <c>pot</c> too (V605, step P4d): 0 or none the room's one jackpot,
///   79 the golden god's, 39 the silver god's (Hải Thần's room 4); another value is 400 <c>bad_request</c>.</item>
/// <item><c>POST /api/admin/ban-ca/bots</c> — the guests on with at most N a desk (0–3), or off (V349, docs §12.2); off is a brake.</item>
/// <item>The section's reads (V348, V349, docs §11.2): <c>GET …/day</c> (the business day of now), <c>GET …/sessions?from&amp;to&amp;room&amp;q
///   &amp;offset&amp;limit</c>, <c>GET …/sessions/{id}</c>, <c>GET …/stats?from&amp;to</c>, <c>GET …/players?from&amp;to&amp;q&amp;offset&amp;limit</c>
///   — business days <c>yyyy-MM-dd</c>, today when none is given, none before the oldest the compaction leaves whole
///   (<see cref="AdminDays"/>). Need a session.</item>
/// </list>
/// The auto-lose dial is the shared one (the "Auto thua" page). Writes need a superadmin and the CSRF token, are audited, and are
/// refused while public sign-up is open — but for cancelling a pop order, a brake.
/// <para>
/// Every route is of ONE version, named by the query's <c>game</c> (400 Thiềm Thừ, 2400 Hải Thần; V591): REQUIRED — absent or not a
/// version of Bắn Cá is 400 <c>bad_request</c>, never a default, so that a page or a call that forgot it cannot move Sunwin's levers
/// unseen. A lever on a room the version does not have — or, for an order and the virtual pops, on a jackpot the room does not have: pot 0
/// in Hải Thần's room 4, whose two are its gods' (V605), or a god's pot in any other room — is 404 <c>no_room</c>, never a quiet "nothing".
/// </para>
/// </summary>
public static class AdminBanCaEndpoints
{
    public const string BoardPath = "/api/admin/ban-ca";
    public const string RtpPath = "/api/admin/ban-ca/rtp";
    public const string PopPath = "/api/admin/ban-ca/pop";
    public const string VirtualPath = "/api/admin/ban-ca/virtual";
    public const string BotsPath = "/api/admin/ban-ca/bots";
    public const string DayPath = "/api/admin/ban-ca/day";
    public const string SessionsPath = "/api/admin/ban-ca/sessions";
    public const string StatsPath = "/api/admin/ban-ca/stats";
    public const string PlayersPath = "/api/admin/ban-ca/players";

    /// <summary>The longest page of sessions or players.</summary>
    private const int MostPage = 100;

    /// <summary>A room's return the page may set: never under half (the frog's stages need their share, GoldenFrog.StageShare), never over the bet.</summary>
    private const int LeastRtp = 5_000;

    private const int MostRtp = 10_000;

    private const int MaxNoteLength = 200;

    public static WebApplication MapAdminBanCaEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RtpPath, SetRtpAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(PopPath, OrderPopAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(PopPath, CancelPopAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(VirtualPath, SetVirtualAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BotsPath, SetBotsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DayPath, DayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SessionsPath, SessionsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SessionsPath + "/{id:long}", SessionAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(StatsPath, StatsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PlayersPath, PlayersAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await admin.BoardAsync(game, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetRtpAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        RtpRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<RtpRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Room: 1 or 3 or 4, RtpBp: >= LeastRtp and <= MostRtp })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetRtpAsync(game, (short)request.Room.Value, request.RtpBp.Value, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderPopAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        PopRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<PopRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Room: 3 or 4, PlayerId: > 0 } || request.Note is { Length: > MaxNoteLength } || PotOf(request.Pot) is not { } pot)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.OrderPopAsync(
            game, (short)request.Room.Value, pot, request.PlayerId.Value, request.Note, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelPopAsync(int room, int? pot, HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (room is not (3 or 4) || PotOf(pot) is not { } jackpot)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.CancelPopAsync(game, (short)room, jackpot, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetVirtualAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        VirtualRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<VirtualRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Room: 3 or 4, Enabled: not null } || PotOf(request.Pot) is not { } pot)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetVirtualAsync(
            game, (short)request.Room.Value, pot, request.Enabled.Value, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetBotsAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        BotsRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<BotsRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { Enabled: not null, MostPerDesk: >= 0 and <= 3 })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetBotsAsync(
            game, request.Enabled.Value, request.MostPerDesk.Value, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> DayAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await admin.DayAsync(game, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SessionsAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (GameOf(http) is not { } game || RangeOf(http, admin.Today) is not { } range || RoomOf(http) is not { } room || SearchOf(http) is not { } search)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var (offset, limit) = PageOf(http);
        return Results.Content(
            await admin.SessionsAsync(game, range.From, range.To, room.Value, search.Value, offset, limit, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SessionAsync(long id, HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (GameOf(http) is not { } game)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await admin.SessionAsync(game, id, ct).ConfigureAwait(false) is { } found
            ? Results.Content(found, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> StatsAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return GameOf(http) is { } game && RangeOf(http, admin.Today) is { } range
            ? Results.Content(await admin.StatsAsync(game, range.From, range.To, ct).ConfigureAwait(false), "application/json")
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> PlayersAsync(HttpContext http, BackofficeAuth auth, BanCaAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (GameOf(http) is not { } game || RangeOf(http, admin.Today) is not { } range || SearchOf(http) is not { } search)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var (offset, limit) = PageOf(http);
        return Results.Content(await admin.PlayersAsync(game, range.From, range.To, search.Value, offset, limit, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>The version of the query's <c>game</c>: null when it is absent, does not read, or names no version of Bắn Cá (no default).</summary>
    private static short? GameOf(HttpContext http) =>
        short.TryParse(http.Request.Query["game"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var game) && BanCaAdmin.Knows(game)
            ? game
            : null;

    /// <summary>The business days of the query: today when neither is given; null when a date does not read, or the range is not one.</summary>
    private static (DateOnly From, DateOnly To)? RangeOf(HttpContext http, DateOnly today)
    {
        var query = http.Request.Query;
        if (string.IsNullOrEmpty(query["from"]) && string.IsNullOrEmpty(query["to"]))
        {
            return (today, today);
        }

        if (!DateOnly.TryParseExact(query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || !AdminDays.Answers(from, to, today))
        {
            return null;
        }

        return (from, to);
    }

    /// <summary>The room of the query: none (every one), 1, 3 or 4; null when it names another.</summary>
    private static Optional<short?>? RoomOf(HttpContext http)
    {
        var text = http.Request.Query["room"].ToString();
        if (text.Length == 0)
        {
            return new Optional<short?>(null);
        }

        return short.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var room) && room is 1 or 3 or 4
            ? new Optional<short?>(room)
            : null;
    }

    /// <summary>The search of the query (a name or a number), trimmed: none, or at most 64 characters; null when longer.</summary>
    private static Optional<string?>? SearchOf(HttpContext http)
    {
        var text = http.Request.Query["q"].ToString().Trim();
        return text.Length switch
        {
            0 => new Optional<string?>(null),
            > 64 => null,
            _ => new Optional<string?>(text),
        };
    }

    private static (int Offset, int Limit) PageOf(HttpContext http)
    {
        var query = http.Request.Query;
        var offset = int.TryParse(query["offset"], NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? Math.Min(o, 1_000_000) : 0;
        var limit = int.TryParse(query["limit"], NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? Math.Clamp(l, 1, MostPage) : 25;
        return (offset, limit);
    }

    /// <summary>A value read from a query that may be absent: present and null are told apart from a value that does not read.</summary>
    private readonly record struct Optional<T>(T Value);

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse>? Refuse(HttpContext http, AdminSession? session)
    {
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        return AdminHttp.CsrfOk(http, session) ? null : AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
    }

    /// <summary>The jackpot a lever names (V605): none or 0 the room's one, 79 the golden god's, 39 the silver god's; null for any other value.</summary>
    private static BanCaPot? PotOf(int? pot) => pot switch
    {
        null or (int)BanCaPot.Room => BanCaPot.Room,
        (int)BanCaPot.Golden => BanCaPot.Golden,
        (int)BanCaPot.Silver => BanCaPot.Silver,
        _ => null,
    };

    private static IResult Answer(BanCaAdminResult result) => result switch
    {
        BanCaAdminResult.Ok => TypedResults.Ok(new AnswerOk(true)),
        BanCaAdminResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        BanCaAdminResult.NoRoom => AdminHttp.Error(StatusCodes.Status404NotFound, "no_room"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "nothing"),
    };

    public sealed record RtpRequest(int? Room, int? RtpBp);

    public sealed record PopRequest(int? Room, long? PlayerId, string? Note, int? Pot = null);

    public sealed record VirtualRequest(int? Room, bool? Enabled, int? Pot = null);

    public sealed record BotsRequest(bool? Enabled, int? MostPerDesk);

    public sealed record AnswerOk(bool Ok);
}

/// <summary>Bắn Cá's admin block: its back-office service and endpoints.</summary>
internal sealed class BanCaAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<BanCaAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminBanCaEndpoints();
}
