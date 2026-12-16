using System.Globalization;
using System.Text.Json;
using Games.Keno.TwentyOfEighty;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Keno 2415 page, "Chỉnh cầu → Keno 2415" (the gen-B portals' Keno, 20 balls of 80; docs/cong/go88/HOP-DONG-KENO.md):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/2415/keno80-table</c> — the board: the newest round (its balls only once its bets are closed), its money per gate,
///   its real bettors, the last settled rounds, the pending set. Needs a session.</item>
/// <item><c>GET …/keno80-preview?balls=1,2,…</c> — what twenty balls would do to the newest round's money. Needs a session.</item>
/// <item><c>GET …/keno80-best</c> — the house's best of the fair draws auto-lose weighs ("Nhà lời nhất"). Needs a session.</item>
/// <item><c>POST …/keno80-result</c> {balls, note?} — sets the twenty balls the next close lays; <c>DELETE</c> clears it. Superadmin + CSRF; audited;
///   409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The auto-lose dial is the shell's (<c>/api/admin/games/2415/auto-lose</c>). Any other game id is 404: the page is Keno 2415's alone.
/// </summary>
public static class AdminKenoTwentyOfEightyEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/keno80-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/keno80-preview";
    public const string BestPath = "/api/admin/games/{id:int}/keno80-best";
    public const string ResultPath = "/api/admin/games/{id:int}/keno80-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminKenoTwentyOfEightyEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BestPath, BestAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> TableAsync(int id, HttpContext http, BackofficeAuth auth, KenoTwentyOfEightyResultAdmin keno, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != KenoTwentyOfEightyResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Results.Content(await keno.TableAsync(ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>What twenty balls (<c>?balls=1,2,…</c>) would do to the newest round's money.</summary>
    private static async Task<IResult> PreviewAsync(int id, string? balls, HttpContext http, BackofficeAuth auth, KenoTwentyOfEightyResultAdmin keno, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != KenoTwentyOfEightyResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return Twenty(balls) is { } twenty
            ? TypedResults.Ok(await keno.PreviewAsync(twenty, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    /// <summary>The draw the house keeps the most on of the fair draws auto-lose weighs.</summary>
    private static async Task<IResult> BestAsync(int id, HttpContext http, BackofficeAuth auth, KenoTwentyOfEightyResultAdmin keno, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != KenoTwentyOfEightyResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return TypedResults.Ok(await keno.BestForTheHouseAsync(new TwentyOfEightyCryptoRandomSource(), ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, KenoTwentyOfEightyResultAdmin keno, CancellationToken ct)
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

        if (id != KenoTwentyOfEightyResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetKenoTwentyOfEightyResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetKenoTwentyOfEightyResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Balls is not { } balls || !KenoTwentyOfEightyResultAdmin.IsTwenty(balls) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await keno.SetAsync(
            balls, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new KenoTwentyOfEightyResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(int id, HttpContext http, BackofficeAuth auth, KenoTwentyOfEightyResultAdmin keno, CancellationToken ct)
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

        if (id != KenoTwentyOfEightyResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var cleared = await keno.ClearAsync(session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>"1,2,…" as twenty different balls of 1..80, or null.</summary>
    private static int[]? Twenty(string? text)
    {
        // Twenty balls of at most two digits and their commas: 59 characters.
        if (string.IsNullOrEmpty(text) || text.Length > 64)
        {
            return null;
        }

        var balls = new List<int>();
        foreach (var part in text.Split(','))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var ball))
            {
                return null;
            }

            balls.Add(ball);
        }

        return KenoTwentyOfEightyResultAdmin.IsTwenty(balls) ? [.. balls] : null;
    }

    public sealed record SetKenoTwentyOfEightyResultRequest(IReadOnlyList<int>? Balls, string? Note);

    public sealed record KenoTwentyOfEightyResultResponse(KenoTwentyOfEightyResultOverrideRow Result);
}

/// <summary>Keno 2415's admin block: its back-office service and endpoints.</summary>
internal sealed class KenoTwentyOfEightyAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<KenoTwentyOfEightyResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminKenoTwentyOfEightyEndpoints();
}
