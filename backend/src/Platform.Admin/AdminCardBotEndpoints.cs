using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Tables;

namespace Platform.Admin;

/// <summary>
/// The admin panel's card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §7.1):
/// <list type="bullet">
/// <item><c>GET /api/admin/card-bots</c> — every card game's settings and the reserve at a glance. Needs a session.</item>
/// <item><c>POST /api/admin/card-bots/{id}</c> — one card game's settings, every value of them; 400 <c>out_of_bounds</c> when the
///   database refuses one. Needs a superadmin and the CSRF token; audited.</item>
/// </list>
/// The game host reads the rows every two seconds: a change takes effect within that.
/// </summary>
public static class AdminCardBotEndpoints
{
    public const string PagePath = "/api/admin/card-bots";
    public const string SetPath = "/api/admin/card-bots/{id:int}";

    public static WebApplication MapAdminCardBotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(PagePath, PageAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SetPath, SetAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> PageAsync(HttpContext http, BackofficeAuth auth, CardBotAdmin bots, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var settings = await bots.SettingsAsync(ct).ConfigureAwait(false);
        var reserve = await bots.ReserveAsync(ct).ConfigureAwait(false);
        return TypedResults.Ok(new PageResponse([.. settings.Select(Dto)], new ReserveDto(reserve.Bots, reserve.Coins)));
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, CardBotAdmin bots, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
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

        SettingsDto? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SettingsDto>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || id is < short.MinValue or > short.MaxValue || Row((short)id, request) is not { } row)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await bots.SetAsync(row, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false) switch
        {
            CardBotSetResult.Ok => TypedResults.Ok(Dto(row)),
            CardBotSetResult.NotACardGame => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds"),
        };
    }

    // The values that do not fit their columns' types are a bad request; their bounds are the database's to say.
    private static CardBotSettingsRow? Row(short gameId, SettingsDto dto)
    {
        static bool Small(int value) => value is >= short.MinValue and <= short.MaxValue;
        if (!Small(dto.BotsPerTable) || !Small(dto.RoundsMin) || !Small(dto.RoundsMax) || !Small(dto.Skill) || !Small(dto.DecoyTables)
            || !Small(dto.BuyInMinStakes) || !Small(dto.BuyInMaxStakes) || !Small(dto.RecoveryMode) || !Small(dto.ListPeak))
        {
            return null;
        }

        return new CardBotSettingsRow(
            gameId, dto.Enabled, (short)dto.BotsPerTable, dto.JoinMinMs, dto.JoinMaxMs, dto.StakeMin, dto.StakeMax, (short)dto.RoundsMin, (short)dto.RoundsMax,
            dto.ThinkMinMs, dto.ThinkMaxMs, dto.ArrangeMinMs, dto.ArrangeMaxMs, (short)dto.Skill, (short)dto.DecoyTables, (short)dto.BuyInMinStakes,
            (short)dto.BuyInMaxStakes, dto.LossCap, (short)dto.RecoveryMode, dto.RecoveryExit, dto.RecoverWithPeopleOnly, (short)dto.ListPeak);
    }

    private static SettingsDto Dto(CardBotSettingsRow row) => new(
        row.GameId, row.Enabled, row.BotsPerTable, row.JoinMinMs, row.JoinMaxMs, row.StakeMin, row.StakeMax, row.RoundsMin, row.RoundsMax, row.ThinkMinMs,
        row.ThinkMaxMs, row.ArrangeMinMs, row.ArrangeMaxMs, row.Skill, row.DecoyTables, row.BuyInMinStakes, row.BuyInMaxStakes, row.LossCap, row.RecoveryMode,
        row.RecoveryExit, row.RecoverWithPeopleOnly, row.ListPeak);

    /// <summary>One card game's settings, on the wire both ways. Times in milliseconds; a null stake bound is no bound.</summary>
    public sealed record SettingsDto(
        int GameId,
        bool Enabled,
        int BotsPerTable,
        int JoinMinMs,
        int JoinMaxMs,
        long? StakeMin,
        long? StakeMax,
        int RoundsMin,
        int RoundsMax,
        int ThinkMinMs,
        int ThinkMaxMs,
        int ArrangeMinMs,
        int ArrangeMaxMs,
        int Skill,
        int DecoyTables,
        int BuyInMinStakes,
        int BuyInMaxStakes,
        long LossCap,
        int RecoveryMode,
        long RecoveryExit,
        bool RecoverWithPeopleOnly,
        int ListPeak);

    public sealed record ReserveDto(long Bots, long Coins);

    public sealed record PageResponse(IReadOnlyList<SettingsDto> Settings, ReserveDto Reserve);
}
