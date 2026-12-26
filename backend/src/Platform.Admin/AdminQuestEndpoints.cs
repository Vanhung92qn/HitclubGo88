using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The quests at the admin panel ("Nhiệm vụ", ticket 06 item 2; V841 over V775's catalog). The admin host writes through SECURITY DEFINER
/// functions with an audit row; the Api reads the catalog at every board, so a change is on the players' screens at their next read —
/// nothing to deploy, nothing to build.
/// <list type="bullet">
/// <item><c>GET /api/admin/quests</c> — every quest in the board's order, with what it has paid in all and today, and the rules the page
///   shows (the caps, the measures, the words the client reads as a top-up).</item>
/// <item><c>POST /api/admin/quests</c> {code, daily, title, content, measure, games?, cardTables, target, reward, lobbyGameId?, enabled} —
///   a quest added at the end of its group. 200 {id}; 400 {code} when a field cannot be one; 409 when the catalog is full.</item>
/// <item><c>POST /api/admin/quests/{id}/update</c> — the same body without <c>daily</c>: a quest never changes group (its claims carry it).</item>
/// <item><c>POST /api/admin/quests/{id}/enabled</c> {enabled} · <c>POST /api/admin/quests/{id}/move</c> {up} ·
///   <c>POST /api/admin/quests/{id}/delete</c> (409 <c>claimed</c> when somebody has been paid for it: turn it off instead).</item>
/// <item><c>GET /api/admin/quests/claims?quest=&amp;before=&amp;limit=</c> — who has been paid, newest first, by pages.</item>
/// </list>
/// Every write needs a session, a superadmin and the CSRF token, and is audited; every read needs a session.
/// </summary>
public static class AdminQuestEndpoints
{
    private const string DeniedKey = "quest.denied";

    public static WebApplication MapAdminQuestEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/admin/quests", ListAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/quests/claims", ClaimsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/quests", AddAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/quests/{id:int}/update", UpdateAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/quests/{id:int}/enabled", EnabledAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/quests/{id:int}/move", MoveAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/quests/{id:int}/delete", DeleteAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ListAsync(HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var list = await quests.ListAsync(ct).ConfigureAwait(false);
        var rules = System.Text.Json.JsonSerializer.Serialize(new
        {
            mostQuests = QuestCatalogAdmin.MostQuests,
            mostClaims = QuestCatalogAdmin.MostClaims,
            mostGames = 50,
            mostTitle = 60,
            mostContent = 200,
            mostReward = 1000000000,
            topUpWords = QuestCatalogAdmin.TopUpWords,
        });
        return Results.Content($"{{\"rules\":{rules},\"quests\":{list}}}", "application/json");
    }

    private static async Task<IResult> ClaimsAsync(HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        short? quest = short.TryParse(http.Request.Query["quest"], System.Globalization.CultureInfo.InvariantCulture, out var id) && id >= 1 ? id : null;
        DateTimeOffset? before = DateTimeOffset.TryParse(
            http.Request.Query["before"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var at)
            ? at
            : null;
        var limit = int.TryParse(http.Request.Query["limit"], System.Globalization.CultureInfo.InvariantCulture, out var asked) ? asked : 50;
        var claims = await quests.ClaimsAsync(quest, before, limit, ct).ConfigureAwait(false);
        return Results.Content($"{{\"claims\":{claims}}}", "application/json");
    }

    private static async Task<IResult> AddAsync(HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<QuestRequest>(http, ct).ConfigureAwait(false) is not { } request)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Changed(await quests.AddAsync(
            FieldsOf(request, request.Daily ?? false), writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> UpdateAsync(int id, HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<QuestRequest>(http, ct).ConfigureAwait(false) is not { } request || id is < 1 or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // The group is not the page's to change: whatever it sends, the update leaves lobby.quest.daily as it stands.
        return Changed(await quests.UpdateAsync(
            (short)id, FieldsOf(request, daily: false), writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> EnabledAsync(int id, HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<EnabledRequest>(http, ct).ConfigureAwait(false) is not { } request || id is < 1 or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Changed(await quests.SetEnabledAsync(
            (short)id, request.Enabled, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> MoveAsync(int id, HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (await ReadAsync<MoveRequest>(http, ct).ConfigureAwait(false) is not { } request || id is < 1 or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Changed(await quests.MoveAsync((short)id, request.Up, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> DeleteAsync(int id, HttpContext http, BackofficeAuth auth, QuestCatalogAdmin quests, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        if (id is < 1 or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Changed(await quests.DeleteAsync((short)id, writer.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false));
    }

    // A request as the store's fields; a measure or an id past smallint is left to the store's own refusal.
    private static QuestFields FieldsOf(QuestRequest request, bool daily) =>
        new(
            request.Code ?? string.Empty,
            daily,
            request.Title ?? string.Empty,
            request.Content ?? string.Empty,
            request.Measure is { } measure && measure is >= short.MinValue and <= short.MaxValue ? (short)measure : (short)0,
            request.Games is { } games ? [.. games.Select(game => game is >= short.MinValue and <= short.MaxValue ? (short)game : (short)0)] : null,
            request.CardTables ?? false,
            request.Target ?? 0,
            request.Reward ?? 0,
            string.IsNullOrWhiteSpace(request.LobbyGameId) ? null : request.LobbyGameId.Trim(),
            request.Enabled ?? false);

    // A change's outcome as HTTP: done, with the quest's id (200); no such quest (404); a refusal's code (400); the catalog full or the
    // quest claimed (409).
    private static IResult Changed(QuestCatalogResult result) => result.Outcome switch
    {
        QuestCatalogOutcome.Done => TypedResults.Json(new QuestResponse(result.Id ?? 0), AdminHttp.Json),
        QuestCatalogOutcome.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
        QuestCatalogOutcome.Refused => AdminHttp.Error(StatusCodes.Status400BadRequest, result.Reason ?? "bad_request"),
        QuestCatalogOutcome.Claimed => AdminHttp.Error(StatusCodes.Status409Conflict, "claimed"),
        _ => AdminHttp.Error(StatusCodes.Status409Conflict, "full"),
    };

    private static async Task<AdminSession?> WriterAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null || !session.Principal.IsSuperadmin || !AdminHttp.CsrfOk(http, session))
        {
            http.Items[DeniedKey] = session is null ? "unauthenticated" : !session.Principal.IsSuperadmin ? "forbidden" : "csrf";
            return null;
        }

        return session;
    }

    private static Microsoft.AspNetCore.Http.HttpResults.JsonHttpResult<AdminHttp.ErrorResponse> Denied(HttpContext http) => (http.Items[DeniedKey] as string) switch
    {
        "unauthenticated" => AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"),
        "csrf" => AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"),
        _ => AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"),
    };

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>A quest as the page sends it; <c>Daily</c> is read at an add alone, <c>Games</c> null means every game.</summary>
    public sealed record QuestRequest(
        string? Code,
        bool? Daily,
        string? Title,
        string? Content,
        int? Measure,
        int[]? Games,
        bool? CardTables,
        long? Target,
        long? Reward,
        string? LobbyGameId,
        bool? Enabled);

    public sealed record EnabledRequest(bool Enabled);

    public sealed record MoveRequest(bool Up);

    public sealed record QuestResponse(short Id);
}
