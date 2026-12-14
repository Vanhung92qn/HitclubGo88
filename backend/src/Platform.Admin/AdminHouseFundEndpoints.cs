using System.Text.Json;
using Platform.Core.Ledger;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting;

namespace Platform.Admin;

/// <summary>
/// The admin panel's house funds (V582; Tài Xỉu MD5 step M4, the portals' lead's approval of its plan) — for a game this portal's hosts
/// serve alone (<see cref="PortalGames"/>; docs/cong/README.md §6): any other game is 404 here, whatever the page shows.
/// <list type="bullet">
/// <item><c>GET /api/admin/games/{id}/house-fund</c> — the fund's balance, the live round's sid, md5 and reserve (never its drawn dice),
///   the last twenty moves with their answers. Needs a session.</item>
/// <item><c>POST /api/admin/games/{id}/house-fund/moves</c> — {requestId, amount, note}: asks the worker to move coins between the house's
///   capital and the fund (+ fills it, − empties it). Needs a session, a superadmin, the CSRF token and a step-up every time (a fund's
///   move is always a large write); audited with the move in one transaction. 202 with the move's id: the worker carries it out — or
///   refuses a move out that the fund's balance, read under its lock, cannot pay — and the page reads its answer back. The same request
///   sent again is its move again (202); the same request id with another move is 409 <c>request_conflict</c>.</item>
/// </list>
/// </summary>
public static class AdminHouseFundEndpoints
{
    public const string BoardPath = "/api/admin/games/{id:int}/house-fund";
    public const string MovesPath = "/api/admin/games/{id:int}/house-fund/moves";

    public static WebApplication MapAdminHouseFundEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet(BoardPath, BoardAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(MovesPath, MoveAsync).Access(AdminLevel.SuperadminWrite, AdminStepUp.Always).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> BoardAsync(int id, HttpContext http, BackofficeAuth auth, PortalGames games, HouseFundAdmin funds, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (!Served(games, id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        return await funds.BoardAsync((short)id, ct).ConfigureAwait(false) is { } board
            ? Results.Content(board, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> MoveAsync(int id, HttpContext http, BackofficeAuth auth, PortalGames games, HouseFundAdmin funds, CancellationToken ct)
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

        // A fund's move is a dangerous write whatever its size (B6): a fresh TOTP code first, before the body is read. Refused before the
        // move is written, so the same request id sent again after the code is a first request, not a conflict.
        if (AdminHttp.StepUpRefusal(session) is { } stepUp)
        {
            return stepUp;
        }

        if (!Served(games, id))
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        MoveRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<MoveRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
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
        if (request.Amount is 0 or > MoneyLimits.MaxAbsoluteAmount or < -MoneyLimits.MaxAbsoluteAmount)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_amount");
        }

        var note = request.Note?.Trim() ?? string.Empty;
        if (note.Length is 0 or > HouseFundAdmin.MaxNoteLength)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_note");
        }

        var requested = await funds.RequestAsync(
                request.RequestId, (short)id, request.Amount, note, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct)
            .ConfigureAwait(false);
        return requested.Result switch
        {
            HouseFundMoveRequestResult.Requested or HouseFundMoveRequestResult.Replayed =>
                TypedResults.Json(new MoveResponse(requested.MoveId!.Value), AdminHttp.Json, statusCode: StatusCodes.Status202Accepted),
            HouseFundMoveRequestResult.NotFound => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            HouseFundMoveRequestResult.Conflict => AdminHttp.Error(StatusCodes.Status409Conflict, "request_conflict"),
            _ => throw new InvalidOperationException($"A house fund move request came to {requested.Result}, which no answer is written for."),
        };
    }

    // A game id of the route is an int; a portal's game is a smallint.
    private static bool Served(PortalGames games, int id) => id is >= short.MinValue and <= short.MaxValue && games.Serves((short)id);

    public sealed record MoveRequest(Guid RequestId, long Amount, string? Note);

    /// <param name="Id">The move's id: the page finds its answer on the board.</param>
    public sealed record MoveResponse(long Id);
}
