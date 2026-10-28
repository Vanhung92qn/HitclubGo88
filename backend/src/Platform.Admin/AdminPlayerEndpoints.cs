using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin panel's player directory API (P8 Phase 2):
/// <list type="bullet">
/// <item><c>GET /api/admin/players</c> — a filtered, paged list with each player's balance. Query: search, kind, label,
///   status, page, size. Needs a session.</item>
/// <item><c>POST /api/admin/players/{id}/label</c> — {label: 1..7 | null} sets or clears the label. Needs a session, a
///   superadmin, and the CSRF token. Audited.</item>
/// </list>
/// The label steers the card deals elsewhere (the game host's deal levers; the admin's dial: <see cref="AdminCardDealEndpoints"/>).
/// Shared plumbing: <see cref="AdminHttp"/>.
/// </summary>
public static class AdminPlayerEndpoints
{
    public const string ListPath = "/api/admin/players";
    public const string LabelPath = "/api/admin/players/{id:long}/label";

    public static WebApplication MapAdminPlayerEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ListPath, ListAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(LabelPath, SetLabelAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> ListAsync(HttpContext http, BackofficeAuth auth, PlayerDirectory players, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var query = http.Request.Query;
        var filter = new PlayerFilter(
            Search: query["search"].ToString(),
            Kind: ParseShort(query["kind"]),
            Label: ParseShort(query["label"]),
            Status: ParseShort(query["status"]),
            Page: ParseInt(query["page"], 1),
            PageSize: ParseInt(query["size"], PlayerDirectory.DefaultPageSize));

        var page = await players.ListAsync(filter, ct).ConfigureAwait(false);
        var items = page.Items.Select(ToDto).ToArray();
        return TypedResults.Ok(new PlayersResponse(items, page.Total));
    }

    private static async Task<IResult> SetLabelAsync(long id, HttpContext http, BackofficeAuth auth, PlayerDirectory players, CancellationToken ct)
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

        SetLabelRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetLabelRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // The label is a closed-list code 1..3, 5..7 (code 4 'marketing' was removed in V042), or null to clear it
        // (the player then inherits its chip from kind).
        if (request.Label is { } code && (code is < 1 or > 7 or 4))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_label");
        }

        var changed = await players.SetLabelAsync(
            id, (short?)request.Label, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return changed ? TypedResults.NoContent() : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static PlayerDto ToDto(PlayerRow row) =>
        new(row.Id, row.Username, row.DisplayName, row.Kind, row.Label, row.EffectiveLabel, row.Status, row.IsTestAccount, row.CreatedAt, row.Balance);

    private static short? ParseShort(string? value) => short.TryParse(value, out var number) ? number : null;

    private static int ParseInt(string? value, int fallback) => int.TryParse(value, out var number) ? number : fallback;

    public sealed record PlayerDto(
        long Id, string Username, string DisplayName, short Kind, short? Label, short EffectiveLabel, short Status,
        bool IsTestAccount, DateTimeOffset CreatedAt, long Balance);

    public sealed record PlayersResponse(IReadOnlyList<PlayerDto> Items, long Total);

    public sealed record SetLabelRequest(int? Label);
}
