using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Bát Môn page, "Chỉnh cầu → Bát Môn" (601, the Hitclub and Go88 vgmn_99; docs/cong/go88/HOP-DONG-BAT-MON.md §8.3, §15):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/601/batmon-table[?counter=]</c> — the board: the newest round, or the one numbered <c>counter</c> (its cells
///   and X2 cells only once its bets are closed), its real money per gate, its real bettors, the last settled rounds, the pending set, the
///   jackpot. Needs a session.</item>
/// <item><c>GET …/batmon-preview?gates=a,b,c,d</c> — what a gate per wheel would do to the newest round's money, between the X2 cells under
///   none of the balls and under all of them (they are drawn at the close whatever is set). Needs a session.</item>
/// <item><c>POST …/batmon-result</c> {gates, note?} — sets the gates the next close lays, never all four on one gate (only a pop lays that);
///   <c>DELETE</c> clears it. Superadmin + CSRF; audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The jackpot's pop is the shell's (<c>/api/admin/games/601/jackpot-pop</c>, gates 0..7), its auto-lose dial too
/// (<c>/api/admin/games/601/auto-lose</c>, the Auto thua page alone). Any other game id is 404: the page is Bát Môn's alone.
/// </summary>
public static class AdminBatMonEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/batmon-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/batmon-preview";
    public const string ResultPath = "/api/admin/games/{id:int}/batmon-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminBatMonEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>The board of the newest round, or of the round numbered <paramref name="counter"/> (a round of the history the page opens).</summary>
    private static async Task<IResult> TableAsync(int id, long? counter, HttpContext http, BackofficeAuth auth, BatMonResultAdmin batMon, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != BatMonResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (counter is < 1)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await batMon.TableAsync(counter, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What a gate per wheel (<c>?gates=a,b,c,d</c>) would do to the newest round's money.</summary>
    private static async Task<IResult> PreviewAsync(int id, string? gates, HttpContext http, BackofficeAuth auth, BatMonResultAdmin batMon, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != BatMonResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Four(gates) is { } four
            ? TypedResults.Ok(await batMon.PreviewAsync(four, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, BatMonResultAdmin batMon, CancellationToken ct)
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

        if (id != BatMonResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetBatMonResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetBatMonResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Gates is not { } gates || !BatMonResultAdmin.IsSettable(gates) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await batMon.SetAsync(
            gates, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new BatMonResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(int id, HttpContext http, BackofficeAuth auth, BatMonResultAdmin batMon, CancellationToken ct)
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

        if (id != BatMonResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await batMon.ClearAsync(session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>"a,b,c,d" as a gate 0..7 per wheel, not all four alike, or null.</summary>
    private static int[]? Four(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 7)
        {
            return null;
        }

        var gates = new List<int>();
        foreach (var part in text.Split(','))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var gate))
            {
                return null;
            }

            gates.Add(gate);
        }

        return BatMonResultAdmin.IsSettable(gates) ? [.. gates] : null;
    }

    public sealed record SetBatMonResultRequest(IReadOnlyList<int>? Gates, string? Note);

    public sealed record BatMonResultResponse(BatMonResultOverrideRow Result);
}

/// <summary>Bát Môn's admin block: its back-office service and endpoints.</summary>
internal sealed class BatMonAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<BatMonResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminBatMonEndpoints();
}
