using System.Globalization;
using Platform.Infrastructure.Backoffice;

namespace Platform.Admin;

/// <summary>
/// The admin panel's Slot section (docs/THIET-KE-ADMIN-SLOT.md §5): the reads of the seventeen slot games, each needing a session.
/// <list type="bullet">
/// <item><c>GET /api/admin/slot/overview</c> — each game's tile for the business day of now and the newest reconciliation's slot violations.</item>
/// <item><c>GET /api/admin/slot/live</c> — every person playing now in any of the games, with their day in it and their last plays.</item>
/// <item><c>GET /api/admin/slot/plays?from&amp;to&amp;games&amp;q&amp;level&amp;source&amp;bots&amp;pops&amp;least&amp;offset&amp;limit</c> — the spins and
///   sessions of business days <c>yyyy-MM-dd</c> (today when none is given, none before the oldest the compaction leaves whole:
///   <see cref="AdminDays"/>), newest first: games a
///   comma list of gids, q a name or a number, level a spin's stake or a session's bet level, source 1 drawn · 2 an order · 3 the
///   auto-lose, bots 1 for the bots' spins, pops 1 for pops alone, least what a play paid at the least.</item>
/// <item><c>GET /api/admin/slot/spins/{id}</c>, <c>GET /api/admin/slot/sessions/{id}</c> — one spin, one session replayed (404 once the
///   compaction took it).</item>
/// <item><c>GET /api/admin/slot/stats?from&amp;to&amp;games</c> — statistics of up to <see cref="MostStatsDays"/> business days, past the
///   compaction from the daily summary (V472).</item>
/// <item><c>GET /api/admin/slot/players?from&amp;to&amp;q&amp;offset&amp;limit</c>, <c>GET /api/admin/slot/players/{id}?from&amp;to</c> — the people of
///   the days <see cref="AdminDays"/> answers, and one of them game by game.</item>
/// <item><c>GET /api/admin/slot/jackpots?from&amp;to</c> — every pool, and the pops of the days <see cref="AdminDays"/> answers.</item>
/// <item><c>GET /api/admin/slot/operations</c> — sessions waiting, gambles playing, free spins held, orders waiting, switches, reconciliation runs.</item>
/// <item><c>GET /api/admin/slot/ahead?ids</c> — what open cc30 sessions drew ahead (their state, docs §7; a finished session is never answered).</item>
/// </list>
/// The section's levers are the Mini Slot page's (<see cref="AdminSlotEndpoints"/>, <see cref="AdminCc30SlotEndpoints"/>), unchanged.
/// </summary>
public static class AdminSlotSectionEndpoints
{
    public const string OverviewPath = "/api/admin/slot/overview";
    public const string LivePath = "/api/admin/slot/live";
    public const string PlaysPath = "/api/admin/slot/plays";
    public const string SpinPath = "/api/admin/slot/spins/{id:long}";
    public const string SessionPath = "/api/admin/slot/sessions/{id:long}";
    public const string StatsPath = "/api/admin/slot/stats";
    public const string PlayersPath = "/api/admin/slot/players";
    public const string PlayerPath = "/api/admin/slot/players/{id:long}";
    public const string JackpotsPath = "/api/admin/slot/jackpots";
    public const string OperationsPath = "/api/admin/slot/operations";
    public const string AheadPath = "/api/admin/slot/ahead";

    /// <summary>The longest range of business days the statistics take: a year and a day (the summary is kept for good).</summary>
    public const int MostStatsDays = 367;

    /// <summary>The longest page of plays.</summary>
    private const int MostPage = 200;

    public static WebApplication MapAdminSlotSectionEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(OverviewPath, OverviewAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(LivePath, LiveAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PlaysPath, PlaysAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SpinPath, SpinAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(SessionPath, SessionAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(StatsPath, StatsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PlayersPath, PlayersAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(PlayerPath, PlayerAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(JackpotsPath, JackpotsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(OperationsPath, OperationsAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapGet(AheadPath, AheadAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> OverviewAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await admin.OverviewAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> LiveAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await admin.LiveAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> PlaysAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var query = http.Request.Query;
        if (RawRangeOf(http, admin.Today) is not { } range
            || GamesOf(query["games"].ToString()) is not { } games
            || SearchOf(http) is not { } search
            || NumberOf(query["level"].ToString()) is not { } level
            || NumberOf(query["source"].ToString()) is not { } source
            || NumberOf(query["least"].ToString()) is not { } least
            || source.Value is not (null or 1 or 2 or 3))
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var (offset, limit) = PageOf(http);
        return Results.Content(
            await admin.PlaysAsync(
                range.From, range.To, games.Value, search.Value, level.Value, (short?)source.Value, query["bots"] == "1", query["pops"] == "1", least.Value, offset, limit, ct).ConfigureAwait(false),
            "application/json");
    }

    private static async Task<IResult> SpinAsync(long id, HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return await admin.SpinAsync(id, ct).ConfigureAwait(false) is { } found
            ? Results.Content(found, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> SessionAsync(long id, HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return await admin.SessionAsync(id, ct).ConfigureAwait(false) is { } found
            ? Results.Content(found, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> StatsAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (RangeOf(http, admin.Today, MostStatsDays) is not { } range || GamesOf(http.Request.Query["games"].ToString()) is not { } games)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return Results.Content(await admin.StatsAsync(range.From, range.To, games.Value, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> PlayersAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (RawRangeOf(http, admin.Today) is not { } range || SearchOf(http) is not { } search)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        var (offset, limit) = PageOf(http);
        return Results.Content(await admin.PlayersAsync(range.From, range.To, search.Value, offset, limit, ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> PlayerAsync(long id, HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        if (RawRangeOf(http, admin.Today) is not { } range)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await admin.PlayerAsync(id, range.From, range.To, ct).ConfigureAwait(false) is { } found
            ? Results.Content(found, "application/json")
            : AdminHttp.Error(StatusCodes.Status404NotFound, "not_found");
    }

    private static async Task<IResult> JackpotsAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return RawRangeOf(http, admin.Today) is { } range
            ? Results.Content(await admin.JackpotsAsync(range.From, range.To, ct).ConfigureAwait(false), "application/json")
            : AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
    }

    private static async Task<IResult> OperationsAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        return Results.Content(await admin.OperationsAsync(ct).ConfigureAwait(false), "application/json");
    }

    private static async Task<IResult> AheadAsync(HttpContext http, BackofficeAuth auth, SlotSectionAdmin admin, CancellationToken ct)
    {
        if (await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false) is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var text = http.Request.Query["ids"].ToString();
        long[]? ids = null;
        if (text.Length > 0)
        {
            var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            ids = new long[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out ids[i]))
                {
                    return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
                }
            }

            if (ids.Length > 500)
            {
                return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
            }
        }

        return Results.Content(await admin.AheadAsync(ids, ct).ConfigureAwait(false), "application/json");
    }

    /// <summary>The business days of the query: today when neither is given; null when a date does not read, or the range is not one.</summary>
    internal static (DateOnly From, DateOnly To)? RangeOf(HttpContext http, DateOnly today, int mostDays)
    {
        var query = http.Request.Query;
        if (string.IsNullOrEmpty(query["from"]) && string.IsNullOrEmpty(query["to"]))
        {
            return (today, today);
        }

        if (!DateOnly.TryParseExact(query["from"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from)
            || !DateOnly.TryParseExact(query["to"], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var to)
            || to < from
            || to.DayNumber - from.DayNumber >= mostDays)
        {
            return null;
        }

        return (from, to);
    }

    /// <summary>
    /// The business days of a query that reads raw rows: <see cref="RangeOf"/>'s, and a span <see cref="AdminDays"/> answers — none before the
    /// oldest day the compaction leaves whole.
    /// </summary>
    internal static (DateOnly From, DateOnly To)? RawRangeOf(HttpContext http, DateOnly today) =>
        RangeOf(http, today, AdminDays.MostDays) is { } range && AdminDays.Answers(range.From, range.To, today) ? range : null;

    /// <summary>A comma list of game ids (at most 17, each 1–32767): none is every game; null when it does not read.</summary>
    internal static Optional<short[]?>? GamesOf(string text)
    {
        if (text.Length == 0)
        {
            return new Optional<short[]?>(null);
        }

        var parts = text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var games = new List<short>(parts.Length);
        foreach (var part in parts)
        {
            if (!short.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var game) || game < 1)
            {
                return null;
            }

            games.Add(game);
        }

        return games.Count is >= 1 and <= 17 ? new Optional<short[]?>([.. games.Distinct()]) : null;
    }

    /// <summary>A whole number of the query, never negative: none; null when it does not read.</summary>
    internal static Optional<long?>? NumberOf(string text) =>
        text.Length == 0
            ? new Optional<long?>(null)
            : long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? new Optional<long?>(number) : null;

    /// <summary>The search of the query (a name or a number), trimmed: none, or at most 64 characters; null when longer.</summary>
    internal static Optional<string?>? SearchOf(HttpContext http)
    {
        var text = http.Request.Query["q"].ToString().Trim();
        return text.Length switch
        {
            0 => new Optional<string?>(null),
            > 64 => null,
            _ => new Optional<string?>(text),
        };
    }

    internal static (int Offset, int Limit) PageOf(HttpContext http)
    {
        var query = http.Request.Query;
        var offset = int.TryParse(query["offset"], NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? Math.Min(o, 1_000_000) : 0;
        var limit = int.TryParse(query["limit"], NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? Math.Clamp(l, 1, MostPage) : 50;
        return (offset, limit);
    }

    /// <summary>A value read from a query that may be absent: present and null are told apart from a value that does not read.</summary>
    internal readonly record struct Optional<T>(T Value);
}
