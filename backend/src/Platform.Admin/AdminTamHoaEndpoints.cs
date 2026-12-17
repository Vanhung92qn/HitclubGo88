using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Tam Hoa page, "Chỉnh cầu → Tam Hoa" (602, the Hitclub and Go88 vgmn_89; docs/cong/go88/HOP-DONG-TAM-HOA.md §8.3), a copy
/// of Bát Môn's (AdminBatMonEndpoints):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/602/tamhoa-table[?counter=]</c> — the board: the newest round, or the one numbered <c>counter</c> (its result,
///   its source and its reels only once its bets are closed — never the result drawn at its open), its real money per gate, its real
///   bettors, the last settled rounds, the pending set, the jackpot. Needs a session.</item>
/// <item><c>GET …/tamhoa-preview?result=g</c> — what the gate g shown would do to the newest round's money. Needs a session.</item>
/// <item><c>POST …/tamhoa-result</c> {result, note?} — sets the gate the next close lays; <c>DELETE</c> clears it. Superadmin + CSRF;
///   audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The jackpot's pop is the shell's (<c>/api/admin/games/602/jackpot-pop</c>, gates 1..3), its auto-lose dial too
/// (<c>/api/admin/games/602/auto-lose</c>, the Auto thua page alone). Any other game id is 404: the page is Tam Hoa's alone.
/// </summary>
public static class AdminTamHoaEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/tamhoa-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/tamhoa-preview";
    public const string ResultPath = "/api/admin/games/{id:int}/tamhoa-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminTamHoaEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>The board of the newest round, or of the round numbered <paramref name="counter"/> (a round of the history the page opens).</summary>
    private static async Task<IResult> TableAsync(int id, long? counter, HttpContext http, BackofficeAuth auth, TamHoaResultAdmin tamHoa, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != TamHoaResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (counter is < 1)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await tamHoa.TableAsync(counter, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What the gate <c>?result=g</c> shown would do to the newest round's money.</summary>
    private static async Task<IResult> PreviewAsync(int id, string? result, HttpContext http, BackofficeAuth auth, TamHoaResultAdmin tamHoa, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != TamHoaResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return int.TryParse(result, NumberStyles.None, CultureInfo.InvariantCulture, out var gate) && TamHoaResultAdmin.IsSettable(gate)
            ? TypedResults.Ok(await tamHoa.PreviewAsync(gate, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, TamHoaResultAdmin tamHoa, CancellationToken ct)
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

        if (id != TamHoaResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetTamHoaResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetTamHoaResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Result is not { } gate || !TamHoaResultAdmin.IsSettable(gate) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await tamHoa.SetAsync(
            gate, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new TamHoaResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(int id, HttpContext http, BackofficeAuth auth, TamHoaResultAdmin tamHoa, CancellationToken ct)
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

        if (id != TamHoaResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await tamHoa.ClearAsync(session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    public sealed record SetTamHoaResultRequest(int? Result, string? Note);

    public sealed record TamHoaResultResponse(TamHoaResultOverrideRow Result);
}

/// <summary>Tam Hoa's admin block: its back-office service and endpoints.</summary>
internal sealed class TamHoaAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<TamHoaResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminTamHoaEndpoints();
}
