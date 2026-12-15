using System.Globalization;
using System.Text.Json;
using Games.TrenDuoi;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Trên Dưới page (docs/THIET-KE-TREN-DUOI.md §9):
/// <list type="bullet">
/// <item><c>GET /api/admin/tren-duoi</c> — the board: sessions open, jackpots, the day. Needs a session.</item>
/// <item><c>POST /api/admin/tren-duoi/card</c> — the card a player's next guess shows. <c>DELETE</c> takes it back.</item>
/// <item><c>POST /api/admin/tren-duoi/jackpot</c> — what a stake's jackpot is to hold, at least its seed.</item>
/// <item><c>GET /api/admin/tren-duoi/period?from=&amp;to=</c> — the people's sessions over business days, at most a quarter.</item>
/// <item><c>POST /api/admin/tren-duoi/bots</c> — the bots on or off (§16).</item>
/// <item><c>POST /api/admin/tren-duoi/pop</c> — an order that a bot pop a stake's jackpot. <c>DELETE</c> cancels it.</item>
/// </list>
/// Writes need a superadmin and the CSRF token, are audited, and are refused while public sign-up is open — but for turning the
/// bots off and cancelling a pop order, which are brakes.
/// </summary>
public static class AdminTrenDuoiEndpoints
{
    public const string BoardPath = "/api/admin/tren-duoi";
    public const string CardPath = "/api/admin/tren-duoi/card";
    public const string JackpotPath = "/api/admin/tren-duoi/jackpot";
    public const string PeriodPath = "/api/admin/tren-duoi/period";
    public const string BotsPath = "/api/admin/tren-duoi/bots";
    public const string PopPath = "/api/admin/tren-duoi/pop";

    /// <summary>The widest span of business days a period reads: a quarter.</summary>
    private const int PeriodMostDays = 92;

    private const int MaxNoteLength = 200;

    public static WebApplication MapAdminTrenDuoiEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(CardPath, SetCardAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(CardPath, ClearCardAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(JackpotPath, SetJackpotAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PeriodPath, PeriodAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BotsPath, SetBotsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(PopPath, OrderPopAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(PopPath, CancelPopAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await admin.BoardAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetCardAsync(HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        SetCardRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetCardRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is not { PlayerId: > 0, Card: >= 0 and < Card.Kinds } || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await admin.SetCardAsync(
            request.PlayerId.Value, (short)request.Card.Value, request.Note, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return Answer(result);
    }

    private static async Task<IResult> ClearCardAsync(long playerId, HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        return Answer(await admin.ClearCardAsync(playerId, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetJackpotAsync(HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        SetJackpotRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetJackpotRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Stake is not { } stake || !SessionRules.IsStake(stake) || request.Amount is not (>= 1 and <= 9_007_199_254_740_991))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetJackpotAsync(stake, request.Amount.Value, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> PeriodAsync(HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var query = http.Request.Query;
        if (!DateOnly.TryParseExact(query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || to < from
            || to.DayNumber - from.DayNumber >= PeriodMostDays)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await admin.PeriodAsync(from, to, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetBotsAsync(HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        SetBotsRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetBotsRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Enabled is not { } enabled)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.SetBotsAsync(enabled, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderPopAsync(HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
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

        if (request?.Stake is not { } stake || !SessionRules.IsStake(stake))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.OrderPopAsync(stake, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelPopAsync(long stake, HttpContext http, BackofficeAuth auth, TrenDuoiAdmin admin, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(http, session) is { } refused)
        {
            return refused;
        }

        if (!SessionRules.IsStake(stake))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await admin.CancelPopAsync(stake, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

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

    private static IResult Answer(TrenDuoiAdminResult result) => result switch
    {
        TrenDuoiAdminResult.Ok => TypedResults.Ok(new AnswerOk(true)),
        TrenDuoiAdminResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        TrenDuoiAdminResult.Gone => AdminHttp.Error(StatusCodes.Status409Conflict, "gone"),
        _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "below_seed"),
    };

    public sealed record SetCardRequest(long? PlayerId, int? Card, string? Note);

    public sealed record SetJackpotRequest(long? Stake, long? Amount);

    public sealed record SetBotsRequest(bool? Enabled);

    public sealed record PopRequest(long? Stake);

    public sealed record AnswerOk(bool Ok);
}

/// <summary>Trên Dưới's admin block: its back-office service and endpoints.</summary>
internal sealed class TrenDuoiAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<TrenDuoiAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminTrenDuoiEndpoints();
}
