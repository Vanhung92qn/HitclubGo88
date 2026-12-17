using System.Globalization;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Hosting.Modules;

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
/// <item><c>GET /api/admin/card-stats?from=&amp;to=&amp;game=</c> — business day by business day, and stake by stake, over
///   [from, to] (Vietnam time; the last 7 days by default, none before the oldest day the compaction leaves whole — <see cref="AdminDays"/>).</item>
/// <item><c>GET /api/admin/card-players?from=&amp;to=&amp;game=&amp;search=&amp;bots=1</c> — the players of the card games over
///   the range, most rounds first.</item>
/// <item><c>GET /api/admin/card-tables/{id}/live</c> — a table's round in play, every hand of it, as its host last wrote it;
///   each call asks the watch again, and the host writes only while it is asked (docs/THIET-KE-ADMIN-GAME-BAI.md §7).</item>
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
    public const string StatsPath = "/api/admin/card-stats";
    public const string PlayersPath = "/api/admin/card-players";
    public const string LivePath = "/api/admin/card-tables/{id:long}/live";
    public const int DefaultDays = 7;

    public static WebApplication MapAdminCardTableEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(OverviewPath, OverviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(TablesPath, TablesAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundsPath, RoundsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(RoundPath, RoundAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(StatsPath, StatsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PlayersPath, PlayersAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(LivePath, LiveAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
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
            replay,
            round.HousePaid));
    }

    private static async Task<IResult> StatsAsync(HttpContext http, BackofficeAuth auth, CardStatsAdmin stats, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (RangeOf(http, calendar, time) is not { } range)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var game = GameOf(http);
        var days = await stats.DaysAsync(range.Days, game, ct).ConfigureAwait(false);
        var stakes = await stats.StakesAsync(range.Days[0].Since, range.Days[^1].Until, game, ct).ConfigureAwait(false);
        return TypedResults.Ok(new StatsResponse(range.From, range.To, days, stakes));
    }

    private static async Task<IResult> PlayersAsync(HttpContext http, BackofficeAuth auth, CardStatsAdmin stats, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (RangeOf(http, calendar, time) is not { } range)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var players = await stats.PlayersAsync(
            range.Days[0].Since,
            range.Days[^1].Until,
            GameOf(http),
            http.Request.Query["search"].ToString(),
            http.Request.Query["bots"] == "1",
            ct).ConfigureAwait(false);
        return TypedResults.Ok(new PlayersResponse(range.From, range.To, players));
    }

    private static async Task<IResult> LiveAsync(long id, HttpContext http, BackofficeAuth auth, CardTableActionsAdmin actions, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var view = await actions.WatchAsync(id, session.Principal.Username, ct).ConfigureAwait(false);
        var replay = view is { GameId: { } game, RecordFormat: { } format, Record: { } record }
            ? CardReplays.Of(game, format, record, view.Parameters)
            : null;
        return TypedResults.Ok(new LiveResponse(view.At, view.TableId, view.Open, view.GameId, view.RoundId, view.WrittenAt, replay));
    }

    // The business days [from, to] of the query, each with the instants it runs over (the calendar's, Vietnam time): the last
    // DefaultDays days to today when neither is given; null when a date does not read, or the span is not one a page of raw rows
    // answers (AdminDays: in order, none before the oldest day the compaction leaves whole).
    private static (DateOnly From, DateOnly To, CardStatsDay[] Days)? RangeOf(HttpContext http, BusinessCalendar calendar, TimeProvider time)
    {
        var today = calendar.BusinessDayOf(time.GetUtcNow());
        var query = http.Request.Query;
        DateOnly from, to;
        if (string.IsNullOrEmpty(query["from"]) && string.IsNullOrEmpty(query["to"]))
        {
            (from, to) = (today.AddDays(1 - DefaultDays), today);
        }
        else if (!DateOnly.TryParseExact(query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out from)
            || !DateOnly.TryParseExact(query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out to))
        {
            return null;
        }

        if (!AdminDays.Answers(from, to, today))
        {
            return null;
        }

        var days = new CardStatsDay[to.DayNumber - from.DayNumber + 1];
        for (var i = 0; i < days.Length; i++)
        {
            var day = from.AddDays(i);
            days[i] = new CardStatsDay(day, calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        }

        return (from, to, days);
    }

    private static short? GameOf(HttpContext http) => short.TryParse(http.Request.Query["game"], out var game) && game > 0 ? game : null;

    /// <summary>The games at a glance, the moment of the read, and the business day's start the "today" numbers count from.</summary>
    public sealed record OverviewResponse(DateTimeOffset At, DateTimeOffset Since, IReadOnlyList<CardGameGlance> Games);

    /// <summary>Every open table, and the moment of the read.</summary>
    public sealed record TablesResponse(DateTimeOffset At, IReadOnlyList<CardOpenTable> Tables);

    /// <summary>A page of the round history, newest first; <paramref name="Next"/> is the <c>before</c> of the next page, null on the last.</summary>
    public sealed record RoundsResponse(DateTimeOffset At, IReadOnlyList<CardRoundLine> Rounds, long? Next);

    /// <summary>The business days [<paramref name="From"/>, <paramref name="To"/>]: game by game each day, and stake by stake over all of them.</summary>
    public sealed record StatsResponse(DateOnly From, DateOnly To, IReadOnlyList<CardDayStat> Days, IReadOnlyList<CardStakeStat> Stakes);

    /// <summary>
    /// A table watched live: open or not, and the round in play as its host last wrote it — <paramref name="WrittenAt"/> on the
    /// database's clock, as <paramref name="At"/> — read by the game's own transcript (<paramref name="Replay"/>, the deal and
    /// every step so far). No round: <paramref name="RoundId"/> and <paramref name="Replay"/> are null.
    /// </summary>
    public sealed record LiveResponse(DateTimeOffset At, long TableId, bool Open, short? GameId, long? RoundId, DateTimeOffset? WrittenAt, CardReplay? Replay);

    /// <summary>The players of the card games over the business days [<paramref name="From"/>, <paramref name="To"/>].</summary>
    public sealed record PlayersResponse(DateOnly From, DateOnly To, IReadOnlyList<CardPlayerStat> Players);

    /// <summary>
    /// One round in full; <paramref name="Replay"/> is its record as the game reads it, null when it has none (not settled);
    /// <paramref name="HousePaid"/> what the house paid into it (V761: Cào Rùa's bonus; 0 at every other game).
    /// </summary>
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
        CardReplay? Replay,
        long HousePaid);
}

/// <summary>
/// The card games' admin block (the Game bài section, docs/THIET-KE-ADMIN-GAME-BAI.md): their intervention (AdminCardDealEndpoints),
/// bots (AdminCardBotEndpoints), tables and rounds (this file) and actions (AdminCardActionEndpoints).
/// </summary>
internal sealed class CardTablesAdminModule : IAdminModule
{
    public void AddServices(WebApplicationBuilder builder)
    {
        builder.Services.AddSingleton<CardDealAdmin>();
        builder.Services.AddSingleton<CardBotAdmin>();
        builder.Services.AddSingleton<CardTablesAdmin>();
        builder.Services.AddSingleton<CardRoundsAdmin>();
        builder.Services.AddSingleton<CardStatsAdmin>();
        builder.Services.AddSingleton<CardTableActionsAdmin>();
        builder.Services.AddSingleton<CardOperationsAdmin>();
    }

    public void MapEndpoints(WebApplication app)
    {
        app.MapAdminCardDealEndpoints();
        app.MapAdminCardBotEndpoints();
        app.MapAdminCardTableEndpoints();
        app.MapAdminCardActionEndpoints();
    }
}
