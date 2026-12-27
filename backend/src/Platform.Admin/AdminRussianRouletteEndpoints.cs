using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Cò Quay Nga page, "Chỉnh cầu → Cò Quay Nga" (611, the Hitclub and Go88 vgmn_98;
/// docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.3), a copy of Tam Hoa's (<see cref="AdminTamHoaEndpoints"/>):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/611/russianroulette-table[?counter=]</c> — the board: the newest round, or the one numbered
///   <c>counter</c> (its outcome, its source and the jackpot's reels only once its bets are closed — never the result drawn at its open),
///   its real money per gate, its real bettors, the last settled rounds, the pending set, the jackpot. Needs a session.</item>
/// <item><c>GET …/russianroulette-preview?starter=s&amp;chamber=c</c> — what that outcome would do to the newest round's money. Needs a
///   session.</item>
/// <item><c>POST …/russianroulette-result</c> {starter, chamber, note?} — sets the outcome the next close lays; <c>DELETE</c> clears it.
///   Superadmin + CSRF; audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The jackpot's pop is the shell's (<c>/api/admin/games/611/jackpot-pop</c>, a chamber 1..6), its auto-lose dial too
/// (<c>/api/admin/games/611/auto-lose</c>, the Auto thua page alone). Any other game id is 404: the page is Cò Quay Nga's alone.
/// </summary>
public static class AdminRussianRouletteEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/russianroulette-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/russianroulette-preview";
    public const string ResultPath = "/api/admin/games/{id:int}/russianroulette-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminRussianRouletteEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>The board of the newest round, or of the round numbered <paramref name="counter"/> (a round of the history the page opens).</summary>
    private static async Task<IResult> TableAsync(
        int id, long? counter, HttpContext http, BackofficeAuth auth, RussianRouletteResultAdmin roulette, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RussianRouletteResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (counter is < 1)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await roulette.TableAsync(counter, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What <c>?starter=s&amp;chamber=c</c> shown would do to the newest round's money.</summary>
    private static async Task<IResult> PreviewAsync(
        int id, string? starter, string? chamber, HttpContext http, BackofficeAuth auth, RussianRouletteResultAdmin roulette, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != RussianRouletteResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Number(starter) is { } fires && Number(chamber) is { } live && RussianRouletteResultAdmin.IsSettable(fires, live)
            ? TypedResults.Ok(await roulette.PreviewAsync(fires, live, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, RussianRouletteResultAdmin roulette, CancellationToken ct)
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

        if (id != RussianRouletteResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetRussianRouletteResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetRussianRouletteResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Starter is not { } fires || request.Chamber is not { } live
            || !RussianRouletteResultAdmin.IsSettable(fires, live) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await roulette.SetAsync(
            fires, live, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new RussianRouletteResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(int id, HttpContext http, BackofficeAuth auth, RussianRouletteResultAdmin roulette, CancellationToken ct)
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

        if (id != RussianRouletteResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await roulette.ClearAsync(session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>A query string's whole number, with no sign and no separator; null when it is anything else.</summary>
    private static int? Number(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : null;

    public sealed record SetRussianRouletteResultRequest(int? Starter, int? Chamber, string? Note);

    public sealed record RussianRouletteResultResponse(RussianRouletteResultOverrideRow Result);
}

/// <summary>Cò Quay Nga's admin block: its back-office service and endpoints.</summary>
internal sealed class RussianRouletteAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<RussianRouletteResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminRussianRouletteEndpoints();
}
