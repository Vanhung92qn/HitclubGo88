using System.Text.Json;
using Games.Sicbo;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Sicbo page, "Chỉnh cầu → Sicbo" (gid 407; docs/HOP-DONG-SICBO-ADMIN.md §3):
/// <list type="bullet">
/// <item><c>POST /api/admin/games/407/sicbo-result</c> — {dice: [a, b, c], bonus: {gate, multiple} | null, note?}: what the
///   round taking bets is laid with at its close. <c>DELETE</c> cancels the pending one.</item>
/// </list>
/// Writes need a superadmin and the CSRF token and are audited; a set is refused while public sign-up is open. Any other game
/// id is 404: the page is Sicbo's alone.
/// </summary>
public static class AdminSicboEndpoints
{
    public const string ResultPath = "/api/admin/games/{id:int}/sicbo-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminSicboEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(ResultPath, SetResultAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearResultAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> SetResultAsync(int id, HttpContext http, BackofficeAuth auth, SicboResultAdmin sicbo, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        SetSicboResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetSicboResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || OrderOf(request) is not { } order || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await sicbo.SetAsync(order, session!.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return outcome.Result switch
        {
            SicboResultSetResult.Ok => TypedResults.Ok(new SicboResultResponse(outcome.Gn, ToDto(outcome.Pending))),
            SicboResultSetResult.Closed => AdminHttp.Error(StatusCodes.Status409Conflict, "closed"),
            _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
        };
    }

    private static async Task<IResult> ClearResultAsync(int id, HttpContext http, BackofficeAuth auth, SicboResultAdmin sicbo, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        var cleared = await sicbo.ClearAsync(session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(cleared));
    }

    /// <summary>A write's gate: a session, a superadmin, the CSRF token, Sicbo's id. Null when it may go on.</summary>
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

        return id == SicboResultAdmin.GameId ? null : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    /// <summary>The request as the game's rules take it: three faces 1..6, a bonus on a gate they win (×2, 5, 10, 88), or null.</summary>
    private static ResultOrder? OrderOf(SetSicboResultRequest request)
    {
        if (request.Dice is not [var first, var second, var third] || request.Bonus is { Gate: null } or { Multiple: null })
        {
            return null;
        }

        try
        {
            var bonus = request.Bonus is { Gate: { } gate, Multiple: { } multiple } ? new RoundBonus(gate, multiple) : (RoundBonus?)null;
            return ResultOrder.Of(new Dice(first, second, third), bonus);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static SicboResultDto? ToDto(SicboResultOverrideRow? row) =>
        row is null
            ? null
            : new SicboResultDto(
                [row.Dice.First, row.Dice.Second, row.Dice.Third],
                row.Bonus is { } bonus ? new SicboBonusDto(bonus.GateId, bonus.Multiplier) : null,
                row.CreatedBy,
                row.CreatedAt,
                row.Note);

    public sealed record SicboBonusRequest(int? Gate, int? Multiple);

    public sealed record SetSicboResultRequest(int[]? Dice, SicboBonusRequest? Bonus, string? Note);

    public sealed record SicboBonusDto(int Gate, int Multiple);

    public sealed record SicboResultDto(int[] Dice, SicboBonusDto? Bonus, string CreatedBy, DateTimeOffset CreatedAt, string? Note);

    public sealed record SicboResultResponse(long? Gn, SicboResultDto? Pending);
}
