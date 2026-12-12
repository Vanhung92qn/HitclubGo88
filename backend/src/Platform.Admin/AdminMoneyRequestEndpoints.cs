using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Admin;

/// <summary>
/// The players' money requests at the admin page (docs/THIET-KE-NAP-RUT.md §4, V476):
/// <list type="bullet">
/// <item><c>POST /api/admin/money-adjustments/{id}/decide</c> — {approve, note}: approve a request awaiting a decision, or refuse it with
///   a note (required: the player reads it in the client's history). Needs a session, a superadmin, and the CSRF token; an approval of
///   <see cref="StepUp.LargeAmount"/> or more, a step-up too (B6: 403 <c>step_up_required</c>, nothing written). Audited. 202: the worker
///   moves the coins (a refused deposit request ends at once); 409 when the request awaits no decision.</item>
/// <item><c>GET /api/admin/money-requests/settings</c> — the rules a request is admitted under, how many await, and every bank of the
///   catalog with its configuration. Needs a session.</item>
/// <item><c>POST /api/admin/money-requests/settings</c> — {open, depositLeast, depositMost, withdrawLeast, withdrawMost, pendingMost}.
///   Needs a session, a superadmin, the CSRF token and a step-up (B6). Audited.</item>
/// <item><c>POST /api/admin/money-requests/banks</c> — {key, depositOpen, withdrawOpen, accountName, accountNumber, bankBranch, bankNote,
///   sortOrder}: configures one bank (V478). Needs a session, a superadmin, the CSRF token and a step-up (B6). Audited.</item>
/// </list>
/// The list of requests is <see cref="AdminPlayerEndpoints"/>' <c>GET /api/admin/money-adjustments?source=2&amp;status=0</c>.
/// </summary>
public static class AdminMoneyRequestEndpoints
{
    public const string DecidePath = "/api/admin/money-adjustments/{id:long}/decide";
    public const string SettingsPath = "/api/admin/money-requests/settings";
    public const string BanksPath = "/api/admin/money-requests/banks";
    public const string QrPath = "/api/admin/money-requests/qr";

    public static WebApplication MapAdminMoneyRequestEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost(DecidePath, DecideAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Sometimes).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SettingsPath, SettingsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SettingsPath, SetSettingsAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BanksPath, SetBankAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(QrPath, QrAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    // The VietQR of a bank + account as a PNG — the admin's preview of what the deposit screen shows (made in-process, VietQr.cs).
    private static async Task<IResult> QrAsync(string? key, string? account, HttpContext http, BackofficeAuth auth, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var digits = new string((account ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (BankCatalog.Of(key) is not { } bank || digits.Length is < 1 or > VietQr.MostAccountDigits)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_bank");
        }

        return Results.Bytes(VietQr.Png(VietQr.Payload(bank.Bin, digits)), "image/png");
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

        // A large approval is a dangerous write (B6): a fresh TOTP code first. A request's amount is never changed once written (V475, V476
        // grant no UPDATE of it), so the amount read here is the one the decision moves. A refusal moves no coin of the house: no code.
        if (request.Approve && !writer.SteppedUp && StepUp.IsLarge(await money.AmountOfAsync(id, ct).ConfigureAwait(false) ?? 0))
        {
            return AdminHttp.StepUpRefusal(writer)!;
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

        // The deposit and withdrawal settings are a dangerous write (B6): a fresh TOTP code first.
        if (AdminHttp.StepUpRefusal(writer) is { } stepUp)
        {
            return stepUp;
        }

        var request = await ReadAsync<SettingsRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.PendingMost is < short.MinValue or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var rules = new MoneyRequestRules(
            request.Open, request.DepositLeast, request.DepositMost, request.WithdrawLeast, request.WithdrawMost, (short)request.PendingMost);
        return await money.SetSettingsAsync(rules, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_settings");
    }

    private static async Task<IResult> SetBankAsync(HttpContext http, BackofficeAuth auth, MoneyAdjustmentAdmin money, CancellationToken ct)
    {
        if (await WriterAsync(http, auth, ct).ConfigureAwait(false) is not { } writer)
        {
            return Denied(http);
        }

        // A bank's account is a dangerous write (B6): a fresh TOTP code first.
        if (AdminHttp.StepUpRefusal(writer) is { } stepUp)
        {
            return stepUp;
        }

        var request = await ReadAsync<BankRequest>(http, ct).ConfigureAwait(false);
        if (request is null || request.SortOrder is < short.MinValue or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // Digits only, as the account will be stored (and a VietQR needs); other texts trimmed.
        var bank = new MoneyRequestBankInput(
            (request.Key ?? string.Empty).Trim(), request.DepositOpen, request.WithdrawOpen,
            (request.AccountName ?? string.Empty).Trim(), new string((request.AccountNumber ?? string.Empty).Where(char.IsAsciiDigit).ToArray()),
            (request.BankBranch ?? string.Empty).Trim(), (request.BankNote ?? string.Empty).Trim(), (short)request.SortOrder);
        return await money.SetBankAsync(bank, writer.Principal.UserId, writer.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false)
            ? TypedResults.NoContent()
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_bank");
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

    public sealed record SettingsRequest(bool Open, long DepositLeast, long DepositMost, long WithdrawLeast, long WithdrawMost, int PendingMost);

    public sealed record BankRequest(
        string? Key, bool DepositOpen, bool WithdrawOpen, string? AccountName, string? AccountNumber, string? BankBranch, string? BankNote, int SortOrder);
}
