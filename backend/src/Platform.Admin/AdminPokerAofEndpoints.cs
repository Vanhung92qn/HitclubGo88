using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Poker AOF page, "Chỉnh cầu → Poker AOF" (gid 426; docs/THIET-KE-POKER-AOF.md §11):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/426/poker-table</c> — the board: every open table with its seats and its hand (every hole of it), the
///   levers, the orders, the last sixty hands, the business day. Needs a session.</item>
/// <item><c>GET /api/admin/games/426/poker-day</c> — the business day: totals, each level, the players, a ten-minute series.</item>
/// <item><c>POST …/poker-bias</c> {percent, rankTest, rankBot, rankVip, rankOther} — the bias by label.</item>
/// <item><c>POST …/poker-hole</c> {playerId, wish (1 strongest · 2 weakest · 3 named), named?: [code, code], note?} — a player's set hand
///   at its next deal; <c>DELETE …/poker-hole?order=</c> cancels it.</item>
/// <item><c>POST …/poker-winner</c> {handId, playerId, note?} — a hand's set winner, while it is acting; <c>DELETE …/poker-winner?order=</c>
///   cancels it.</item>
/// <item><c>POST …/poker-bots</c> — the bots' settings (<c>game.poker_bot_settings</c>).</item>
/// </list>
/// Writes need a superadmin and the CSRF token and are audited; the levers are refused while public sign-up is open. The auto-lose dial is
/// the shared page's (<c>…/auto-lose</c>). Any other game id is 404: the page is Poker AOF's alone.
/// </summary>
public static class AdminPokerAofEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/poker-table";
    public const string DayPath = "/api/admin/games/{id:int}/poker-day";
    public const string BiasPath = "/api/admin/games/{id:int}/poker-bias";
    public const string HolePath = "/api/admin/games/{id:int}/poker-hole";
    public const string WinnerPath = "/api/admin/games/{id:int}/poker-winner";
    public const string BotsPath = "/api/admin/games/{id:int}/poker-bots";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminPokerAofEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DayPath, DayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BiasPath, BiasAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(HolePath, HoleAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(HolePath, CancelHoleAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(WinnerPath, WinnerAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(WinnerPath, CancelWinnerAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BotsPath, BotsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != PokerAofAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await poker.BoardAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> DayAsync(int id, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != PokerAofAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await poker.DayAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> BiasAsync(int id, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<BiasRequest>(http, ct).ConfigureAwait(false) is not { Percent: { } percent, RankTest: { } test, RankBot: { } bot, RankVip: { } vip, RankOther: { } other })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await poker.SetBiasAsync(percent, test, bot, vip, other, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> HoleAsync(int id, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<HoleRequest>(http, ct).ConfigureAwait(false) is not { PlayerId: { } player, Wish: >= 1 and <= 3 and var wish } request
            || (wish == 3) != request.Named is { Length: 2 } || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var order = new PokerHoleOrderInput(player, wish, request.Named, request.Note);
        return Answer(await poker.OrderHoleAsync(order, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> WinnerAsync(int id, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<WinnerRequest>(http, ct).ConfigureAwait(false) is not { HandId: { } hand, PlayerId: { } player } request || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await poker.OrderWinnerAsync(hand, player, request.Note, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> BotsAsync(int id, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<PokerBotSettingsInput>(http, ct).ConfigureAwait(false) is not { } bots)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await poker.SetBotsAsync(bots, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelHoleAsync(int id, long? order, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        return order is { } orderId
            ? TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(await poker.CancelHoleAsync(orderId, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> CancelWinnerAsync(int id, long? order, HttpContext http, BackofficeAuth auth, PokerAofAdmin poker, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        return order is { } orderId
            ? TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(await poker.CancelWinnerAsync(orderId, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)))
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

    private static IResult Answer(PokerAofAdminOutcome outcome) => outcome.Result switch
    {
        PokerAofAdminResult.Ok => TypedResults.Ok(new PokerAofResponse(outcome.Id)),
        PokerAofAdminResult.NoPlayer => AdminHttp.Error(StatusCodes.Status409Conflict, "player"),
        PokerAofAdminResult.NoHand => AdminHttp.Error(StatusCodes.Status409Conflict, "hand"),
        PokerAofAdminResult.OutOfBounds => AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
    };

    /// <summary>A write's gate: a session, a superadmin, the CSRF token, Poker AOF's id. Null when it may go on.</summary>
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

        return id == PokerAofAdmin.GameId ? null : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    public sealed record BiasRequest(short? Percent, short? RankTest, short? RankBot, short? RankVip, short? RankOther);

    public sealed record HoleRequest(long? PlayerId, short? Wish, short[]? Named, string? Note);

    public sealed record WinnerRequest(long? HandId, long? PlayerId, string? Note);

    public sealed record PokerAofResponse(long? Id);
}

/// <summary>Poker AOF's admin block: its back-office service and endpoints.</summary>
internal sealed class PokerAofAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<PokerAofAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminPokerAofEndpoints();
}
