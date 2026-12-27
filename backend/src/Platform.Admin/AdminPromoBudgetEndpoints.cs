using System.Globalization;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The promotion budget at the admin panel ("Quỹ khuyến mãi", ticket 06 item 3; V842 over V775). The admin host moves no coin: it writes
/// the move and the worker's pass carries it out, so the page asks the move again until it is answered.
/// <list type="bullet">
/// <item><c>GET /api/admin/promo-budget</c> — what the budget holds, what the quests have been paid (all and today), how many moves wait,
///   and the newest moves.</item>
/// <item><c>GET /api/admin/promo-budget/moves?before=&amp;limit=</c> — the moves, newest first, by pages.</item>
/// <item><c>GET /api/admin/promo-budget/moves/{id}</c> — one move, for the page to ask until the worker answered it.</item>
/// <item><c>POST /api/admin/promo-budget/move</c> {requestId, amount, note} — 202 {id}: the move is written. The same request id with the
///   same content is the same move (the coins move once); with another content 409 <c>request_conflict</c>, nothing written. A large
///   amount asks for a fresh TOTP code first (<c>step_up_required</c>), as a player's adjustment does.</item>
/// </list>
/// Every write needs a session, a superadmin and the CSRF token, and is audited; every read needs a session.
/// </summary>
public static class AdminPromoBudgetEndpoints
{
    public static WebApplication MapAdminPromoBudgetEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/admin/promo-budget", BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/promo-budget/moves", MovesAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet("/api/admin/promo-budget/moves/{id:long}", MoveAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost("/api/admin/promo-budget/move", OrderAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Sometimes).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(HttpContext http, BackofficeAuth auth, PromoBudgetAdmin budget, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var board = await budget.BoardAsync(ct).ConfigureAwait(false);
        var moves = await budget.MovesAsync(null, 25, ct).ConfigureAwait(false);
        return Results.Content($"{{\"board\":{board},\"moves\":{moves},\"mostMove\":{MoneyLimits.MaxAbsoluteAmount}}}", "application/json");
    }

    private static async Task<IResult> MovesAsync(HttpContext http, BackofficeAuth auth, PromoBudgetAdmin budget, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        long? before = long.TryParse(http.Request.Query["before"], CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;
        var limit = int.TryParse(http.Request.Query["limit"], CultureInfo.InvariantCulture, out var asked) ? asked : 25;
        var moves = await budget.MovesAsync(before, limit, ct).ConfigureAwait(false);
        return Results.Content($"{{\"moves\":{moves}}}", "application/json");
    }

    private static async Task<IResult> MoveAsync(long id, HttpContext http, BackofficeAuth auth, PromoBudgetAdmin budget, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return await budget.MoveAsync(id, ct).ConfigureAwait(false) is { } move
            ? Results.Content($"{{\"move\":{move}}}", "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> OrderAsync(HttpContext http, BackofficeAuth auth, PromoBudgetAdmin budget, CancellationToken ct)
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

        MoveRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<MoveRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || request.RequestId == Guid.Empty)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // A range, not Math.Abs: long.MinValue has no absolute value and would throw.
        if (request.Amount is 0 or > MoneyLimits.MaxAbsoluteAmount or < -MoneyLimits.MaxAbsoluteAmount)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_amount");
        }

        var note = request.Note?.Trim() ?? string.Empty;
        if (note.Length is 0 or > PromoBudgetAdmin.MaxNoteLength)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_note");
        }

        // A large move is a dangerous write (B6): a fresh TOTP code first. Refused before the move is written, so the same request id sent
        // again after the code is a first move, not a conflict.
        if (StepUp.IsLarge(request.Amount) && AdminHttp.StepUpRefusal(session) is { } stepUp)
        {
            return stepUp;
        }

        var ordered = await budget.OrderAsync(
            request.RequestId, request.Amount, note, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false);
        return ordered.Result switch
        {
            PromoBudgetOrderResult.Ordered => TypedResults.Json(new MoveResponse(ordered.MoveId!.Value), AdminHttp.Json, statusCode: StatusCodes.Status202Accepted),
            PromoBudgetOrderResult.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "request_conflict"),
            // Not written here and not readable yet: the SAME request id again tells, never a new one (a new one is a second move).
            PromoBudgetOrderResult.NotKnown => AdminHttp.Error(StatusCodes.Status503ServiceUnavailable, "try_again"),
            _ => throw new InvalidOperationException($"A promo budget order came to {ordered.Result}, which no answer is written for."),
        };
    }

    private sealed record MoveRequest(Guid RequestId, long Amount, string? Note);

    private sealed record MoveResponse(long Id);
}
