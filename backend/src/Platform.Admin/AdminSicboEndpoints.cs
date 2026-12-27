using System.Globalization;
using System.Text.Json;
using Games.Sicbo;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Microsoft.AspNetCore.Http.HttpResults;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Sicbo page, "Chỉnh cầu → Sicbo" — one page a VERSION, by the version's own gid in the path (407 Tài Phú,
/// 2407 Dragon; docs/HOP-DONG-SICBO-ADMIN.md §3, docs/cong/go88/HOP-DONG-SICBO-DRAGON.md §11). 407 stands for any of them below:
/// <list type="bullet">
/// <item><c>GET /api/admin/games/407/sicbo-table</c> — the board: the newest round, its 52 gates' real money, its people, the
///   house's net on each result, sixty settled rounds, the pending set result. Needs a session.</item>
/// <item><c>GET /api/admin/games/407/sicbo-preview?dice=a,b,c[&amp;gate=g&amp;multiple=m]</c> — what that result would leave the
///   house over the real money on the table now.</item>
/// <item><c>GET /api/admin/games/407/sicbo-best</c> — "Nhà lời nhất": the roll auto-lose would lay now, no bonus.</item>
/// <item><c>POST /api/admin/games/407/sicbo-result</c> — {dice: [a, b, c], bonus: {gate, multiple} | null, note?}: what the
///   round taking bets is laid with at its close. <c>DELETE</c> cancels the pending one.</item>
/// <item><c>GET /api/admin/games/407/sicbo-period?from=&amp;to=</c> — the house's net over business days, at most a quarter.</item>
/// <item><c>GET /api/admin/games/407/sicbo-day</c> — the business day so far: totals, what the dice showed, each person, the rounds
///   people bet in (V302).</item>
/// <item><c>GET /api/admin/games/407/sicbo-round/{gn}</c> — one round as the page opens it from the history; 404 when there is none.</item>
/// </list>
/// Writes need a superadmin and the CSRF token and are audited; a set is refused while public sign-up is open. A gid that is no
/// version of Sicbo this host serves is 404 — and a version's call never reaches another's rounds: each resolves the page of
/// its own gid (<see cref="SicboResultAdmin.GameId"/>).
/// </summary>
public static class AdminSicboEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/sicbo-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/sicbo-preview";
    public const string BestPath = "/api/admin/games/{id:int}/sicbo-best";
    public const string ResultPath = "/api/admin/games/{id:int}/sicbo-result";
    public const string PeriodPath = "/api/admin/games/{id:int}/sicbo-period";
    public const string DayPath = "/api/admin/games/{id:int}/sicbo-day";
    public const string RoundPath = "/api/admin/games/{id:int}/sicbo-round/{gn:long}";

    /// <summary>The widest span of business days a period reads: a quarter.</summary>
    private const int PeriodMostDays = 92;

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminSicboEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BestPath, BestAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearResultAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PeriodPath, PeriodAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(DayPath, DayAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundPath, RoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    // The business day so far, from 00:00 Vietnam time by the business calendar (CLAUDE.md rule 14). A session, as the board.
    private static async Task<IResult> DayAsync(
        int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await ReadRefusedAsync(id, http, auth, services, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        return Results.Content(await sicbo.DayAsync(since, ct).ConfigureAwait(false), "application/json");
    }

    // One round by its number, as the page opens it from the history.
    private static async Task<IResult> RoundAsync(int id, long gn, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        if (await ReadRefusedAsync(id, http, auth, services, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        var round = gn >= 1 ? await sicbo.RoundAsync(gn, ct).ConfigureAwait(false) : null;
        return round is null ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : Results.Content(round, "application/json");
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        if (await ReadRefusedAsync(id, http, auth, services, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        return Results.Content(await sicbo.TableAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> PreviewAsync(int id, string? dice, int? gate, int? multiple, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        if (await ReadRefusedAsync(id, http, auth, services, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        var faces = dice?.Split(',').Select(face => int.TryParse(face, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0).ToArray();
        var order = OrderOf(new SetSicboResultRequest(faces, gate is null && multiple is null ? null : new SicboBonusRequest(gate, multiple), null), sicbo.HasBonus);
        return order is null
            ? AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request")
            : TypedResults.Ok(await sicbo.PreviewAsync(order, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> BestAsync(int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        if (await ReadRefusedAsync(id, http, auth, services, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        return TypedResults.Ok(await sicbo.BestAsync(new CryptoRandomSource(), ct).ConfigureAwait(false));
    }

    private static async Task<IResult> PeriodAsync(int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        if (await ReadRefusedAsync(id, http, auth, services, ct).ConfigureAwait(false) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        var query = http.Request.Query;
        if (!DateOnly.TryParseExact(query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || to < from
            || to.DayNumber - from.DayNumber >= PeriodMostDays)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await sicbo.PeriodAsync(from, to, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>A read's gate: a session, and a version of Sicbo this host serves. Null when it may go on.</summary>
    private static async Task<JsonHttpResult<AdminHttp.ErrorResponse>?> ReadRefusedAsync(
        int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return SicboOf(id, services) is not null ? null : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    /// <summary>The page of the version <paramref name="id"/> names; null for anything that is no Sicbo version this host serves.</summary>
    private static SicboResultAdmin? SicboOf(int id, IServiceProvider services) =>
        id is >= short.MinValue and <= short.MaxValue ? services.GetKeyedService<SicboResultAdmin>((short)id) : null;

    /// <summary>The page of the version the gate already let through.</summary>
    private static SicboResultAdmin Sicbo(int id, IServiceProvider services) =>
        SicboOf(id, services) ?? throw new InvalidOperationException("The gate let through a game id that is no version of Sicbo.");

    private static async Task<IResult> SetResultAsync(int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session, services) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        SetSicboResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetSicboResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || OrderOf(request, sicbo.HasBonus) is not { } order || request.Note is { Length: > MaxNoteLength })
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

    private static async Task<IResult> ClearResultAsync(int id, HttpContext http, BackofficeAuth auth, IServiceProvider services, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (Refuse(id, http, session, services) is { } refused)
        {
            return refused;
        }

        var sicbo = Sicbo(id, services);

        var cleared = await sicbo.ClearAsync(session!.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new AdminGameEndpoints.ClearResultResponse(cleared));
    }

    /// <summary>A write's gate: a session, a superadmin, the CSRF token, a version of Sicbo this host serves. Null when it may go on.</summary>
    private static JsonHttpResult<AdminHttp.ErrorResponse>? Refuse(int id, HttpContext http, AdminSession? session, IServiceProvider services)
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

        return SicboOf(id, services) is not null ? null : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    /// <summary>
    /// The request as the game's rules take it: three faces 1..6, a bonus on a gate they win (×2, 5, 10, 88), or null. A version
    /// without the Thiềm Thừ bonus (<paramref name="hasBonus"/> false: Dragon, whose bundle has no gate bonus at all) takes NO order
    /// carrying one — it is a bad request, not a bonus quietly dropped: written, it would pay a multiple the client never names.
    /// </summary>
    private static ResultOrder? OrderOf(SetSicboResultRequest request, bool hasBonus)
    {
        if (request.Dice is not [var first, var second, var third] || request.Bonus is { Gate: null } or { Multiple: null })
        {
            return null;
        }

        if (!hasBonus && request.Bonus is not null)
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

/// <summary>Sicbo's admin block: one back-office page a version (<see cref="SicboVariants.All"/>), and the endpoints that pick by gid.</summary>
internal sealed class SicboAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        foreach (var variant in SicboVariants.All)
        {
            builder.Services.AddKeyedSingleton(variant.GameId, (provider, _) => new SicboResultAdmin(
                provider.GetRequiredService<NpgsqlDataSource>(),
                provider.GetRequiredService<IConfiguration>(),
                provider.GetRequiredService<BusinessCalendar>(),
                variant.GameId));
        }
    }

    public void MapEndpoints(WebApplication app) => app.MapAdminSicboEndpoints();
}
