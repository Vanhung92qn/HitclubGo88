using System.Globalization;
using System.Text.Json;
using Games.NumberGame;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Number Game 609 page, "Chỉnh cầu → Number Game 609" (the gen-B portals' Number Game, three balls of 75 — Mini 35 —
/// over six tables; docs/cong/go88/HOP-DONG-NUMBER-GAME.md):
/// <list type="bullet">
/// <item><c>GET /api/admin/games/609/numbergame-table?table=1</c> — one table's board: its newest round and three windows, its money per
///   gate, its real bettors, its last settled rounds, the pending set. Needs a session.</item>
/// <item><c>GET …/numbergame-preview?table=1&amp;balls=7,40,12</c> — what those balls would do to that round's money. Needs a session.</item>
/// <item><c>GET …/numbergame-best?table=1</c> — the three balls auto-lose would weigh highest ("Nhà lời nhất"). Needs a session.</item>
/// <item><c>POST …/numbergame-result</c> {table, balls, note?} — sets the balls the table's next round lays; <c>DELETE</c> clears it.
///   Superadmin + CSRF; audited; 409 <c>disabled</c> while public sign-up is open.</item>
/// </list>
/// The auto-lose dial is the shell's (<c>/api/admin/games/609/auto-lose</c>). Any other game id is 404: the page is 609's alone.
/// </summary>
public static class AdminNumberGameEndpoints
{
    public const string TablePath = "/api/admin/games/{id:int}/numbergame-table";
    public const string PreviewPath = "/api/admin/games/{id:int}/numbergame-preview";
    public const string BestPath = "/api/admin/games/{id:int}/numbergame-best";
    public const string ResultPath = "/api/admin/games/{id:int}/numbergame-result";

    private const int MaxNoteLength = 500;

    public static WebApplication MapAdminNumberGameEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(TablePath, TableAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PreviewPath, PreviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(BestPath, BestAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(ResultPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(ResultPath, ClearAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> TableAsync(
        int id, int table, HttpContext http, BackofficeAuth auth, NumberGameResultAdmin numberGame, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != NumberGameResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return NumberGameResultAdmin.IsTable(table)
            ? Results.Content(await numberGame.TableAsync((short)table, ct).ConfigureAwait(false), "application/json")
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    /// <summary>What the balls (<c>?balls=7,40,12</c>) would do to the table's newest round.</summary>
    private static async Task<IResult> PreviewAsync(
        int id, int table, string? balls, HttpContext http, BackofficeAuth auth, NumberGameResultAdmin numberGame, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != NumberGameResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return NumberGameResultAdmin.IsTable(table) && Laid((short)table, balls) is { } laid
            ? TypedResults.Ok(await numberGame.PreviewAsync((short)table, laid, ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    /// <summary>The draw the house keeps the most on, window by window, as auto-lose weighs them.</summary>
    private static async Task<IResult> BestAsync(
        int id, int table, HttpContext http, BackofficeAuth auth, NumberGameResultAdmin numberGame, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (id != NumberGameResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return NumberGameResultAdmin.IsTable(table)
            ? TypedResults.Ok(await numberGame.BestForTheHouseAsync((short)table, new NumberGameCryptoRandomSource(), ct).ConfigureAwait(false))
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, NumberGameResultAdmin numberGame, CancellationToken ct)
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

        if (id != NumberGameResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        SetNumberGameResultRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetNumberGameResultRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Balls is not { } balls || !NumberGameResultAdmin.IsTable(request.Table)
            || !NumberGameResultAdmin.AreBalls((short)request.Table, balls) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var pending = await numberGame.SetAsync(
            (short)request.Table, balls, session.Principal.UserId, session.Principal.Username, request.Note, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false);
        return pending is null
            ? AdminHttp.Error(StatusCodes.Status409Conflict, "disabled")
            : TypedResults.Ok(new NumberGameResultResponse(pending));
    }

    private static async Task<IResult> ClearAsync(
        int id, int table, HttpContext http, BackofficeAuth auth, NumberGameResultAdmin numberGame, CancellationToken ct)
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

        if (id != NumberGameResultAdmin.GameId)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        if (!NumberGameResultAdmin.IsTable(table))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var cleared = await numberGame.ClearAsync((short)table, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new { cleared });
    }

    /// <summary>"7,40,12" as one, two or three different balls of the table's board, or null.</summary>
    private static int[]? Laid(short table, string? text)
    {
        // Three balls of at most two digits and their commas: eight characters.
        if (string.IsNullOrEmpty(text) || text.Length > 16)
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

        return NumberGameResultAdmin.AreBalls(table, balls) ? [.. balls] : null;
    }

    public sealed record SetNumberGameResultRequest(int Table, IReadOnlyList<int>? Balls, string? Note);

    public sealed record NumberGameResultResponse(NumberGameResultOverrideRow Result);
}

/// <summary>Number Game 609's admin block: its back-office service and endpoints.</summary>
internal sealed class NumberGameAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder) => builder.Services.AddSingleton<NumberGameResultAdmin>();

    public void MapEndpoints(WebApplication app) => app.MapAdminNumberGameEndpoints();
}
