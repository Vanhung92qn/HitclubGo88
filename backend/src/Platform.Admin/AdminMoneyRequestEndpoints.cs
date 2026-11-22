using System.Text.Json;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The players' money requests at the admin page (docs/THIET-KE-NAP-RUT.md §4, V476):
/// <list type="bullet">
/// <item><c>POST /api/admin/money-adjustments/{id}/decide</c> — {approve, note}: approve a request awaiting a decision, or refuse it with
///   a note (required: the player reads it in the client's history). Needs a session, a superadmin, and the CSRF token. Audited. 202:
///   the worker moves the coins (a refused deposit request ends at once); 409 when the request awaits no decision.</item>
/// <item><c>GET /api/admin/money-requests/settings</c> — the rules a request is admitted under, and how many await. Needs a session.</item>
/// <item><c>POST /api/admin/money-requests/settings</c> — {open, depositLeast, depositMost, withdrawLeast, withdrawMost, pendingMost,
///   bankKey, accountName, accountNumber, bankBranch, bankNote}. Needs a session, a superadmin, and the CSRF token. Audited.</item>
/// </list>
/// The list of requests is <see cref="AdminPlayerEndpoints"/>' <c>GET /api/admin/money-adjustments?source=2&amp;status=0</c>.
/// </summary>
public static class AdminMoneyRequestEndpoints
{
    public const string DecidePath = "/api/admin/money-adjustments/{id:long}/decide";
    public const string SettingsPath = "/api/admin/money-requests/settings";

    public static WebApplication MapAdminMoneyRequestEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(DecidePath, DecideAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SettingsPath, SettingsAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SettingsPath, SetSettingsAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> DecideAsync(long id, HttpContext http, BackofficeAuth auth, MoneyAdjustmentAdmin money, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<DecideRequest>(http, ct).ConfigureAwait(false);
        if (request is null)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var note = request.Note?.Trim();
        if ((!request.Approve && string.IsNullOrEmpty(note)) || note is { Length: > MoneyAdjustmentAdmin.MaxReasonLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_note");
        }

        var decided = await money.DecideAsync(
            id, request.Approve, string.IsNullOrEmpty(note) ? null : note, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return decided == MoneyRequestDecideResult.Decided
            ? TypedResults.Json(new DecideResponse(id), AdminHttp.Json, statusCode: StatusCodes.Status202Accepted)
            : AdminHttp.Error(StatusCodes.Status409Conflict, "not_awaiting");
    }

    private static async Task<IResult> SettingsAsync(HttpContext http, BackofficeAuth auth, MoneyAdjustmentAdmin money, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await money.SettingsAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> SetSettingsAsync(HttpContext http, BackofficeAuth auth, MoneyAdjustmentAdmin money, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        var request = await ReadAsync<SettingsRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.PendingMost is < short.MinValue or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var rules = new MoneyRequestRules(
            request.Open, request.DepositLeast, request.DepositMost, request.WithdrawLeast, request.WithdrawMost, (short)request.PendingMost,
            (request.BankKey ?? string.Empty).Trim(), (request.AccountName ?? string.Empty).Trim(), (request.AccountNumber ?? string.Empty).Trim(),
            (request.BankBranch ?? string.Empty).Trim(), (request.BankNote ?? string.Empty).Trim());
        return await money.SetSettingsAsync(rules, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_settings");
    }

    // A superadmin with the CSRF token, or null — the reason is said by Denied.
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

    private const string DeniedKey = "money.denied";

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
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    public sealed record DecideRequest(bool Approve, string? Note);

    public sealed record DecideResponse(long OrderId);

    public sealed record SettingsRequest(
        bool Open, long DepositLeast, long DepositMost, long WithdrawLeast, long WithdrawMost, int PendingMost,
        string? BankKey, string? AccountName, string? AccountNumber, string? BankBranch, string? BankNote);
}
