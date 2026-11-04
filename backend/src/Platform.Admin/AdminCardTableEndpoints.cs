using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin's own section for the card games (docs/THIET-KE-ADMIN-GAME-BAI.md), read-only:
/// <list type="bullet">
/// <item><c>GET /api/admin/card-tables/overview</c> — every card game at a glance: now (tables, rounds in play, who sits), and
///   since 00:00 of the business day (Vietnam time) the rounds that ended, the rake and what the people and the bots took.</item>
/// <item><c>GET /api/admin/card-tables</c> — every open table: its round in play, if any, and every seat taken there.</item>
/// <item><c>GET /api/admin/card-rounds</c> — the round history, newest first: by game, table, status, player, people only;
///   a page is the rounds below <c>before</c> (a round id).</item>
/// <item><c>GET /api/admin/card-rounds/{id}</c> — one round in full, and its record read by the game's own transcript: the
///   deal (every hand) and every step (<see cref="CardReplays"/>).</item>
/// </list>
/// Each needs a session.
/// </summary>
public static class AdminCardTableEndpoints
{
    public const string OverviewPath = "/api/admin/card-tables/overview";
    public const string TablesPath = "/api/admin/card-tables";
    public const string RoundsPath = "/api/admin/card-rounds";
    public const string RoundPath = "/api/admin/card-rounds/{id:long}";
    public const int RoundsPerPage = 50;

    public static WebApplication MapAdminCardTableEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(OverviewPath, OverviewAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TablesPath, TablesAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundsPath, RoundsAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundPath, RoundAsync).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> OverviewAsync(HttpContext http, BackofficeAuth auth, CardTablesAdmin cards, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var now = time.GetUtcNow();
        var since = calendar.StartOf(calendar.BusinessDayOf(now));
        var games = await cards.GlanceAsync(since, ct).ConfigureAwait(false);
        return TypedResults.Ok(new OverviewResponse(now, since, games));
    }

    private static async Task<IResult> TablesAsync(HttpContext http, BackofficeAuth auth, CardTablesAdmin cards, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var tables = await cards.OpenTablesAsync(ct).ConfigureAwait(false);
        return TypedResults.Ok(new TablesResponse(time.GetUtcNow(), tables));
    }

    private static async Task<IResult> RoundsAsync(HttpContext http, BackofficeAuth auth, CardRoundsAdmin rounds, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var query = http.Request.Query;
        var page = await rounds.RoundsAsync(
            new CardRoundQuery(
                GameId: short.TryParse(query["game"], out var game) ? game : null,
                TableId: long.TryParse(query["table"], out var table) ? table : null,
                Status: short.TryParse(query["status"], out var status) ? status : null,
                Player: query["player"].ToString(),
                PeopleOnly: query["people"] == "1",
                Before: long.TryParse(query["before"], out var before) ? before : null,
                Limit: RoundsPerPage),
            ct).ConfigureAwait(false);
        return TypedResults.Ok(new RoundsResponse(time.GetUtcNow(), page, page.Count == RoundsPerPage ? page[^1].RoundId : null));
    }

    private static async Task<IResult> RoundAsync(long id, HttpContext http, BackofficeAuth auth, CardRoundsAdmin rounds, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (await rounds.RoundAsync(id, ct).ConfigureAwait(false) is not { } round)
        {
            return AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
        }

        var replay = round is { RecordFormat: { } format, Record: { } record }
            ? CardReplays.Of(round.Line.GameId, format, record, round.Parameters)
            : null;
        return TypedResults.Ok(new RoundResponse(
            round.Line,
            round.Hold,
            round.RakeBasisPoints,
            round.RulesVersion,
            round.Parameters,
            round.Collected,
            round.QuarantinedAt,
            round.VoidedBy,
            round.VoidNote,
            replay));
    }

    /// <summary>The games at a glance, the moment of the read, and the business day's start the "today" numbers count from.</summary>
    public sealed record OverviewResponse(DateTimeOffset At, DateTimeOffset Since, IReadOnlyList<CardGameGlance> Games);

    /// <summary>Every open table, and the moment of the read.</summary>
    public sealed record TablesResponse(DateTimeOffset At, IReadOnlyList<CardOpenTable> Tables);

    /// <summary>A page of the round history, newest first; <paramref name="Next"/> is the <c>before</c> of the next page, null on the last.</summary>
    public sealed record RoundsResponse(DateTimeOffset At, IReadOnlyList<CardRoundLine> Rounds, long? Next);

    /// <summary>One round in full; <paramref name="Replay"/> is its record as the game reads it, null when it has none (not settled).</summary>
    public sealed record RoundResponse(
        CardRoundLine Round,
        long Hold,
        int RakeBasisPoints,
        int RulesVersion,
        string Parameters,
        long? Collected,
        DateTimeOffset? QuarantinedAt,
        string? VoidedBy,
        string? VoidNote,
        CardReplay? Replay);
}
