using System.Text.Json;
using Platform.Core.Time;
using Platform.Infrastructure.Backoffice;
using Platform.Infrastructure.Tables;

namespace Platform.Admin;

/// <summary>
/// The admin panel's card-game bots (docs/THIET-KE-BOT-GAME-BAI.md §7.1):
/// <list type="bullet">
/// <item><c>GET /api/admin/card-bots</c> — every card game's settings, and the row each card game with none yet would get (its
///   columns' defaults: saving it makes the row); the reserve at a glance and by balance, the bots seated now, and each game's bots
///   since 00:00 of the business day (Vietnam time). Needs a session.</item>
/// <item><c>POST /api/admin/card-bots/{id}</c> — one card game's settings, every value of them; 400 <c>out_of_bounds</c> when the
///   database refuses one. Needs a superadmin and the CSRF token; audited.</item>
/// <item><c>POST /api/admin/card-bots/stop</c> — every game's bots off ("Gọi bot rời hết"): each leaves at the end of its round.
///   Needs a superadmin and the CSRF token; audited.</item>
/// </list>
/// The game host reads the rows every two seconds: a change takes effect within that.
/// </summary>
public static class AdminCardBotEndpoints
{
    public const string PagePath = "/api/admin/card-bots";
    public const string SetPath = "/api/admin/card-bots/{id:int}";
    public const string StopPath = "/api/admin/card-bots/stop";

    public static WebApplication MapAdminCardBotEndpoints(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet(PagePath, PageAsync).Access(AdminLevel.Read).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(StopPath, StopAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        app.MapPost(SetPath, SetAsync).Access(AdminLevel.SuperadminWrite).RequireRateLimiting(AdminHttp.AddressPolicy);
        return app;
    }

    private static async Task<IResult> PageAsync(HttpContext http, BackofficeAuth auth, CardBotAdmin bots, BusinessCalendar calendar, TimeProvider time, CancellationToken ct)
    {
        var session = await AdminHttp.SessionAsync(http, auth, ct).ConfigureAwait(false);
        if (session is null)
        {
            return AdminHttp.Error(StatusCodes.Status401Unauthorized, "unauthenticated");
        }

        var settings = await bots.SettingsAsync(ct).ConfigureAwait(false);
        var unstored = await bots.UnstoredAsync(ct).ConfigureAwait(false);
        var reserve = await bots.ReserveAsync(ct).ConfigureAwait(false);
        var bands = await bots.BandsAsync(ct).ConfigureAwait(false);
        var sittings = await bots.SittingsAsync(ct).ConfigureAwait(false);
        var since = calendar.StartOf(calendar.BusinessDayOf(time.GetUtcNow()));
        var day = await bots.DayAsync(since, ct).ConfigureAwait(false);
        var staged = await bots.StagedDayAsync(since, ct).ConfigureAwait(false);
        return TypedResults.Ok(new PageResponse(
            [.. settings.Select(Dto)],
            [.. unstored.Select(Dto)],
            new ReserveDto(reserve.Bots, reserve.Coins),
            [.. bands.Select(band => new BandDto(band.Least, band.Most, band.Bots, band.Coins))],
            [.. sittings.Select(sitting => new SittingDto(
                sitting.GameId, sitting.TableId, sitting.Stake, sitting.Seats, sitting.Seat, sitting.PlayerId, sitting.Username, sitting.SeatedAt, sitting.Rounds,
                sitting.Net, sitting.Balance, sitting.Waiting))],
            new DayDto(
                since,
                [.. day.Select(game => new DayGameDto(game.GameId, game.Rounds, game.Bots, game.Net, game.Rake, game.HousePaid))],
                [.. staged.Select(game => new StagedGameDto(game.GameId, game.Rounds, game.Rake, game.HousePaid))])));
    }

    private static async Task<IResult> StopAsync(HttpContext http, BackofficeAuth auth, CardBotAdmin bots, CancellationToken ct)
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

        var stopped = await bots.StopAllAsync(session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false);
        return TypedResults.Ok(new StopResponse(stopped));
    }

    private static async Task<IResult> SetAsync(int id, HttpContext http, BackofficeAuth auth, CardBotAdmin bots, CancellationToken ct)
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

        SettingsDto? request;
        try
        {
            request = await http.Request.ReadFromJsonAsync<SettingsDto>(AdminHttp.Json, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException or NotSupportedException or InvalidOperationException)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        if (request is null || id is < short.MinValue or > short.MaxValue || Row((short)id, request) is not { } row)
        {
            return AdminHttp.Error(StatusCodes.Status400BadRequest, "bad_request");
        }

        return await bots.SetAsync(row, session.Principal.UserId, session.Principal.Username, http.Connection.RemoteIpAddress, ct).ConfigureAwait(false) switch
        {
            CardBotSetResult.Ok => TypedResults.Ok(Dto(row)),
            CardBotSetResult.NotACardGame => AdminHttp.Error(StatusCodes.Status404NotFound, "not_found"),
            CardBotSetResult.OverReserve => AdminHttp.Error(StatusCodes.Status409Conflict, "over_reserve"),
            _ => AdminHttp.Error(StatusCodes.Status400BadRequest, "out_of_bounds"),
        };
    }

    // The values that do not fit their columns' types are a bad request; their bounds are the database's to say.
    private static CardBotSettingsRow? Row(short gameId, SettingsDto dto)
    {
        static bool Small(int value) => value is >= short.MinValue and <= short.MaxValue;
        if (!Small(dto.BotsPerTable) || !Small(dto.RoundsMin) || !Small(dto.RoundsMax) || !Small(dto.Skill) || !Small(dto.DecoyTables)
            || !Small(dto.BuyInMinStakes) || !Small(dto.BuyInMaxStakes) || !Small(dto.RecoveryMode) || !Small(dto.ListPeak) || !Small(dto.GivePercent))
        {
            return null;
        }

        return new CardBotSettingsRow(
            gameId, dto.Enabled, (short)dto.BotsPerTable, dto.JoinMinMs, dto.JoinMaxMs, dto.StakeMin, dto.StakeMax, (short)dto.RoundsMin, (short)dto.RoundsMax,
            dto.ThinkMinMs, dto.ThinkMaxMs, dto.ArrangeMinMs, dto.ArrangeMaxMs, (short)dto.Skill, (short)dto.DecoyTables, (short)dto.BuyInMinStakes,
            (short)dto.BuyInMaxStakes, dto.LossCap, (short)dto.RecoveryMode, dto.RecoveryExit, dto.RecoverWithPeopleOnly, (short)dto.ListPeak, (short)dto.GivePercent, dto.GiveAuto, dto.WinDeals);
    }

    private static SettingsDto Dto(CardBotSettingsRow row) => new(
        row.GameId, row.Enabled, row.BotsPerTable, row.JoinMinMs, row.JoinMaxMs, row.StakeMin, row.StakeMax, row.RoundsMin, row.RoundsMax, row.ThinkMinMs,
        row.ThinkMaxMs, row.ArrangeMinMs, row.ArrangeMaxMs, row.Skill, row.DecoyTables, row.BuyInMinStakes, row.BuyInMaxStakes, row.LossCap, row.RecoveryMode,
        row.RecoveryExit, row.RecoverWithPeopleOnly, row.ListPeak, row.GivePercent, row.GiveAuto, row.WinDeals);

    /// <summary>One card game's settings, on the wire both ways. Times in milliseconds; a null stake bound is no bound.</summary>
    public sealed record SettingsDto(
        int GameId,
        bool Enabled,
        int BotsPerTable,
        int JoinMinMs,
        int JoinMaxMs,
        long? StakeMin,
        long? StakeMax,
        int RoundsMin,
        int RoundsMax,
        int ThinkMinMs,
        int ThinkMaxMs,
        int ArrangeMinMs,
        int ArrangeMaxMs,
        int Skill,
        int DecoyTables,
        int BuyInMinStakes,
        int BuyInMaxStakes,
        long LossCap,
        int RecoveryMode,
        long RecoveryExit,
        bool RecoverWithPeopleOnly,
        int ListPeak,
        int GivePercent,
        bool GiveAuto,
        bool WinDeals);

    public sealed record ReserveDto(long Bots, long Coins);

    /// <summary>The bots holding at least <c>Least</c> and under <c>Most</c> (null: no top) in their main wallets.</summary>
    public sealed record BandDto(long Least, long? Most, long Bots, long Coins);

    /// <summary>A bot seated now; <c>Rounds</c> and <c>Net</c>: the rounds settled at its table since it sat down; <c>Waiting</c>: nobody but bots sits there.</summary>
    public sealed record SittingDto(
        short GameId, long TableId, long Stake, short Seats, short Seat, long PlayerId, string Username, DateTimeOffset SeatedAt, long Rounds, long Net, long Balance, bool Waiting);

    /// <summary>
    /// A game's bots since the business day began: rounds settled with a bot dealt in, bots, their net and the rake they paid, and what
    /// the house paid into those rounds (Cào Rùa's bonus; 0 at every other game) — the part a bot took is in <c>Net</c>.
    /// </summary>
    public sealed record DayGameDto(short GameId, long Rounds, long Bots, long Net, long Rake, long HousePaid);

    /// <summary>
    /// A game's rounds of bots alone since the business day began (staged for a person, none of <see cref="DayGameDto"/>), the rake the
    /// bots paid in them, and what the house paid the bots in them (Cào Rùa's bonus; 0 at every other game).
    /// </summary>
    public sealed record StagedGameDto(short GameId, long Rounds, long Rake, long HousePaid);

    /// <summary>The business day's games, its rounds of bots alone, and the instant it began (00:00 Vietnam time).</summary>
    public sealed record DayDto(DateTimeOffset Since, IReadOnlyList<DayGameDto> Games, IReadOnlyList<StagedGameDto> Staged);

    /// <summary>
    /// The page: every row there is (<c>Settings</c>), and for each card game with none yet the row the database would make for it
    /// (<c>Unstored</c>) — what the page shows for it until a save makes it.
    /// </summary>
    public sealed record PageResponse(
        IReadOnlyList<SettingsDto> Settings, IReadOnlyList<SettingsDto> Unstored, ReserveDto Reserve, IReadOnlyList<BandDto> Bands, IReadOnlyList<SittingDto> Sittings, DayDto Today);

    /// <summary>How many games' bots were on, and are off now.</summary>
    public sealed record StopResponse(int Stopped);
}
