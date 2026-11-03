using System.Text.Json;
using Games.TrenDuoi;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Trên Dưới page (docs/THIET-KE-TREN-DUOI.md §9):
/// <list type="bullet">
/// <item><c>GET /api/admin/tren-duoi</c> — the board: sessions open, jackpots, the day. Needs a session.</item>
/// <item><c>POST /api/admin/tren-duoi/card</c> — the card a player's next guess shows. <c>DELETE</c> takes it back.</item>
/// <item><c>POST /api/admin/tren-duoi/jackpot</c> — what a stake's jackpot is to hold, at least its seed.</item>
/// </list>
/// Writes need a superadmin and the CSRF token, are audited, and are refused while public sign-up is open.
/// </summary>
public static class AdminTrenDuoiEndpoints
{
    public const string BoardPath = "/api/admin/tren-duoi";
    public const string CardPath = "/api/admin/tren-duoi/card";
    public const string JackpotPath = "/api/admin/tren-duoi/jackpot";

    private const int MaxNoteLength = 200;

    public static WebApplication MapAdminTrenDuoiEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(BoardPath, BoardAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(CardPath, SetCardAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(CardPath, ClearCardAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(JackpotPath, SetJackpotAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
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
        _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "below_seed"),
    };

    public sealed record SetCardRequest(long? PlayerId, int? Card, string? Note);

    public sealed record SetJackpotRequest(long? Stake, long? Amount);

    public sealed record AnswerOk(bool Ok);
}
