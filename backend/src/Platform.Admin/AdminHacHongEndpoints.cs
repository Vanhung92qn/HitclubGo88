using System.Globalization;
using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Hắc Hồng page, "Chỉnh cầu → Hắc Hồng" (610, the Hitclub and Go88 vgmn_88; docs/cong/go88/HOP-DONG-HAC-HONG.md §8.3, §15):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/610/hachong-table[?counter=]</c> — the board: the newest round, or the one numbered <c>counter</c> (its
///   cards only once its bets are closed — never its commitment), its real money per entry, its guests, its real bettors, the last settled
///   rounds, the pending set, the jackpot. Needs a session.</item>
/// <item><c>GET …/hachong-preview?cards=a,b,c</c> — what three cards would do to the newest round's real money: the entries they pay, what
///   goes back, what the house keeps. Needs a session.</item>
/// <item><c>POST …/hachong-result</c> {cards, note?} — sets the three cards the next close deals; <c>DELETE</c> clears it. Superadmin + CSRF;
///   audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The jackpot's pop is the shell's (<c>/api/admin/games/610/jackpot-pop</c>, a suit entry 5..8 alone: §8.4), its auto-lose dial too
/// (<c>/api/admin/games/610/auto-lose</c>, the Auto thua page alone). Any other game id is 404: the page is Hắc Hồng's alone.
/// </summary>
public static class AdminHacHongEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/hachong-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/hachong-preview";
    public const string ResultPath = "/api/admin/games/{id:int}/hachong-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminHacHongEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    /// <summary>The board of the newest round, or of the round numbered <paramref name="counter"/> (a round of the history the page opens).</summary>
    private static async Task<IResult> TableAsync(int id, long? counter, HttpContext http, BackofficeAuth auth, HacHongResultAdmin hacHong, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != HacHongResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (counter is < 1)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await hacHong.TableAsync(counter, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What three cards (<c>?cards=a,b,c</c>) would do to the newest round's real money.</summary>
    private static async Task<IResult> PreviewAsync(int id, string? cards, HttpContext http, BackofficeAuth auth, HacHongResultAdmin hacHong, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != HacHongResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Three(cards) is { } three
            ? TypedResults.Ok(await hacHong.PreviewAsync(three, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, HacHongResultAdmin hacHong, CancellationToken ct)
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

        if (id != HacHongResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetHacHongResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetHacHongResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Cards is not { } cards || !HacHongResultAdmin.IsSettable(cards) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await hacHong.SetAsync(
            cards, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new HacHongResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(int id, HttpContext http, BackofficeAuth auth, HacHongResultAdmin hacHong, CancellationToken ct)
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

        if (id != HacHongResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await hacHong.ClearAsync(session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>"a,b,c" as three different cards 0..51, or null.</summary>
    private static int[]? Three(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 8)
        {
            return null;
        }

        var cards = new List<int>();
        foreach (var part in text.Split(','))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var card))
            {
                return null;
            }

            cards.Add(card);
        }

        return HacHongResultAdmin.IsSettable(cards) ? [.. cards] : null;
    }

    public sealed record SetHacHongResultRequest(IReadOnlyList<int>? Cards, string? Note);

    public sealed record HacHongResultResponse(HacHongResultOverrideRow Result);
}

/// <summary>Hắc Hồng's admin block: its back-office service and endpoints.</summary>
internal sealed class HacHongAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<HacHongResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminHacHongEndpoints();
}
