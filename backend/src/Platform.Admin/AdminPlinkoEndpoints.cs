using System.Globalization;
using System.Text.Json;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Plinko page, "Chỉnh cầu → Plinko" (608, the Hitclub and Go88 vgs_270; docs/cong/go88/HOP-DONG-PLINKO.md §15):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/608/plinko-board?from=&amp;to=</c> — the board over those business days: the switch, the auto-lose
///   dial, the five jackpots, what the game kept day by day, the newest drops, the orders waiting, the span's players. Needs a
///   session.</item>
/// <item><c>POST …/plinko-order</c> {username, steps[], stake?} — where every ball of that player's next drop falls, as distances
///   from the middle bin; <c>DELETE …/plinko-order?username=</c> cancels it.</item>
/// <item><c>POST …/plinko-pop</c> {username, stake, balls} — the same order, made to pop that bet level's jackpot: every ball in the
///   middle bin, which fills the Spin Bonus bar, which earns the wheel, whose BONUS slice opens the mini game the jackpot lives in.</item>
/// <item><c>POST …/plinko-auto-lose</c> {bp} — parts of ten thousand of the drops whose balls come only from the losing bins. The Auto
///   thua page alone writes it (AutoLose.tsx), as it does the mini slots'.</item>
/// </list>
/// Reads for a session, writes for a superadmin with its CSRF token; audited in <see cref="PlinkoAdmin"/>, and a write that changes an
/// outcome is refused with 409 <c>disabled</c> while public sign-up is open. The game's switch is the shell's
/// (<c>/api/admin/games/608/switch</c>). Any other game id is 404: the page is Plinko's alone.
/// </summary>
public static class AdminPlinkoEndpoints
{
    public const string BoardPath = "/api/admin/games/{id:int}/plinko-board";
    public const string OrderPath = "/api/admin/games/{id:int}/plinko-order";
    public const string PopPath = "/api/admin/games/{id:int}/plinko-pop";
    public const string AutoLosePath = "/api/admin/games/{id:int}/plinko-auto-lose";

    public static WebApplication MapAdminPlinkoEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(OrderPath, OrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(OrderPath, CancelOrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(PopPath, PopAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AutoLosePath, SetAutoLoseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(
        int id, HttpContext http, BackofficeAuth auth, PlinkoAdmin plinko, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != PlinkoAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!DateOnly.TryParseExact(http.Request.Query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(http.Request.Query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || !AdminDays.Answers(from, to, AdminDays.Today(calendar, time)))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return TypedResults.Ok(await plinko.BoardAsync(from, to, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderAsync(int id, HttpContext http, BackofficeAuth auth, PlinkoAdmin plinko, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<OrderRequest>(http, ct).ConfigureAwait(false);
        if (request?.Steps is not { } steps || string.IsNullOrWhiteSpace(request.Username))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await plinko.OrderAsync(
            request.Username.Trim(), steps, request.Stake, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false));
    }

    private static async Task<IResult> PopAsync(int id, HttpContext http, BackofficeAuth auth, PlinkoAdmin plinko, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<PopRequest>(http, ct).ConfigureAwait(false);
        if (request is null || string.IsNullOrWhiteSpace(request.Username) || request.Stake is not { } stake || request.Balls is not { } balls)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await plinko.PopAsync(
            request.Username.Trim(), stake, balls, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false));
    }

    private static async Task<IResult> CancelOrderAsync(int id, HttpContext http, BackofficeAuth auth, PlinkoAdmin plinko, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var username = http.Request.Query["username"].ToString();
        if (string.IsNullOrWhiteSpace(username))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await plinko.CancelOrderAsync(username.Trim(), session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? Results.NoContent()
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> SetAutoLoseAsync(int id, HttpContext http, BackofficeAuth auth, PlinkoAdmin plinko, CancellationToken ct)
    {
        var (session, refused) = await WriterAsync(id, http, auth, ct).ConfigureAwait(false);
        if (refused is not null)
        {
            return refused;
        }

        var request = await ReadAsync<AutoLoseRequest>(http, ct).ConfigureAwait(false);
        if (request?.Bp is not { } bp)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await plinko.SetAutoLoseAsync(bp, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false));
    }

    private static IResult Answer(PlinkoOrderResult result) => result switch
    {
        PlinkoOrderResult.Ok => Results.NoContent(),
        PlinkoOrderResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        PlinkoOrderResult.NoSuchPlayer => AdminHttp.Error(StatusCodes.Status404NotFound, "no_such_player"),
        _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request"),
    };

    private static async Task<(AdminSession? Session, IResult? Refused)> WriterAsync(int id, HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return (null, AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"));
        }

        if (!session.Principal.IsSuperadmin)
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"));
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"));
        }

        return id == PlinkoAdmin.GameId ? (session, null) : (null, AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"));
    }

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Where every ball of the next drop falls, as distances from the middle bin; <c>Stake</c> names the bet level, or null for any.</summary>
    private sealed record OrderRequest(string? Username, int[]? Steps, long? Stake);

    /// <summary>The bet level whose jackpot pops, and how many balls that drop has: the order holds one middle-bin ball for each.</summary>
    private sealed record PopRequest(string? Username, long? Stake, int? Balls);

    private sealed record AutoLoseRequest(int? Bp);
}

/// <summary>Plinko's admin block (608): its back-office service and endpoints.</summary>
internal sealed class PlinkoAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<PlinkoAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminPlinkoEndpoints();
}
