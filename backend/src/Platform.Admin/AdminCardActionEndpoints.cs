using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin's actions over the card tables (docs/THIET-KE-ADMIN-GAME-BAI.md §7). Each POST needs a superadmin's session and
/// its CSRF token, and is audited (<see cref="CardTableActionsAdmin"/>); none moves money here:
/// <list type="bullet">
/// <item><c>POST /api/admin/card-tables/{id}/close</c> <c>{note?}</c> — asks the table's host to close it: the table voids and
///   refunds a round still playing, then closes.</item>
/// <item><c>POST /api/admin/card-rounds/{id}/void</c> <c>{note}</c> — orders the worker's operator void of a round
///   (quarantined, in doubt, or whose host is gone); <c>GET /api/admin/card-void-orders</c> — the orders and their answers.</item>
/// <item><c>POST /api/admin/card-games/{id}/switch</c> <c>{open, note?}</c> — opens or closes a card game: closed, its tables
///   deal no new round.</item>
/// <item><c>GET /api/admin/card-operations</c> — the operations page, read only: table servers and their switches, rounds that
///   need a look, table stacks holding chips, the newest buy-ins, reports, audited acts and reconciliation runs.</item>
/// </list>
/// </summary>
public static class AdminCardActionEndpoints
{
    public const string ClosePath = "/api/admin/card-tables/{id:long}/close";
    public const string VoidPath = "/api/admin/card-rounds/{id:long}/void";
    public const string OrdersPath = "/api/admin/card-void-orders";
    public const string SwitchPath = "/api/admin/card-games/{id:int}/switch";
    public const string OperationsPath = "/api/admin/card-operations";

    public const int LongestNote = 500;

    public static WebApplication MapAdminCardActionEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(ClosePath, CloseAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(VoidPath, VoidAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(OrdersPath, OrdersAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SwitchPath, SwitchAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(OperationsPath, OperationsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> CloseAsync(long id, HttpContext http, BackofficeAuth auth, CardTableActionsAdmin actions, CancellationToken ct)
    {
        var (session, refusal) = await SuperadminAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return refusal!;
        }

        if (await ReadAsync<NoteRequest>(http, ct).ConfigureAwait(false) is not { } request || request.Note is { Length: > LongestNote })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await actions.CloseTableAsync(id, request.Note?.Trim(), session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result == "none" ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : TypedResults.Ok(new ActionResponse(result));
    }

    private static async Task<IResult> VoidAsync(long id, HttpContext http, BackofficeAuth auth, CardTableActionsAdmin actions, CancellationToken ct)
    {
        var (session, refusal) = await SuperadminAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return refusal!;
        }

        // The note is kept on the round by its void (card_round.void_note): 1 to 500 characters.
        if (await ReadAsync<NoteRequest>(http, ct).ConfigureAwait(false) is not { Note: { } note } || string.IsNullOrWhiteSpace(note) || note.Trim().Length > LongestNote)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await actions.OrderVoidAsync(id, note, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result == "none" ? AdminHttp.Error(StatusCodes.Status404NotFound, "not_found") : TypedResults.Ok(new ActionResponse(result));
    }

    private static async Task<IResult> OrdersAsync(HttpContext http, BackofficeAuth auth, CardTableActionsAdmin actions, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return TypedResults.Ok(new OrdersResponse(await actions.VoidOrdersAsync(ct).ConfigureAwait(false)));
    }

    private static async Task<IResult> OperationsAsync(HttpContext http, BackofficeAuth auth, CardOperationsAdmin operations, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return TypedResults.Ok(await operations.ReadAsync(ct).ConfigureAwait(false));
    }

    private static async Task<IResult> SwitchAsync(int id, HttpContext http, BackofficeAuth auth, CardTableActionsAdmin actions, CancellationToken ct)
    {
        var (session, refusal) = await SuperadminAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return refusal!;
        }

        // A game's switch is a dangerous write (B6): a fresh TOTP code first.
        if (AdminHttp.StepUpRefusal(session) is { } stepUp)
        {
            return stepUp;
        }

        if (await ReadAsync<SwitchRequest>(http, ct).ConfigureAwait(false) is not { Open: { } open } request
            || request.Note is { Length: > LongestNote }
            || id is < 1 or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var outcome = await actions.SetSwitchAsync(
            (short)id, open, request.Note?.Trim(), session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return outcome.Result switch
        {
            "not_a_card_game" => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            "no_host" => AdminHttp.Error(StatusCodes.Status409Conflict, "no_host"),
            _ => TypedResults.Ok(new ActionResponse(outcome.Result)),
        };
    }

    // The session of a superadmin whose CSRF token holds; else the answer that refuses the call.
    private static async Task<(AdminSession? Session, IResult? Refusal)> SuperadminAsync(HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return (null, AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated"));
        }

        if (!session.Principal.IsSuperadmin)
        {
            return (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "forbidden"));
        }

        return AdminHttp.CsrfOk(http, session) ? (session, null) : (null, AdminHttp.Error(StatusCodes.Status403Forbidden, "csrf"));
    }

    private static async Task<T?> ReadAsync<T>(HttpContext http, CancellationToken ct)
        where T : class
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<T>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    public sealed record NoteRequest(string? Note);

    public sealed record SwitchRequest(bool? Open, string? Note);

    /// <summary>What the action did, in its own words (see <see cref="CardTableActionsAdmin"/>).</summary>
    public sealed record ActionResponse(string Result);

    public sealed record OrdersResponse(IReadOnlyList<CardVoidOrderLine> Orders);
}
