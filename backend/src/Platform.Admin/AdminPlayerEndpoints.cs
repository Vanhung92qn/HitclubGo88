using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Admin;

/// <summary>
/// The admin panel's player directory API (P8 Phase 2):
/// <list type="bullet">
/// <item><c>GET /api/admin/players</c> — a filtered, paged list with each player's balance. Query: search, kind, label,
///   status, page, size. Needs a session.</item>
/// <item><c>POST /api/admin/players/{id}/label</c> — {label: 1..7 | null} sets or clears the label. Needs a session, a
///   superadmin, and the CSRF token. Audited.</item>
/// <item><c>POST /api/admin/players/{id}/adjust</c> — {requestId, amount, reason}: an order to add (amount &gt; 0) or take
///   (amount &lt; 0) coins on the person's main account (docs/THIET-KE-NAP-RUT.md §2). Needs a session, a superadmin, and the
///   CSRF token; from <see cref="StepUp.LargeAmount"/> either way, a step-up too (B6: 403 <c>step_up_required</c>, nothing written —
///   the page sends the same request id again). Audited. 202 with the order's id: the worker carries it out, the page asks the order
///   until it is answered.</item>
/// <item><c>GET /api/admin/players/{id}/phone</c> — the player's verified number, its Telegram user and its links and unlinks
///   (docs/THIET-KE-XAC-MINH-SDT.md §9): in full for a superadmin, masked otherwise (the owner, 2026-11-25). Needs a session.</item>
/// <item><c>POST /api/admin/players/{id}/phone/unlink</c> — {reason}: removes the link for a player who lost their Telegram; the
///   worker tells the number's owner. Needs a session, a superadmin, and the CSRF token. Audited. 409 not_linked when there is none.</item>
/// <item><c>GET /api/admin/money-adjustments</c> — the newest orders, of one player (player), or one order (id, or code: the
///   transaction code the player reads, <see cref="MoneyCode"/>), of one source (source: 1 the admin's, 2 the players' requests) and
///   status (status); before pages back by id, size bounds the page. Every order carries its code. Needs a session. The players'
///   requests are decided at <see cref="AdminMoneyRequestEndpoints"/>.</item>
/// </list>
/// The label steers the card deals elsewhere (the game host's deal levers; the admin's dial: <see cref="AdminCardDealEndpoints"/>).
/// Shared plumbing: <see cref="AdminHttp"/>.
/// </summary>
public static class AdminPlayerEndpoints
{
    public const string ListPath = "/api/admin/players";
    public const string LabelPath = "/api/admin/players/{id:long}/label";
    public const string AdjustPath = "/api/admin/players/{id:long}/adjust";
    public const string AdjustmentsPath = "/api/admin/money-adjustments";
    public const string PhonePath = "/api/admin/players/{id:long}/phone";
    public const string UnlinkPhonePath = "/api/admin/players/{id:long}/phone/unlink";

    public static WebApplication MapAdminPlayerEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(ListPath, ListAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(LabelPath, SetLabelAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(AdjustPath, AdjustAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Sometimes).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AdjustmentsPath, AdjustmentsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PhonePath, PhoneAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(UnlinkPhonePath, UnlinkPhoneAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> AdjustAsync(long id, HttpContext http, BackofficeAuth auth, MoneyAdjustmentAdmin money, CancellationToken ct)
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

        AdjustRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<AdjustRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || request.RequestId == Guid.Empty)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // A range, not Math.Abs: long.MinValue has no absolute value and would throw.
        if (request.Amount is 0 or > MoneyAdjustmentStore.MostAmount or < -MoneyAdjustmentStore.MostAmount)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_amount");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is 0 or > MoneyAdjustmentAdmin.MaxReasonLength)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_reason");
        }

        // A large adjustment is a dangerous write (B6): a fresh TOTP code first. Refused before the order is written, so the same request
        // id sent again after the code is a first order, not a conflict.
        if (StepUp.IsLarge(request.Amount) && AdminHttp.StepUpRefusal(session) is { } stepUp)
        {
            return stepUp;
        }

        var ordered = await money.OrderAsync(
            request.RequestId, id, request.Amount, reason, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return ordered.Result switch
        {
            MoneyAdjustmentOrderResult.Ordered => TypedResults.Json(new AdjustResponse(ordered.OrderId!.Value), AdminHttp.Json, statusCode: StatusCodes.Status202Accepted),
            MoneyAdjustmentOrderResult.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            MoneyAdjustmentOrderResult.NotAPerson => AdminHttp.Error(StatusCodes.Status422UnprocessableEntity, "not_a_person"),
            MoneyAdjustmentOrderResult.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "request_conflict"),
            _ => throw new InvalidOperationException($"A money adjustment order came to {ordered.Result}, which no answer is written for."),
        };
    }

    private static async Task<IResult> AdjustmentsAsync(HttpContext http, BackofficeAuth auth, MoneyAdjustmentAdmin money, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var query = http.Request.Query;
        var orderId = ParseLong(query["id"]);

        // A transaction code names its one order; anything else that is not a code, or a code of another order than id, matches nothing.
        if (query["code"].ToString() is { Length: > 0 } code)
        {
            if (!MoneyCode.TryRead(code, out var coded) || (orderId is { } asked && asked != coded))
            {
                return Results.Content("[]", "application/json");
            }

            orderId = coded;
        }

        var list = await money.ListAsync(
                ParseLong(query["player"]), orderId, ParseLong(query["before"]), ParseInt(query["size"], 50), ct,
                ParseShort(query["source"]), ParseShort(query["status"]), ParseShort(query["direction"]))
            .ConfigureAwait(false);
        return Results.Content(list, "application/json");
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
            PageSize: ParseInt(query["size"], PlayerDirectory.DefaultPageSize),
            HasPhone: bool.TryParse(query["hasPhone"], out var hasPhone) ? hasPhone : null);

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

    private static async Task<IResult> PhoneAsync(long id, HttpContext http, BackofficeAuth auth, PhoneAdmin phones, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        // The full number for a superadmin only; anyone else reads it masked, events included.
        return TypedResults.Ok(await phones.ReadAsync(id, session.Principal.IsSuperadmin, ct).ConfigureAwait(false));
    }

    private static async Task<IResult> UnlinkPhoneAsync(long id, HttpContext http, BackofficeAuth auth, PhoneAdmin phones, CancellationToken ct)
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

        UnlinkPhoneRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<UnlinkPhoneRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await phones.UnlinkAsync(id, request?.Reason, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result.Outcome switch
        {
            PhoneUnlinkOutcome.Unlinked => TypedResults.Ok(new UnlinkPhoneResponse(result.EventId!.Value, result.Phone!)),
            PhoneUnlinkOutcome.NotLinked => AdminHttp.Error(StatusCodes.Status409Conflict, "not_linked"),
            _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_reason"),
        };
    }

    private static PlayerDto ToDto(PlayerRow row) =>
        new(row.Id, row.Username, row.DisplayName, row.Kind, row.Label, row.EffectiveLabel, row.Status, row.IsTestAccount, row.CreatedAt, row.Balance, row.Main, row.Phone);

    private static short? ParseShort(string? value) => short.TryParse(value, out var number) ? number : null;

    private static int ParseInt(string? value, int fallback) => int.TryParse(value, out var number) ? number : fallback;

    private static long? ParseLong(string? value) => long.TryParse(value, out var number) ? number : null;

    public sealed record PlayerDto(
        long Id, string Username, string DisplayName, short Kind, short? Label, short EffectiveLabel, short Status,
        bool IsTestAccount, DateTimeOffset CreatedAt, long Balance, long Main, string? Phone);

    public sealed record PlayersResponse(IReadOnlyList<PlayerDto> Items, long Total);

    public sealed record SetLabelRequest(int? Label);

    /// <summary>Why the admin removes the link (1 to 500 characters once trimmed).</summary>
    public sealed record UnlinkPhoneRequest(string? Reason);

    /// <summary>The event written and the number removed, masked.</summary>
    public sealed record UnlinkPhoneResponse(long EventId, string Phone);

    /// <summary>One click of the page: its own id (the same id is the same order), the signed amount, and why.</summary>
    public sealed record AdjustRequest(Guid RequestId, long Amount, string? Reason);

    public sealed record AdjustResponse(long OrderId);
}
