using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.Chan;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Chắn page, "Chỉnh cầu → Chắn" (gid 408; docs/THIET-KE-CHAN.md §15.5):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/408/chan-table</c> — the board: every open table with its seats and its live round (every card of it,
///   replayed), the settings, the orders, the last sixty rounds, the business day. Needs a session.</item>
/// <item><c>GET …/chan-round?round=</c> — one round in full: the hands dealt, every move and where every card lay after it, the end. Needs a session.</item>
/// <item><c>GET …/chan-day</c> — the business day: totals, the money, every ended round, every player, the patterns called. Needs a session.</item>
/// <item><c>POST …/chan-settings</c> {biasPercent, rankTest, rankBot, rankVip, rankOther, bots} — the bias by label and the bots' switch.</item>
/// <item><c>POST …/chan-order</c> {playerId, kind (1 Thiên Ù · 2 win early · 3 never win), note?} — a player's order for its next round;
///   <c>DELETE …/chan-order?order=</c> cancels it.</item>
/// </list>
/// Writes need a superadmin and the CSRF token and are audited; the levers are refused while public sign-up is open. The auto-lose dial is
/// the shared page's (<c>…/auto-lose</c>). Any other game id is 404: the page is Chắn's alone.
/// </summary>
public static class AdminChanEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/chan-table";
    public const string RoundPath = "/api/admin/games/{id:int}/chan-round";
    public const string DayPath = "/api/admin/games/{id:int}/chan-day";
    public const string SettingsPath = "/api/admin/games/{id:int}/chan-settings";
    public const string OrderPath = "/api/admin/games/{id:int}/chan-order";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminChanEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundPath, RoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DayPath, DayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SettingsPath, SettingsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(OrderPath, OrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(OrderPath, CancelOrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, ChanAdmin chan, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != ChanAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await chan.BoardAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> DayAsync(int id, HttpContext http, BackofficeAuth auth, ChanAdmin chan, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != ChanAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await chan.DayAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> RoundAsync(int id, long? round, HttpContext http, BackofficeAuth auth, ChanAdmin chan, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != ChanAdmin.GameId || round is not { } roundId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return await chan.RoundAsync(roundId, ct).ConfigureAwait(false) is { } body
            ? Results.Content(body, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> SettingsAsync(int id, HttpContext http, BackofficeAuth auth, ChanAdmin chan, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<SettingsRequest>(http, ct).ConfigureAwait(false) is not
            { BiasPercent: { } percent, RankTest: { } test, RankBot: { } bot, RankVip: { } vip, RankOther: { } other, Bots: { } bots })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var settings = new ChanSettingsInput(percent, test, bot, vip, other, bots);
        return Answer(await chan.SetSettingsAsync(settings, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderAsync(int id, HttpContext http, BackofficeAuth auth, ChanAdmin chan, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<OrderRequest>(http, ct).ConfigureAwait(false) is not { PlayerId: { } player, Kind: >= 1 and <= 3 and var kind } request
            || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await chan.OrderAsync(
            player, (ChanOrderKind)kind, request.Note, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelOrderAsync(int id, long? order, HttpContext http, BackofficeAuth auth, ChanAdmin chan, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        return order is { } orderId
            ? TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(await chan.CancelOrderAsync(orderId, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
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

    private static IResult Answer(ChanAdminOutcome outcome) => outcome.Result switch
    {
        ChanAdminResult.Ok => TypedResults.Ok(new ChanResponse(outcome.Id)),
        ChanAdminResult.NoPlayer => AdminHttp.Error(StatusCodes.Status409Conflict, "player"),
        ChanAdminResult.OutOfBounds => AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
    };

    /// <summary>A write's gate: a session, a superadmin, the CSRF token, Chắn's id. Null when it may go on.</summary>
    private static JsonHttpResult<AdminHttp.ErrorResponse>? Refuse(int id, HttpContext http, AdminSession? session)
    {
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!session.Principal.IsSuperadmin)
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden");
        }

        if (!AdminHttp.CsrfOk(http, session))
        {
            return AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf");
        }

        return id == ChanAdmin.GameId ? null : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    public sealed record SettingsRequest(short? BiasPercent, short? RankTest, short? RankBot, short? RankVip, short? RankOther, bool? Bots);

    public sealed record OrderRequest(long? PlayerId, short? Kind, string? Note);

    public sealed record ChanResponse(long? Id);
}

/// <summary>Chắn's admin block: its back-office service and endpoints.</summary>
internal sealed class ChanAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<ChanAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminChanEndpoints();
}
