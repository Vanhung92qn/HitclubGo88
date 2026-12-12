using System.Text.Json;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Games.CoUp;

namespace Platform.Admin;

/// <summary>
/// The page's writes (step D4) — each needs a superadmin and the CSRF token and is audited; the levers are refused while public sign-up is
/// open, the brakes never:
/// <list type="bullet">
/// <item><c>POST …/coup-bias</c> {biasPercent, rankTest, rankBot, rankVip, rankOther} — the bias by label.</item>
/// <item><c>POST …/coup-bots</c> {enabled, skill (1–4), joinMinMs, joinMaxMs, roundsMin, roundsMax, rematchPercent, stakeMax?, givePercent} —
///   the bots' settings.</item>
/// <item><c>POST …/coup-order</c> {kind (1 strong · 2 weak for playerId · 3 exact for tableId + arrangement), note?} — an arrangement order;
///   <c>DELETE …/coup-order?order=</c> cancels it.</item>
/// <item><c>POST …/coup-void</c> {roundId, note?} — the round being played voided by the host that drives the tables, both refunded.</item>
/// </list>
/// </summary>
public static partial class AdminCoUpEndpoints
{
    public const string BiasPath = "/api/admin/games/{id:int}/coup-bias";
    public const string BotsPath = "/api/admin/games/{id:int}/coup-bots";
    public const string OrderPath = "/api/admin/games/{id:int}/coup-order";
    public const string VoidPath = "/api/admin/games/{id:int}/coup-void";

    private const int MaxNoteLength = 500;

    private static WebApplication MapAdminCoUpWrites(this WebApplication app)
    {
        app.MapPost(BiasPath, BiasAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BotsPath, BotsAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(OrderPath, OrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(OrderPath, CancelOrderAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(VoidPath, VoidAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BiasAsync(int id, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<BiasRequest>(http, ct).ConfigureAwait(false) is not
            { BiasPercent: { } percent, RankTest: { } test, RankBot: { } bot, RankVip: { } vip, RankOther: { } other })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await coup.SetBiasAsync(new CoUpBiasInput(percent, test, bot, vip, other), session!.Principal.UserId, session.Principal.Username,
            http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> BotsAsync(int id, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<BotsRequest>(http, ct).ConfigureAwait(false) is not
            {
                Enabled: { } enabled, Skill: { } skill, JoinMinMs: { } joinMin, JoinMaxMs: { } joinMax, RoundsMin: { } roundsMin, RoundsMax: { } roundsMax,
                RematchPercent: { } rematch, GivePercent: { } give,
            } request)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var bots = new CoUpBotsInput(enabled, skill, joinMin, joinMax, roundsMin, roundsMax, rematch, request.StakeMax, give);
        return Answer(await coup.SetBotsAsync(bots, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> OrderAsync(int id, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<OrderRequest>(http, ct).ConfigureAwait(false) is not { Kind: >= 1 and <= 3 and var kind } request
            || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var order = new CoUpOrderInput((CoUpOrderKind)kind, request.PlayerId, request.TableId, request.Arrangement, request.Note);
        return Answer(await coup.OrderAsync(order, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelOrderAsync(int id, long? order, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        return order is { } orderId
            ? TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(await coup.CancelOrderAsync(orderId, session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> VoidAsync(int id, HttpContext http, BackofficeAuth auth, CoUpAdmin coup, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session) is { } refused)
        {
            return refused;
        }

        if (await ReadAsync<VoidRequest>(http, ct).ConfigureAwait(false) is not { RoundId: { } round } request || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Answer(await coup.VoidRoundAsync(round, request.Note, session!.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false));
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

    private static IResult Answer(CoUpAdminOutcome outcome) => outcome.Result switch
    {
        CoUpAdminResult.Ok => TypedResults.Ok(new CoUpResponse(outcome.Id)),
        CoUpAdminResult.NotFound => AdminHttp.Error(StatusCodes.Status409Conflict, "not_found"),
        CoUpAdminResult.OutOfBounds => AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds"),
        CoUpAdminResult.NotLive => AdminHttp.Error(StatusCodes.Status409Conflict, "not_live"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
    };

    /// <summary>A write's gate: a session, a superadmin, the CSRF token, Cờ Úp's id. Null when it may go on.</summary>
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

        return id == CoUpAdmin.GameId ? null : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    public sealed record BiasRequest(short? BiasPercent, short? RankTest, short? RankBot, short? RankVip, short? RankOther);

    public sealed record BotsRequest(
        bool? Enabled, short? Skill, int? JoinMinMs, int? JoinMaxMs, short? RoundsMin, short? RoundsMax, short? RematchPercent, long? StakeMax, short? GivePercent);

    public sealed record OrderRequest(short? Kind, long? PlayerId, long? TableId, string? Arrangement, string? Note);

    public sealed record VoidRequest(long? RoundId, string? Note);

    public sealed record CoUpResponse(long? Id);
}
