using System.Text.Json;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Tables;

namespace Platform.Admin;

/// <summary>
/// The admin panel's card-game intervention (P8, LAB; docs/THIET-KE-CAN-THIEP-GAME-BAI.md):
/// <list type="bullet">
/// <item><c>GET /api/admin/card-deal</c> — the page at once: the lab gate, each card game's bias, the named hands of each
///   game, the latest set hands and the latest steered rounds (each seat's rank, strength and net). Needs a session.</item>
/// <item><c>POST /api/admin/card-deal/bias/{id}</c> — {percent} sets a card game's bias, 0–100.</item>
/// <item><c>POST /api/admin/card-deal/ranks/{id}</c> — {test, bot, vip, other} sets the rank the game's bias gives each
///   label, 0–4 (docs/THIET-KE-BOT-GAME-BAI.md §7.2); 400 <c>out_of_bounds</c> when the database refuses one.</item>
/// <item><c>POST /api/admin/card-deal/set-hand</c> — {gameId, username, kind, note?} sets a one-round set hand (kind
///   <c>strongest</c>, <c>weakest</c> or <c>named:&lt;hand&gt;</c>); refused 409 while sign-up is open.</item>
/// <item><c>DELETE /api/admin/card-deal/set-hand/{id}</c> — cancels a set hand that still waits.</item>
/// </list>
/// Every change needs a superadmin and the CSRF token, and is audited.
/// </summary>
public static class AdminCardDealEndpoints
{
    public const string PagePath = "/api/admin/card-deal";
    public const string BiasPath = "/api/admin/card-deal/bias/{id:int}";
    public const string RanksPath = "/api/admin/card-deal/ranks/{id:int}";
    public const string SetHandPath = "/api/admin/card-deal/set-hand";
    public const string CancelPath = "/api/admin/card-deal/set-hand/{id:long}";

    private const int MaxNoteLength = 500;
    private const int MaxUsernameLength = 64;
    private const int Listed = 50;

    public static WebApplication MapAdminCardDealEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(PagePath, PageAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(BiasPath, SetBiasAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(RanksPath, SetRanksAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SetHandPath, SetHandAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapDelete(CancelPath, CancelAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> PageAsync(HttpContext http, BackofficeAuth auth, CardDealAdmin cards, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var bias = await cards.BiasAsync(ct).ConfigureAwait(false);
        var setHands = await cards.SetHandsAsync(Listed, ct).ConfigureAwait(false);
        var steered = await cards.SteeredAsync(Listed, ct).ConfigureAwait(false);
        return TypedResults.Ok(new PageResponse(
            cards.LabClosed,
            [.. bias.Select(row => new BiasDto(row.GameId, row.Percent, row.UpdatedBy, row.UpdatedAt, RanksOf(row.Ranks)))],
            CardDealAdmin.NamedHands.ToDictionary(game => game.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), game => game.Value),
            [.. setHands.Select(row => new SetHandDto(
                row.Id, row.GameId, row.PlayerId, row.Username, row.Kind, row.Status, row.CreatedBy, row.CreatedAt, row.Note, row.AppliedRoundId, row.AppliedAt))],
            [.. steered.Select(round => new SteeredDto(
                round.RoundId, round.GameId, round.Lever, round.SetHandId, round.Goal, round.Candidates, round.Reached, round.At, round.RoundStatus,
                [.. round.Seats.Select(seat => new SteeredSeatDto(seat.Seat, seat.PlayerId, seat.Username, seat.Rank, seat.Strength, seat.Net))]))]));
    }

    private static async Task<IResult> SetBiasAsync(int id, HttpContext http, BackofficeAuth auth, CardDealAdmin cards, CancellationToken ct)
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

        SetBiasRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetBiasRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.Percent is not (>= 0 and <= 100) || id is < short.MinValue or > short.MaxValue)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var set = await cards.SetBiasAsync(
            (short)id, request.Percent.Value, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return set ? TypedResults.Ok(new BiasResponse(request.Percent.Value)) : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> SetRanksAsync(int id, HttpContext http, BackofficeAuth auth, CardDealAdmin cards, CancellationToken ct)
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

        RanksDto? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<RanksDto>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        // The values that do not fit a smallint are a bad request; their bounds are the database's to say.
        static bool Small(int value) => value is >= short.MinValue and <= short.MaxValue;
        if (request is null || id is < short.MinValue or > short.MaxValue || !Small(request.Test) || !Small(request.Bot) || !Small(request.Vip) || !Small(request.Other))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var ranks = new CardLabelRanks((short)request.Test, (short)request.Bot, (short)request.Vip, (short)request.Other);
        return await cards.SetRanksAsync((short)id, ranks, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false) switch
        {
            CardRanksSetResult.Ok => TypedResults.Ok(RanksOf(ranks)),
            CardRanksSetResult.NotACardGame => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds"),
        };
    }

    private static RanksDto RanksOf(CardLabelRanks ranks) => new(ranks.Test, ranks.Bot, ranks.Vip, ranks.Other);

    private static async Task<IResult> SetHandAsync(HttpContext http, BackofficeAuth auth, CardDealAdmin cards, CancellationToken ct)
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

        SetHandRequest? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SetHandRequest>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request?.GameId is not (>= short.MinValue and <= short.MaxValue) || string.IsNullOrWhiteSpace(request.Username)
            || request.Username.Length > MaxUsernameLength || string.IsNullOrEmpty(request.Kind) || request.Note is { Length: > MaxNoteLength })
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var result = await cards.SetHandAsync(
            (short)request.GameId.Value, request.Username.Trim(), request.Kind, request.Note, session.Principal.UserId, session.Principal.Username,
            http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return result switch
        {
            CardSetHandResult.Ok => TypedResults.Ok(new SetHandResponse("pending")),
            CardSetHandResult.Disabled => AdminHttp.Error(StatusCodes.Status409Conflict, "disabled"),
            CardSetHandResult.NoSuchPlayer => AdminHttp.Error(StatusCodes.Status404NotFound, "no_such_player"),
            CardSetHandResult.NotACardGame => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "unknown_hand"),
        };
    }

    private static async Task<IResult> CancelAsync(long id, HttpContext http, BackofficeAuth auth, CardDealAdmin cards, CancellationToken ct)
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

        var cancelled = await cards.CancelSetHandAsync(id, session.Principal.UserId, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new CancelResponse(cancelled));
    }

    public sealed record BiasDto(short GameId, short Percent, string? UpdatedBy, DateTimeOffset? UpdatedAt, RanksDto Ranks);

    /// <summary>The rank a game's bias gives each label, 0–4, on the wire both ways.</summary>
    public sealed record RanksDto(int Test, int Bot, int Vip, int Other);

    public sealed record SetHandDto(
        long Id, short GameId, long PlayerId, string Username, string Kind, short Status, string CreatedBy, DateTimeOffset CreatedAt, string? Note,
        long? AppliedRoundId, DateTimeOffset? AppliedAt);

    public sealed record SteeredSeatDto(int Seat, long PlayerId, string? Username, int Rank, long Strength, long? Net);

    public sealed record SteeredDto(
        long RoundId, short GameId, short Lever, long? SetHandId, string Goal, int Candidates, bool Reached, DateTimeOffset At, short? RoundStatus,
        IReadOnlyList<SteeredSeatDto> Seats);

    public sealed record PageResponse(
        bool LabClosed, IReadOnlyList<BiasDto> Bias, IReadOnlyDictionary<string, IReadOnlyList<string>> NamedHands, IReadOnlyList<SetHandDto> SetHands,
        IReadOnlyList<SteeredDto> Steered);

    public sealed record SetBiasRequest(int? Percent);

    public sealed record BiasResponse(int Percent);

    public sealed record SetHandRequest(int? GameId, string? Username, string? Kind, string? Note);

    public sealed record SetHandResponse(string Status);

    public sealed record CancelResponse(bool Cancelled);
}
