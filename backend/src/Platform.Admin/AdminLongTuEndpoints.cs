using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Long Tu page, "Chỉnh cầu → Long Tu" (612, the Hitclub and Go88 vgmn_203; docs/cong/go88/HOP-DONG-LONG-TU.md §8.3), a
/// copy of Tam Hoa's (AdminTamHoaEndpoints) without a jackpot — Long Tu has no pool of any kind (contract §1):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/612/longtu-table[?counter=]</c> — the board: the newest round, or the one numbered <c>counter</c> (the
///   cards TURNED OVER only while it runs; its result and source once its bets are closed), its real money per cell with the quotes, its
///   real bettors, the last settled rounds, the set results and their misses. Needs a session.</item>
/// <item><c>GET …/longtu-preview?result=r</c> — what the result r would do to the newest round's money, and whether a lever can still
///   reach it. Needs a session.</item>
/// <item><c>POST …/longtu-result</c> {result, note?} — sets who the next close it fits is to make win; <c>DELETE</c> clears it. Superadmin
///   + CSRF; audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// Its auto-lose dial is the shell's (<c>/api/admin/games/612/auto-lose</c>, the Auto thua page alone — the lead, 2026-12-27). Any other
/// game id is 404: the page is Long Tu's alone.
/// </summary>
public static class AdminLongTuEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/longtu-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/longtu-preview";
    public const string ResultPath = "/api/admin/games/{id:int}/longtu-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminLongTuEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>The board of the newest round, or of the round numbered <paramref name="counter"/> (a round of the history the page opens).</summary>
    private static async Task<IResult> TableAsync(int id, long? counter, HttpContext http, BackofficeAuth auth, LongTuResultAdmin longTu, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != LongTuResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (counter is < 1)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await longTu.TableAsync(counter, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What the result <c>?result=r</c> would do to the newest round's money, and whether a lever can still reach it.</summary>
    private static async Task<IResult> PreviewAsync(int id, string? result, HttpContext http, BackofficeAuth auth, LongTuResultAdmin longTu, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != LongTuResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return int.TryParse(result, NumberStyles.None, CultureInfo.InvariantCulture, out var wanted) && LongTuResultAdmin.IsSettable(wanted)
            ? TypedResults.Ok(await longTu.PreviewAsync(wanted, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, LongTuResultAdmin longTu, CancellationToken ct)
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

        if (id != LongTuResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetLongTuResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetLongTuResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Result is not { } wanted || !LongTuResultAdmin.IsSettable(wanted) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await longTu.SetAsync(
            wanted, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new LongTuResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(int id, HttpContext http, BackofficeAuth auth, LongTuResultAdmin longTu, CancellationToken ct)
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

        if (id != LongTuResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await longTu.ClearAsync(session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    public sealed record SetLongTuResultRequest(int? Result, string? Note);

    public sealed record LongTuResultResponse(LongTuResultOverrideRow Result);
}

/// <summary>Long Tu's admin block: its back-office service and endpoints.</summary>
internal sealed class LongTuAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<LongTuResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminLongTuEndpoints();
}
