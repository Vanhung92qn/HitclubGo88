using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.LoDe;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề's REST calls (gid 302) on the generation-B wire — the Go88 and Hitclub clients' (docs/cong/go88/HOP-DONG-LO-DE.md §3) —, under
/// <see cref="Prefix"/>, which the profile sends as <c>lodeConfig.urlLode</c> and the client joins every path to with its own "/"
/// (LRH:36-52). The stations, the draws and the tickets are the database's; the results are the state lottery's, kept for good
/// (game.lode_sheet) once its two sources agreed on them (<see cref="LoDeClassicDriver"/>) — the admin only looks at them.
/// Client sources are Hitclub's <c>assets/scripts/T590/</c> as the contract cites them (Go88's are byte for byte the same, §0):
/// LC = LodeController.ts, LRH = LodeRequestHander.ts, TLL = TableCellLSCLode.ts, SLL = SlotLSCViewLode.ts, ABU =
/// <c>assets/subgames/lode/scripts/T590/LodeAutoBetUtils.ts</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The player is the <c>?token=</c> of the URL, the card socket's access token (§2.3): one that names no live login is a 401.
///   No header: the client sends none (GHM:49-54, 233-238). The query is never logged (decision 7 of the lead's ticket).</item>
/// <item>A refusal is HTTP 4xx/5xx with <c>{msg}</c> (<see cref="LoDeAnswers"/>): the order's is shown as it is (GHM:193-211), a GET's
///   is replaced by the client's own fixed words (GHM:26-27) — so a GET says what it says for the log, not for the screen.</item>
/// <item>Money on this wire is a string of THOUSANDS of coins ("K", §2.4): read as an exact decimal and multiplied by 1,000. A number
///   of coins that is not whole is refused at the door, never rounded (the lead's decision of 2026-12-14; L2, L4).</item>
/// <item>A sale is one ledger transaction under a request id chosen here once, asked again under that same id until its outcome is
///   known (<see cref="LoDeSales.SellAsync"/>); the client is told it succeeded only after the COMMIT (CLAUDE.md rule 19).</item>
/// </list>
/// </remarks>
internal static partial class LoDeClassicRest
{
    /// <summary>Where <c>lodeConfig.urlLode</c> points: the client appends "/user?token=", "/lotte/cities?date="… (LRH:37-52).</summary>
    public const string Prefix = "/lode";

    /// <summary>
    /// The last draw day a ticket may be bought for, days after today: the lead's "cửa sổ 6 ngày tính theo ngày xổ" (2026-12-27).
    /// The driver opens draws a little further ahead (<see cref="LoDeClassicOptions.DaysAhead"/>) — a station that draws once a week
    /// has its next draw seven days on — but only these days are on sale, and Nuôi số counts its tickets by the same window.
    /// </summary>
    public const int SellDaysAhead = 6;

    /// <summary>The most numbers each statistics list shows (§3.6).</summary>
    public const int ListedNumbers = 10;

    /// <summary>The most draws one statistics answer counts: the client asks 50 or 100 (LRH:173-181).</summary>
    public const int MostCounted = 100;

    /// <summary>The most rows one page of the history holds: the client asks 60 (LRH:152).</summary>
    private const int HistoryLimit = 100;

    /// <summary>The highest page number taken.</summary>
    private const int MaxPage = 100_000;

    /// <summary>The widest span of days the history reads: the client asks 10-04-2021 to 31-12-2030 and walks every page.</summary>
    private const int MostDays = 4000;

    /// <summary>The most bytes of an order's body read: ten numbers of five digits is under 300.</summary>
    private const int BodyLimit = 8 * 1024;

    /// <summary>The most numbers one order may name, before the rules weigh them.</summary>
    internal const int MostNumbers = 100;

    /// <summary>The most stations one Nuôi số order may name: more than the South, the widest region, has (§4).</summary>
    internal const int MostStations = 64;

    // ---------------------------------------------------------------------------------------------------------------------
    // The words: the order's refusal is shown as it is (GHM:193-211)
    // ---------------------------------------------------------------------------------------------------------------------

    internal const string BadRequestWords = "Yêu cầu không hợp lệ, vui lòng thử lại";

    internal const string StationWords = "Đài không hợp lệ!";

    internal const string NoDrawWords = "Đài này không xổ vào ngày đã chọn, vui lòng chọn ngày khác!";

    internal const string TooFarWords = "Chỉ nhận vé trong 6 ngày tới, vui lòng chọn ngày khác!";

    internal const string ClosedWords = "Đã hết thời gian chốt sổ của ngày này, vui lòng chọn ngày khác!";

    internal const string PausedWords = "Trò chơi đang bảo trì";

    internal const string NotSoldWords = "Loại cược không hợp lệ!";

    internal const string WholeCoinsWords = "Số tiền cược phải là số xu nguyên, vui lòng đặt lại!";

    internal const string FundsWords = "Số dư trong tài khoản không đủ!";

    internal const string UnknownWords = "Chưa rõ kết quả đặt vé, vui lòng xem lịch sử cược trước khi đặt lại!";

    internal const string DayWords = "Ngày không hợp lệ!";

    /// <summary>Nuôi số: the money of one session does not divide by what one session buys, so no stake would be exact (§4).</summary>
    internal const string UnevenAmountWords = "Tiền cược mỗi kỳ không chia đều cho số con đã ghi, vui lòng đặt lại!";

    /// <summary>
    /// Nuôi số, when tickets were already sold and the next one's outcome is not known: the count is named so the player knows
    /// some stand before they look (the lead, 2026-12-27, condition (b) — without it the client's own "Có lỗi xảy ra" would
    /// invite a second order that buys those again).
    /// </summary>
    internal static string PartlySoldUnknownWords(int sold) => string.Create(
        CultureInfo.InvariantCulture,
        $"Đã đặt được {sold} vé, vé tiếp theo chưa rõ kết quả. Vui lòng xem lịch sử cược trước khi đặt lại!");

    private static readonly string[] RegionNames = ["", "bac", "trung", "nam"];

    public static WebApplication MapLoDeClassicRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<IIdentityService>(),
            app.Services.GetRequiredService<LoDeDrawStore>(),
            app.Services.GetRequiredService<LoDeHistoryStore>(),
            app.Services.GetRequiredService<LoDeClassicStore>(),
            app.Services.GetRequiredService<IGameSwitches>(),
            app.Services.GetRequiredService<DatabaseWork>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<LoDeClassicOptions>(),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LoDeClassicRest)),
            // Null in a test host that serves the REST alone: a sale is then told to nobody, and nothing else changes.
            app.Services.GetService<LoDeClassicChat>());

        // The answers are built outside the route handlers (the ASP0016 analyzer reads a nested lambda's Task as the handler's).
        app.MapGet(Prefix + "/user", (HttpContext http) => UserAsync(http, rest));
        app.MapGet(Prefix + "/lotte/categories/{region}", (HttpContext http, string region) => CategoriesAsync(http, rest, region));
        app.MapGet(Prefix + "/lotte/all-provinces", (HttpContext http) => ProvincesAsync(http, rest));
        app.MapGet(Prefix + "/lotte/cities", (HttpContext http) => CitiesAsync(http, rest));
        app.MapGet(Prefix + "/lotte/draw-schedule", (HttpContext http) => ScheduleAsync(http, rest));
        app.MapPost(Prefix + "/lotte/order", (HttpContext http) => OrderAsync(http, rest));
        app.MapPost(Prefix + "/lotte/auto-order", (HttpContext http) => AutoOrderAsync(http, rest));
        app.MapGet(Prefix + "/lotte/results", (HttpContext http) => ResultsAsync(http, rest));
        app.MapGet(Prefix + "/lotte/stats", (HttpContext http) => StatsAsync(http, rest));
        app.MapGet(Prefix + "/user/history", (HttpContext http) => HistoryAsync(http, rest));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// §3.2 (LC:1202-1208): the player, under <c>rows</c> — which must be there, the client reading <c>rows.rates</c> unchecked
    /// (LC:1319). No <c>rates</c>: the catalog's own rate is used, and the history stays at version 1 (LRH:117-119). No balance
    /// either — the label is the lobby's, pushed on the card socket (§10).
    /// </summary>
    private static Task UserAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
        await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is { } session
            ? LoDeAnswer.Ok(new Rows<UserRow>(new UserRow(session.DisplayName)))
            : LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused));

    /// <summary>
    /// §3.3 (LC:1196-1198, 1441-1659): the region's groups, each <c>{type, name, children[]}</c> — the client finds a group by its
    /// <c>type</c> and a sub-mode by its <c>code</c>, so both are the words it looks up (V851). <c>max_number</c> is the count a
    /// ticket takes exactly (Xiên, Đá, Trượt), 0 for "one to ten" (LodeInputNumber.ts:108-116).
    /// </summary>
    private static Task CategoriesAsync(HttpContext http, Rest rest, string region) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (RegionOf(region) is not { } of)
        {
            return LoDeAnswer.Refused(StatusCodes.Status404NotFound, "Miền không hợp lệ!");
        }

        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeClassicOptions.GameId, of, ct), cancellationToken);
        IReadOnlyList<Group> groups =
        [
            .. catalog
                .Where(category => category.Enabled)
                .GroupBy(category => (category.TypeOrder, category.Type, category.GroupName))
                .OrderBy(group => group.Key.TypeOrder)
                .Select(group => new Group(
                    group.Key.Type,
                    group.Key.GroupName,
                    [.. group.OrderBy(category => category.Order).Select(SubModeOf)])),
        ];
        return LoDeAnswer.Ok(new Rows<IReadOnlyList<Group>>(groups));
    });

    /// <summary>
    /// §3.1 (LC:2050-2068): every station, <c>{id, name, region}</c> — the statistics tab's picker, which looks a station's id and
    /// its region up by its NAME, so the names are each its own.
    /// </summary>
    private static Task ProvincesAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        IReadOnlyList<ProvinceRow> rows =
        [
            .. stations
                .OrderBy(station => (int)station.Region).ThenBy(station => station.Ord)
                .Select(station => new ProvinceRow(station.Id, station.Name, RegionNames[(int)station.Region])),
        ];
        return LoDeAnswer.Ok(new Rows<IReadOnlyList<ProvinceRow>>(rows));
    });

    /// <summary>
    /// §3.4 (LC:789-851): the stations that draw on <c>date</c> (DD-MM-YYYY), each <c>{id, name, region, time_release}</c> —
    /// <c>time_release</c> the region's CUTOFF, "HH:MM:SS" (the South 16:00, the Central 17:00, the North 18:00; the lead's
    /// decision of 2026-12-27): the client counts down to it and refuses a bet for today once it has gone by (LC:728-741).
    /// The North first, its stations in the sources' order: the client picks the list's first station (LC:815).
    /// </summary>
    private static Task CitiesAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (DayOf(http.Request.Query["date"].ToString()) is not { } day)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, DayWords);
        }

        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        IReadOnlyList<CityRow> rows =
        [
            .. stations
                .Where(station => station.DrawsOn(day))
                .OrderBy(station => (int)station.Region).ThenBy(station => station.Ord)
                .Select(station => new CityRow(station.Id, station.Name, RegionNames[(int)station.Region], CutoffOf(rest, station.Region))),
        ];
        return LoDeAnswer.Ok(new Rows<IReadOnlyList<CityRow>>(rows));
    });

    /// <summary>
    /// §3.5 (LRH:125-149, LC:1205-1223): an order in two steps, the same body twice.
    /// <list type="bullet">
    /// <item><b>confirm: false</b> — everything checked, NOTHING written: 200 and <c>{}</c>, which the client does not read; it opens
    ///   its own confirm popup.</item>
    /// <item><b>confirm: true</b> — the sale, everything checked again (step 1 holds nothing): 200 and <c>{}</c> after its COMMIT.</item>
    /// </list>
    /// Either way a refusal is HTTP 4xx with <c>{msg}</c>, shown as it is.
    /// </summary>
    private static Task OrderAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        // A person the admin banned from this game buys no ticket (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); the page shows msg.
        if (GameGate.RefusalOf(http.RequestServices, session.PlayerId, LoDeClassicOptions.GameId) is { } banned)
        {
            return LoDeAnswer.Refused(StatusCodes.Status403Forbidden, banned);
        }

        // The game's brake, on both steps of the order: the step that only weighs the ticket is told the same thing as the step that buys it.
        if (await PausedAsync(rest, cancellationToken))
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, PausedWords);
        }

        if (await ReadBodyAsync(http.Request, cancellationToken) is not { } body || AskedOrder.Read(body) is not { } asked)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, BadRequestWords);
        }

        if (!asked.WholeCoins)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, WholeCoinsWords);
        }

        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        if (stations.FirstOrDefault(station => station.Id == asked.StationId) is not { } at || at.Region != asked.Region)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, StationWords);
        }

        if (OnSaleOf(rest, at, asked.Day) is { } refusal)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, refusal);
        }

        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeClassicOptions.GameId, at.Region, ct), cancellationToken);
        if (asked.Ticket(catalog, at.Region) is not { } ticket)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, NotSoldWords);
        }

        if (ticket.Refusal is { } broken)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, broken);
        }

        if (!asked.Confirm)
        {
            return LoDeAnswer.Ok(new Empty());
        }

        var draw = await rest.Database.BoundedAsync(
            ct => rest.Draws.ReadDrawAsync(LoDeClassicOptions.GameId, at.Code, LoDeClassicOptions.KeyOf(asked.Day), ct),
            cancellationToken);
        if (draw is null || draw.Status != LoDeDrawStatus.Open)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken));
        }

        var order = new LoDeTicketOrder(
            Guid.NewGuid(), LoDeClassicOptions.GameId, draw.Id, session.PlayerId, session.LoginId, ticket.CategoryId, ticket.Numbers,
            ticket.UnitStake, ticket.Total);
        var sale = await SellAsync(rest, order);

        LoDeAnswer Sold()
        {
            TellSold(rest, session, at, catalog.First(category => category.Id == ticket.CategoryId).Name, ticket.Total, ticket.Numbers);
            return LoDeAnswer.Ok(new Empty());
        }

        return sale switch
        {
            null => LoDeAnswer.Refused(StatusCodes.Status503ServiceUnavailable, UnknownWords),
            { IsSold: true } => Sold(),
            { Refusal: LoDeSaleRefusal.InsufficientFunds } => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, FundsWords),
            { Refusal: LoDeSaleRefusal.SessionEnded } => LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused),
            { Refusal: LoDeSaleRefusal.Ticket } => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, LoDeSales.TicketWords(sale.Ticket, sale.Count)),
            { Refusal: LoDeSaleRefusal.UnknownCategory } => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, NotSoldWords),
            _ => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken)),
        };
    });

    /// <summary>
    /// §3.6 (LC:852-977): the kept sheet of the station whose id is <c>city</c>, on <c>date</c> — <c>{rows: {result: {city_id,
    /// special, prize1 … prize8}}}</c>, each prize's numbers joined with "-" (the client splits on it). No sheet kept yet ⇒
    /// <c>{rows: {result: null}}</c> with HTTP 200: the client then shows "Hiện chưa có kết quả!" (LC:905, 974). The North has no
    /// eighth prize, which it sends empty (LC:914-915). Only a sheet the two sources agreed on is ever told.
    /// </summary>
    private static Task ResultsAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (DayOf(http.Request.Query["date"].ToString()) is not { } day)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, DayWords);
        }

        if (await StationOf(rest, http.Request.Query["city"].ToString(), cancellationToken) is not { } at)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, StationWords);
        }

        var kept = await rest.Database.BoundedAsync(ct => rest.Classic.ReadSheetAsync(at.Code, day, ct), cancellationToken);
        return LoDeAnswer.Ok(new Rows<ResultRow>(new ResultRow(kept is null ? null : Prizes.Of(at.Id, kept.Sheet))));
    });

    /// <summary>
    /// §3.6 (LRH:173-181, LC:1791-1866): the statistics of the station's <c>size</c> newest kept sheets, NOT under <c>rows</c>:
    /// <c>more</c> and <c>less</c> the lô that came most and least — <c>count</c> their appearances, <c>change</c> against the
    /// <c>size</c> sheets before them — and <c>not</c> those longest out, <c>count</c> the draws since each came.
    /// </summary>
    private static Task StatsAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await StationOf(rest, http.Request.Query["city_id"].ToString(), cancellationToken) is not { } at)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, StationWords);
        }

        var counted = Parameter(http.Request, "size", 50, 1, MostCounted);
        var sheets = await rest.Database.BoundedAsync(ct => rest.Classic.ReadRecentSheetsAsync(at.Code, counted * 2, ct), cancellationToken);
        var statistics = LoDeNumberStatistics.Count(sheets, counted, ListedNumbers);
        return LoDeAnswer.Ok(new Stats(
            [.. statistics.Least.Select(item => new StatItem(item.Number, item.Appearances, item.Change))],
            [.. statistics.Most.Select(item => new StatItem(item.Number, item.Appearances, item.Change))],
            [.. statistics.LongestOut.Select(item => new StatItem(item.Number, item.DrawsSince, 0))]));
    });

    /// <summary>
    /// §3.7 (LRH:150-160, SLL:58-69, TLL:34-48): the player's tickets of the draws of <c>from</c> to <c>to</c> (DD-MM-YYYY),
    /// newest first, <c>limit</c> a page, under <c>{rows, attrs: {last_page, total}}</c> — the client walks every page.
    /// </summary>
    private static Task HistoryAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        if (SpanOf(http.Request, rest) is not { } span)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, DayWords);
        }

        var (from, to) = span;
        var limit = Parameter(http.Request, "limit", 60, 1, HistoryLimit);
        var page = Parameter(http.Request, "page", 1, 1, MaxPage);
        var stations = (await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken)).ToDictionary(station => station.Code);
        var tickets = await rest.Database.BoundedAsync(
            ct => rest.History.ReadPlayerTicketsAsync(LoDeClassicOptions.GameId, session.PlayerId, from, to, (page - 1) * limit, limit, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new HistoryPage(
            [.. tickets.Lines.Select(line => HistoryRowOf(line, stations.GetValueOrDefault(line.Draw.Stream)))],
            new HistoryAttrs(Math.Max(1, (tickets.Total + limit - 1) / limit), tickets.Total)));
    });

    // ---------------------------------------------------------------------------------------------------------------------
    // What the calls share
    // ---------------------------------------------------------------------------------------------------------------------

    internal static Region? RegionOf(string name) => name switch
    {
        "bac" => Region.North,
        "trung" => Region.Central,
        "nam" => Region.South,
        _ => null,
    };

    /// <summary>"DD-MM-YYYY": how this wire writes a day (§2.4; LC:1405-1418).</summary>
    internal static string DayText(DateOnly day) => day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>A day as the client writes one: DD-MM-YYYY, or the same without its leading zeros (LC:1405-1418, ABU:9-11).</summary>
    internal static DateOnly? DayOf(string text)
    {
        string[] forms = ["dd-MM-yyyy", "d-M-yyyy"];
        return DateOnly.TryParseExact(text.Trim(), forms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }

    /// <summary>A sub-mode as LC:721-726 and 1441-1659 read it: its price, its guide and the limits the rules hold it to, in coins.</summary>
    internal static SubMode SubModeOf(LoDeCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        var (least, most) = BetKinds.NumbersOf(category.Kind);
        return new SubMode(
            category.Id,
            category.Code,
            category.Name,
            category.Price.RateBp,
            category.Price.PayCount,
            category.Guide,
            least == most ? most : 0,
            TicketAdmission.LeastUnitStake,
            TicketAdmission.MostTicketTotal);
    }

    /// <summary>
    /// Why <paramref name="station"/>'s <paramref name="day"/> takes no ticket — it does not draw then, the day is past the window
    /// on sale, or its cutoff has gone by on this host's clock —, and null when it does. The database's clock decides in the end
    /// (game.lode_ticket_assert_insert, the draw's closes_at): this says it before anything is tried, and says it for the preview.
    /// </summary>
    internal static string? OnSaleOf(Rest rest, LoDeStation station, DateOnly day)
    {
        ArgumentNullException.ThrowIfNull(rest);
        ArgumentNullException.ThrowIfNull(station);
        var now = rest.Time.GetUtcNow();
        var today = rest.Calendar.BusinessDayOf(now);
        if (day < today)
        {
            return ClosedWords;
        }

        if (day.DayNumber - today.DayNumber > SellDaysAhead)
        {
            return TooFarWords;
        }

        if (!station.DrawsOn(day))
        {
            return NoDrawWords;
        }

        return now >= rest.Options.DrawTimeOf(station.Region, day, rest.Calendar) - rest.Options.Cutoff ? ClosedWords : null;
    }

    /// <summary>A region's cutoff as the client reads it: "HH:MM:SS", the same every day (§3.4).</summary>
    private static string CutoffOf(Rest rest, Region region)
    {
        var cutoff = rest.Options.DrawsAt[region].ToTimeSpan() - rest.Options.Cutoff;
        return string.Create(CultureInfo.InvariantCulture, $"{cutoff.Hours:D2}:{cutoff.Minutes:D2}:{cutoff.Seconds:D2}");
    }

    /// <summary>The station a query's numeric id names; null for none.</summary>
    private static async Task<LoDeStation?> StationOf(Rest rest, string text, CancellationToken cancellationToken)
    {
        if (!short.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return null;
        }

        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        return stations.FirstOrDefault(station => station.Id == id);
    }

    /// <summary>A span of days from <c>from</c> and <c>to</c>, at most <see cref="MostDays"/> long; null when unreadable.</summary>
    private static (DateOnly From, DateOnly To)? SpanOf(HttpRequest request, Rest rest)
    {
        var today = rest.Calendar.BusinessDayOf(rest.Time.GetUtcNow());
        var from = DayOf(request.Query["from"].ToString()) ?? today;
        var to = DayOf(request.Query["to"].ToString()) ?? today;
        return to < from || to.DayNumber - from.DayNumber > MostDays ? null : (from, to);
    }

    /// <summary>A whole-number query parameter within [<paramref name="least"/>, <paramref name="most"/>]; <paramref name="fallback"/> when absent or not a number.</summary>
    private static int Parameter(HttpRequest request, string name, int fallback, int least, int most) =>
        int.TryParse(request.Query[name].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, least, most)
            : fallback;

    /// <summary>
    /// A ticket sold: its chat line (1112, §9) to every page listening, then the page's own answer. Told after the COMMIT and never
    /// before (CLAUDE.md rule 19); a chat that cannot take it loses a line, never the sale (<see cref="LoDeClassicChat.Tell"/>).
    /// </summary>
    internal static void TellSold(Rest rest, Session session, LoDeStation at, string category, long cost, IReadOnlyList<string> numbers)
    {
        rest.Chat?.Tell(new LoDeChatTicket(session.DisplayName, at.Name, category, cost, numbers, rest.Time.GetUtcNow()));
    }

    /// <summary>A draw that took no ticket: the game paused by its switch, or a draw past its cutoff (or none of that day).</summary>
    private static async Task<string> ClosedWordsAsync(Rest rest, CancellationToken cancellationToken) =>
        await PausedAsync(rest, cancellationToken) ? PausedWords : ClosedWords;

    /// <summary>
    /// The game's brake, read at the door of both orders: a game the admin has paused sells nothing, not even on a draw left open from
    /// before the pause — 302 opens a week of them at a time, so "let the open ones run out" would mean selling for days after the admin
    /// closed the game (the lead, 2026-12-27). A switch that cannot be READ is a broken brake, and a broken brake is closed (CLAUDE.md
    /// rule 16): no money moves on a refusal, so this is the safe side, not a swallowed error.
    /// </summary>
    internal static async Task<bool> PausedAsync(Rest rest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rest);
        try
        {
            var state = await rest.Database.BoundedAsync(ct => rest.Switches.ReadAsync(LoDeClassicOptions.GameId, ct), cancellationToken);
            return state is not { Open: true };
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Log.SwitchUnread(rest.Logger, error);
            return true;
        }
    }

    /// <summary>The body as a JSON object; null when it is none, or longer than <see cref="BodyLimit"/>.</summary>
    private static async Task<JsonObject?> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var buffer = new byte[BodyLimit];
        var read = 0;
        while (read < buffer.Length && await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken) is var count and > 0)
        {
            read += count;
        }

        if (read == buffer.Length)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(buffer.AsSpan(0, read)) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// One ticket as TLL:34-56 reads it: <c>id</c> the ticket's own number (its "Phiên" column), <c>date</c> its draw's day,
    /// <c>amount</c> what it cost and <c>amount_one</c> the stake a number; <c>status</c> 1 "Thắng" once its draw is settled and it
    /// got something back — <c>amount_win</c> what it got, the row printing "+" before it —, 2 "Thua" when it got nothing (the row
    /// prints "-" and the cost), 3 "Hoàn tiền" when its draw was voided and the cost given back (the L6 patch, gói Y), 0 "Đang chờ"
    /// until the draw is settled.
    /// </summary>
    internal static HistoryRow HistoryRowOf(LoDeTicketLine line, LoDeStation? station)
    {
        ArgumentNullException.ThrowIfNull(line);
        var ticket = line.Ticket;
        var draw = line.Draw;
        var (status, won) = draw.Status switch
        {
            LoDeDrawStatus.Settled => (ticket.Returned ?? throw new InvalidOperationException($"Lô Đề ticket {ticket.Id} of a settled draw has no result.")) > 0
                ? (1, ticket.Returned.Value)
                : (2, 0L),
            LoDeDrawStatus.Voided => (3, ticket.Cost),
            _ => (0, 0L),
        };
        return new HistoryRow(
            ticket.Id,
            DayText(draw.BusinessDay),
            new CityOfRow(station?.Name ?? draw.Stream),
            new CategoryName(line.CategoryName),
            string.Join('-', ticket.Numbers),
            ticket.Cost,
            ticket.UnitStake,
            won,
            status);
    }

    /// <summary>What the calls are answered from.</summary>
    internal sealed record Rest(
        IIdentityService Identity,
        LoDeDrawStore Draws,
        LoDeHistoryStore History,
        LoDeClassicStore Classic,
        IGameSwitches Switches,
        DatabaseWork Database,
        BusinessCalendar Calendar,
        TimeProvider Time,
        LoDeClassicOptions Options,
        ILogger Logger,
        LoDeClassicChat? Chat);

    // ---------------------------------------------------------------------------------------------------------------------
    // The wire (every name as the client reads it — CLAUDE.md §2)
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A POST's success: the client reads nothing of it, but the body must be truthy JSON (GHM:184-192).</summary>
    internal sealed record Empty;

    private sealed record Rows<T>([property: JsonPropertyName("rows")] T Value);

    private sealed record UserRow([property: JsonPropertyName("displayName")] string DisplayName);

    private sealed record ProvinceRow(
        [property: JsonPropertyName("id")] short Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("region")] string Region);

    private sealed record CityRow(
        [property: JsonPropertyName("id")] short Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("region")] string Region,
        [property: JsonPropertyName("time_release")] string TimeRelease);

    private sealed record Group(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("children")] IReadOnlyList<SubMode> Children);

    internal sealed record SubMode(
        [property: JsonPropertyName("id")] short Id,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("rate"), JsonConverter(typeof(LoDeRateConverter))] long Rate,
        [property: JsonPropertyName("pay_number")] int PayNumber,
        [property: JsonPropertyName("guide")] string Guide,
        [property: JsonPropertyName("max_number")] int MaxNumber,
        [property: JsonPropertyName("min_amount")] long MinAmount,
        [property: JsonPropertyName("max_amount")] long MaxAmount);

    private sealed record ResultRow([property: JsonPropertyName("result")] Prizes? Result);

    /// <summary>A sheet's prizes as LC:852-977 reads them, each prize's numbers joined with "-"; the North's eighth is empty.</summary>
    internal sealed record Prizes(
        [property: JsonPropertyName("city_id")] short CityId,
        [property: JsonPropertyName("special")] string Special,
        [property: JsonPropertyName("prize1")] string Prize1,
        [property: JsonPropertyName("prize2")] string Prize2,
        [property: JsonPropertyName("prize3")] string Prize3,
        [property: JsonPropertyName("prize4")] string Prize4,
        [property: JsonPropertyName("prize5")] string Prize5,
        [property: JsonPropertyName("prize6")] string Prize6,
        [property: JsonPropertyName("prize7")] string Prize7,
        [property: JsonPropertyName("prize8")] string Prize8)
    {
        public static Prizes Of(short cityId, PrizeSheet sheet)
        {
            ArgumentNullException.ThrowIfNull(sheet);
            string Joined(Prize prize) => sheet.Layout.TierOf(prize) is null ? string.Empty : string.Join('-', sheet.NumbersOf(prize));
            return new Prizes(
                cityId,
                sheet.Special,
                Joined(Prize.First),
                Joined(Prize.Second),
                Joined(Prize.Third),
                Joined(Prize.Fourth),
                Joined(Prize.Fifth),
                Joined(Prize.Sixth),
                Joined(Prize.Seventh),
                Joined(Prize.Eighth));
        }
    }

    internal sealed record CityOfRow([property: JsonPropertyName("name")] string Name);

    internal sealed record CategoryName([property: JsonPropertyName("name")] string Name);

    internal sealed record HistoryRow(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("date")] string Date,
        [property: JsonPropertyName("city")] CityOfRow City,
        [property: JsonPropertyName("category")] CategoryName Category,
        [property: JsonPropertyName("numbers")] string Numbers,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("amount_one")] long AmountOne,
        [property: JsonPropertyName("amount_win")] long AmountWin,
        [property: JsonPropertyName("status")] int Status);

    private sealed record HistoryPage(
        [property: JsonPropertyName("rows")] IReadOnlyList<HistoryRow> Rows,
        [property: JsonPropertyName("attrs")] HistoryAttrs Attrs);

    private sealed record HistoryAttrs(
        [property: JsonPropertyName("last_page")] int LastPage,
        [property: JsonPropertyName("total")] int Total);

    internal sealed record Stats(
        [property: JsonPropertyName("less")] IReadOnlyList<StatItem> Less,
        [property: JsonPropertyName("more")] IReadOnlyList<StatItem> More,
        [property: JsonPropertyName("not")] IReadOnlyList<StatItem> Not);

    internal sealed record StatItem(
        [property: JsonPropertyName("number")] string Number,
        [property: JsonPropertyName("count")] int Count,
        [property: JsonPropertyName("change")] int Change);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề 302's game switch could not be read: the game is held paused until it can be")]
        public static partial void SwitchUnread(ILogger logger, Exception exception);
    }
}

/// <summary>An order as the client wrote it (§3.5), read but not yet weighed against the catalog.</summary>
/// <param name="Total">What the client says the ticket costs, in coins; null when its K string is not whole coins.</param>
/// <param name="UnitStake">The stake a number, in coins; null when its K string is not whole coins.</param>
internal sealed record AskedOrder(
    long? Total,
    long? UnitStake,
    short StationId,
    short CategoryId,
    IReadOnlyList<string> Numbers,
    DateOnly Day,
    Region Region,
    bool Confirm)
{
    /// <summary>Whether both amounts are a whole number of coins (L2, L4: the client may send "54.269999999999996").</summary>
    public bool WholeCoins => Total is not null && UnitStake is not null;

    /// <summary>
    /// The order as LRH:125-137 writes it, read strictly: <c>amount</c> and <c>amount_one</c> strings of THOUSANDS of coins (§2.4),
    /// <c>city_id</c> and <c>category_id</c> whole numbers, <c>numbers</c> strings, <c>date</c> DD-MM-YYYY, <c>region</c>
    /// bac/trung/nam, <c>confirm</c> a boolean. Null for anything else — nothing is guessed. An amount that reads as a number but
    /// is not whole coins is kept as null: the order is refused, saying why.
    /// </summary>
    public static AskedOrder? Read(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!Thousands(body["amount"], out var total)
            || !Thousands(body["amount_one"], out var unit)
            || !Whole(body["city_id"], out var stationId)
            || !Whole(body["category_id"], out var categoryId)
            || body["date"] is not JsonValue date || !date.TryGetValue<string>(out var dayText) || LoDeClassicRest.DayOf(dayText) is not { } day
            || body["region"] is not JsonValue region || !region.TryGetValue<string>(out var regionText) || LoDeClassicRest.RegionOf(regionText) is not { } of
            || body["confirm"] is not JsonValue confirm || !confirm.TryGetValue<bool>(out var confirmed)
            || body["numbers"] is not JsonArray numbers || numbers.Count < 1 || numbers.Count > LoDeClassicRest.MostNumbers)
        {
            return null;
        }

        var picked = new List<string>(numbers.Count);
        foreach (var number in numbers)
        {
            if (number is not JsonValue value || !value.TryGetValue<string>(out var text))
            {
                return null;
            }

            picked.Add(text);
        }

        return new AskedOrder(total, unit, stationId, categoryId, picked, day, of, confirmed);
    }

    /// <summary>
    /// The ticket weighed against <paramref name="catalog"/>: null when no enabled sub-mode of that id is in the region. Its
    /// refusal — told before anything is written — when the rules do not take it: the count of numbers, their shape, the stake,
    /// and the total, which must be the stake × the sub-mode's pay count × (the numbers, when each costs on its own) to the coin
    /// (§3.5; L4).
    /// </summary>
    public DecidedOrder? Ticket(IReadOnlyList<LoDeCategory> catalog, Region region)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!WholeCoins || catalog.FirstOrDefault(category => category.Enabled && category.Id == CategoryId) is not { } category)
        {
            return null;
        }

        var verdict = TicketAdmission.Decide(category.Kind, SheetLayout.Of(region), Numbers, UnitStake!.Value, category.Price, Total!.Value);
        return verdict.Refusal is { } refusal
            ? new DecidedOrder(category.Id, [], 0, 0, LoDeSales.TicketWords(refusal, verdict.Count))
            : new DecidedOrder(category.Id, Numbers, UnitStake.Value, verdict.Cost, null);
    }

    /// <summary>
    /// A string of thousands of coins as the client writes one ("2.01" is 2,010 coins; §2.4): read as an exact decimal, never
    /// rounded. True when the field is there and reads as a number of thousands; <paramref name="coins"/> is null when that number
    /// is not a whole number of coins — more than three digits after the point that are not zeros (L2) — so that the order is
    /// refused with the words for it. A whole JSON number is read the same way.
    /// </summary>
    internal static bool Thousands(JsonNode? node, out long? coins)
    {
        coins = null;
        if (node is not JsonValue value)
        {
            return false;
        }

        string text;
        if (value.TryGetValue<string>(out var written))
        {
            text = written.Trim();
        }
        else if (value.GetValueKind() == JsonValueKind.Number)
        {
            text = value.ToJsonString();
        }
        else
        {
            return false;
        }

        var point = text.IndexOf('.', StringComparison.Ordinal);
        var whole = point < 0 ? text : text[..point];
        var fraction = point < 0 ? string.Empty : text[(point + 1)..];
        if (whole.Length is < 1 or > 12 || !whole.All(char.IsAsciiDigit) || (point >= 0 && (fraction.Length == 0 || !fraction.All(char.IsAsciiDigit))))
        {
            return false;
        }

        // Whole coins or nothing: the digits past the third are a fraction of a coin, and no amount is ever rounded here.
        if (fraction.Length > 3 && fraction[3..].Any(digit => digit != '0'))
        {
            return true;
        }

        coins = (long.Parse(whole, NumberStyles.None, CultureInfo.InvariantCulture) * 1000)
            + (fraction.Length == 0 ? 0 : long.Parse(fraction.PadRight(3, '0')[..3], NumberStyles.None, CultureInfo.InvariantCulture));
        return true;
    }

    internal static bool Whole(JsonNode? node, out short value)
    {
        value = 0;
        if (node is not JsonValue json || !json.TryGetValue(out int number) || number is < 1 or > short.MaxValue)
        {
            return false;
        }

        value = (short)number;
        return true;
    }
}

/// <summary>A ticket the rules took — or the words of why they refused it.</summary>
internal sealed record DecidedOrder(short CategoryId, IReadOnlyList<string> Numbers, long UnitStake, long Total, string? Refusal);
