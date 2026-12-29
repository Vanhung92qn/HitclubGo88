using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.LoDe;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.LoDe.Md5;

namespace Platform.GameHost.Games.LoDe.Md5;

/// <summary>
/// Siêu Tốc MD5's REST calls under <see cref="Prefix"/> (the profile's <c>lodeConfig.urlLodeSTMd5</c>; docs/cong/go88/HOP-DONG-LO-DE.md §5,
/// §8): the catalog, the streams, a ticket, the player's tickets, the results, a draw by its code, the numbers' statistics, and the tickets
/// bought ahead (Nuôi số). Client sources are Go88's <c>assets/scripts/T591/</c> as the contract cites them: SC = LodeSTController.ts,
/// SRH = LodeSTRequestHander.ts, SKQ = SlotKQViewLodeST.ts, TKQ = TableCellKQLodeST.ts, SLS = SlotLSCViewLodeST.ts, TLS =
/// TableCellLSCLodeST.ts; NSS, NSXS = <c>assets/subgames/lodest/scripts/T591/LDPopupNuoiSoST.ts</c>, <c>LDPopupXacNhanNuoiSoST.ts</c>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The player is the <c>?token=</c> of the URL, the card socket's access token (§2.3; <see cref="IIdentityService.AuthenticateSocketAsync"/>):
///   one that names no live login is a 401. No header: the client sends none (GHM:49-54, 233-238). The query is never logged.</item>
/// <item>A refusal is HTTP 4xx/5xx with <c>{msg}</c> (<see cref="LoDeAnswers"/>): a POST's is shown (GHM:193-211), a GET's is the
///   client's own fixed words (GHM:26-27). A sale's success is <c>{}</c> AFTER its COMMIT (§5.4).</item>
/// <item>Money is whole coins: an <c>amount</c> that is not a whole number is refused at the door, never rounded (§2.4, L1).</item>
/// <item>"Không lộ" (§7): no answer tells a sheet, an origin or a key of a draw before it is SETTLED (<see cref="LoDeMd5Store"/>), and a
///   ticket's result is told only once its draw is.</item>
/// </list>
/// </remarks>
internal static partial class LoDeMd5Rest
{
    /// <summary>Where <c>urlLodeSTMd5</c> points: the client appends "/categories/", "/games", "/user/bet?token="… (SRH:33-44).</summary>
    public const string Prefix = "/lodestmd5";

    /// <summary>Where <c>urlSocketLodeSTMd5</c> points, its <c>?token=</c> last: the client appends the token (WSM:102-108).</summary>
    public const string SocketPath = "/ws/lodestmd5";

    /// <summary>The most draws a results answer has: the popup asks 120 (SKQ:75, 141).</summary>
    public const int MostResults = 120;

    /// <summary>The most draws a statistics answer counts (the client asks 100 or 300: SC:996, 3603, 3668).</summary>
    public const int MostCounted = 300;

    /// <summary>The most numbers a statistics list shows (§3.6: at most ten).</summary>
    public const int ListedNumbers = 10;

    /// <summary>The most rows one page of tickets holds: the client asks 60 (SRH:102).</summary>
    private const int HistoryLimit = 100;

    /// <summary>The highest page number taken.</summary>
    private const int MaxPage = 100_000;

    /// <summary>The most bytes of a POST's body read: a Nuôi số order of ten numbers and twenty draws is under a kilobyte.</summary>
    private const int BodyLimit = 8 * 1024;

    // ---------------------------------------------------------------------------------------------------------------------
    // The words: a POST's refusal is shown as it is (GHM:193-211); a Nuôi số draw's is the client's own (NSXS:10-23)
    // ---------------------------------------------------------------------------------------------------------------------

    internal const string BadRequestWords = "Yêu cầu không hợp lệ, vui lòng thử lại";

    internal const string NotSoldWords = "Loại cược không hợp lệ!";

    internal const string NoStreamWords = "Phiên không hợp lệ";

    internal const string WholeCoinsWords = "Số tiền cược phải là số xu nguyên, vui lòng đặt lại!";

    internal const string AmountsDifferWords = "Tiền cược mỗi số phải bằng nhau, vui lòng đặt lại!";

    internal const string ClosedWords = "Đã hết thời gian đặt cược!";

    internal const string PausedWords = "Trò chơi đang bảo trì";

    internal const string FundsWords = "Số dư trong tài khoản không đủ!";

    internal const string UnknownWords = "Chưa rõ kết quả đặt vé, vui lòng xem lịch sử cược trước khi đặt lại!";

    /// <summary>
    /// Siêu Tốc MD5's calls. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger, the clock, the calendar),
    /// <c>AddPlatformIdentity</c>, the realtime services (<see cref="DatabaseWork"/>) and <see cref="LoDeMd5Hosting"/>.
    /// </summary>
    public static WebApplication MapLoDeMd5Rest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<IIdentityService>(),
            app.Services.GetRequiredService<LoDeDrawStore>(),
            app.Services.GetRequiredService<LoDeMd5Store>(),
            app.Services.GetRequiredService<LoDeHistoryStore>(),
            app.Services.GetRequiredService<IGameSwitches>(),
            app.Services.GetRequiredService<DatabaseWork>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<LoDeMd5Options>(),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LoDeMd5Rest)));

        // The answers are built outside the route handlers (the ASP0016 analyzer reads a nested lambda's Task as the handler's).
        app.MapGet(Prefix + "/categories", (HttpContext http) => CategoriesAsync(http, rest));
        app.MapGet(Prefix + "/games", (HttpContext http) => GamesAsync(http, rest));
        app.MapPost(Prefix + "/user/bet", (HttpContext http) => BetAsync(http, rest));
        app.MapPost(Prefix + "/user/pre-bets", (HttpContext http) => PreBetsAsync(http, rest));
        app.MapGet(Prefix + "/user/history", (HttpContext http) => HistoryAsync(http, rest));
        app.MapGet(Prefix + "/games/{id}/results", (HttpContext http, string id) => ResultsAsync(http, rest, id));
        app.MapGet(Prefix + "/games/{id}/search", (HttpContext http, string id) => SearchAsync(http, rest, id));
        app.MapGet(Prefix + "/games/{id}/stats", (HttpContext http, string id) => StatsAsync(http, rest, id));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// §5.2 (SC:3279-3392): the groups as an array, not under <c>rows</c>, each <c>{id, betTypes}</c> — the group's id the client's own
    /// constant (1–6, the catalog's type_ord) and each sub-mode's (1–13, the row's id) — each sub-mode with its price and limits. A
    /// disabled sub-mode is not shown; a group with none is not either.
    /// </summary>
    private static Task CategoriesAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeMd5Options.GameId, LoDeMd5Options.SheetRegion, ct), cancellationToken);
        IReadOnlyList<CategoryGroup> groups =
        [
            .. catalog
                .Where(category => category.Enabled)
                .GroupBy(category => category.TypeOrder)
                .OrderBy(group => group.Key)
                .Select(group => new CategoryGroup(group.Key, [.. group.OrderBy(category => category.Order).Select(BetTypeOf)])),
        ];
        return LoDeAnswer.Ok(groups);
    });

    /// <summary>
    /// A sub-mode as SC:750-767, 870-891 read it: <c>maxSelection</c> is the count a ticket takes exactly (Xiên, Trượt), 0 for "one to
    /// ten" (T591/ChonSoST.ts:14-16); <c>minAmount</c> the least stake a number and <c>maxAmount</c> the most a ticket costs, in coins
    /// (SC:885-889: compared with 1,000 × the thousands typed).
    /// </summary>
    internal static BetType BetTypeOf(LoDeCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        var (least, most) = BetKinds.NumbersOf(category.Kind);
        return new BetType(
            category.Id,
            category.Name,
            category.Price.RateBp,
            category.Guide,
            category.Price.PayCount,
            least == most ? most : 0,
            TicketAdmission.LeastUnitStake,
            TicketAdmission.MostTicketTotal);
    }

    /// <summary>§5.3: the three streams <c>[{id, name}]</c>, the id the stream's minutes.</summary>
    private static Task GamesAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, _ =>
        Task.FromResult(LoDeAnswer.Ok((IReadOnlyList<StreamRow>)[.. rest.Options.Streams.Select(stream => new StreamRow(stream.Id, stream.Name))])));

    /// <summary>
    /// §5.4: one ticket, for the stream's OPEN draw, sold as ONE ledger transaction under a request id the server chose — asked again under
    /// that same id until its outcome is known (<see cref="LoDeSales.SellAsync"/>). <c>{}</c> once it is sold and committed.
    /// </summary>
    private static Task BetAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await AuthenticateAsync(http, rest, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        // A person the admin banned from this game buys no ticket (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); the page shows msg.
        if (GameGate.RefusalOf(http.RequestServices, session.PlayerId, LoDeMd5Options.GameId) is { } banned)
        {
            return LoDeAnswer.Refused(StatusCodes.Status403Forbidden, banned);
        }

        var body = await ReadBodyAsync(http.Request, cancellationToken);
        if (body is null || AskedTicket.Read(body) is not { } asked)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, BadRequestWords);
        }

        if (rest.Options.StreamOf(asked.GameId) is not { } stream)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, NoStreamWords);
        }

        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeMd5Options.GameId, LoDeMd5Options.SheetRegion, ct), cancellationToken);
        if (asked.Ticket(catalog) is not { } ticket)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, asked.WholeCoins ? NotSoldWords : WholeCoinsWords);
        }

        if (ticket.Refusal is { } broken)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, broken);
        }

        var draw = await rest.Database.BoundedAsync(ct => rest.Md5.ReadOpenAsync(LoDeMd5Options.GameId, stream.Key, ct), cancellationToken);
        if (draw is null)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken));
        }

        var sale = await SellAsync(rest, session, draw.Id, ticket);
        return sale switch
        {
            null => LoDeAnswer.Refused(StatusCodes.Status503ServiceUnavailable, UnknownWords),
            { IsSold: true } => LoDeAnswer.Ok(new Empty()),
            { Refusal: LoDeSaleRefusal.InsufficientFunds } => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, FundsWords),
            { Refusal: LoDeSaleRefusal.SessionEnded } => LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused),
            { Refusal: LoDeSaleRefusal.Ticket } => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, LoDeSales.TicketWords(sale.Ticket, sale.Count)),
            { Refusal: LoDeSaleRefusal.UnknownCategory } => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, NotSoldWords),
            _ => LoDeAnswer.Refused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken)),
        };
    });

    /// <summary>
    /// §8: the same ticket for each of the draws <c>sessionsAheadList</c> names — <c>j</c> the j-th draw AFTER the one open now ("Nuôi số
    /// không bao gồm phiên đang diễn ra") — each its own ticket and its own ledger transaction under its own request id, the draw scheduled
    /// (V680: status 0) when it is not there yet. The answer is an ARRAY, an element a draw in the order asked, <c>{}</c> when its ticket
    /// was sold or <c>{error}</c> with one of the client's codes (NSXS:10-23), HTTP 200: a 4xx would leave the client's button locked
    /// (L3). A request the client could not have made (no stream, no list, a list past twenty) is a 400. A sale whose outcome is not known
    /// stops the order: that draw answers a code the client has no words for ("Có lỗi xảy ra"), the draws after it
    /// <c>TRANSACTION_FAILED</c> — nothing was tried for them. A draw that could not be scheduled (the database failed) stops it too, that
    /// draw and the ones after <c>TRANSACTION_FAILED</c>: scheduling moves no money, and the tickets sold before it stand — a 500 or 503
    /// would have the client send the whole order again, and buy those twice under new ids.
    /// One draw, one ticket, one ledger transaction under its own request id: what the client's array of answers, a draw each, reads.
    /// </summary>
    private static Task PreBetsAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await AuthenticateAsync(http, rest, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        var body = await ReadBodyAsync(http.Request, cancellationToken);
        if (body is null || AskedTicket.Read(body) is not { } asked || AheadOf(body["sessionsAheadList"]) is not { } ahead)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, BadRequestWords);
        }

        if (rest.Options.StreamOf(asked.GameId) is not { } stream)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, NoStreamWords);
        }

        // Banned from this game by the admin (gate G7): no draw's ticket is bought. This page has words for its codes alone (NSXS:10-23), so
        // a ban is its "maintenance", as on the cc30 games' pages.
        if (GameGate.RefusalOf(http.RequestServices, session.PlayerId, LoDeMd5Options.GameId) is not null)
        {
            return Every(ahead, PreBetError.Maintenance);
        }

        var state = await rest.Database.BoundedAsync(ct => rest.Switches.ReadAsync(LoDeMd5Options.GameId, ct), cancellationToken);
        if (state is not { Open: true })
        {
            return Every(ahead, PreBetError.Maintenance);
        }

        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeMd5Options.GameId, LoDeMd5Options.SheetRegion, ct), cancellationToken);
        if (asked.Ticket(catalog) is not { } ticket)
        {
            return Every(ahead, PreBetError.IllegalParam);
        }

        if (ticket.RefusalCode is { } code)
        {
            return Every(ahead, code);
        }

        // The draw open now on the database's clock — the one the drivers open and close by: the j-th after it is the j-th draw ahead.
        var now = await rest.Database.BoundedAsync(ct => rest.Md5.ReadClockAsync(ct), cancellationToken);
        var open = stream.Schedule.OpenAt(rest.Calendar, now);
        var answers = new List<PreBetAnswer>(ahead.Count);
        var stopped = false;
        foreach (var j in ahead)
        {
            if (stopped)
            {
                answers.Add(new PreBetAnswer(PreBetError.TransactionFailed));
                continue;
            }

            var target = open;
            for (var step = 0; step < j; step++)
            {
                target = stream.Schedule.Next(rest.Calendar, target);
            }

            var plan = LoDeMd5Options.PlanOf(stream, target);
            LoDeDrawRecord? draw;
            try
            {
                draw = await rest.Database.BoundedAsync(ct => rest.Md5.ScheduleAsync(LoDeMd5Options.GameId, plan, ct), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // Nothing was sold for this draw; the ones before it were, and stand. The order stops here, said draw by draw.
                Log.ScheduleFailed(rest.Logger, ex, session.PlayerId, target.Key);
                answers.Add(new PreBetAnswer(PreBetError.TransactionFailed, target.Key));
                stopped = true;
                continue;
            }

            if (draw is null)
            {
                answers.Add(new PreBetAnswer(PreBetError.TransactionFailed, target.Key));
                continue;
            }

            var sale = await SellAsync(rest, session, draw.Id, ticket);
            if (sale is null)
            {
                answers.Add(new PreBetAnswer(PreBetError.OutcomeUnknown, target.Key));
                stopped = true;
                continue;
            }

            answers.Add(sale.IsSold ? new PreBetAnswer(null, target.Key) : new PreBetAnswer(PreBetErrorOf(sale), target.Key));
            if (sale.Refusal == LoDeSaleRefusal.SessionEnded)
            {
                stopped = true;
            }
        }

        return LoDeAnswer.Ok(answers);
    });

    /// <summary>
    /// §5.5 (SLS:61-104, TLS:34-80, SC:1337-1407, 1551-1765): the player's tickets of the stream <c>id</c>, newest first, a page of
    /// <c>limit</c>, under <c>{records, page: {last, size, total}}</c> (<see cref="RecordOf"/>).
    /// </summary>
    private static Task HistoryAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await AuthenticateAsync(http, rest, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        if (rest.StreamOf(http.Request.Query["id"].ToString()) is not { } stream)
        {
            return LoDeAnswer.Refused(StatusCodes.Status404NotFound, NoStreamWords);
        }

        var limit = Parameter(http.Request, "limit", 60, 1, HistoryLimit);
        var page = Parameter(http.Request, "page", 1, 1, MaxPage);
        var tickets = await rest.Database.BoundedAsync(
            ct => rest.History.ReadPlayerTicketsAsync(LoDeMd5Options.GameId, stream.Key, session.PlayerId, (page - 1) * limit, limit, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new HistoryPage(
            [.. tickets.Lines.Select(line => RecordOf(line, rest.Calendar))],
            new HistoryPaging(Math.Max(1, (tickets.Total + limit - 1) / limit), limit, tickets.Total)));
    });

    /// <summary>
    /// §5.6 (SKQ:50-122): the stream's settled draws of <c>type</c>'s days — 1 today, 2 yesterday, 3 the last seven days, 4 this month
    /// (business days, Asia/Ho_Chi_Minh) — newest first, at most <c>size</c> (≤ <see cref="MostResults"/>), all on one page: the popup
    /// reads page 1 alone (SKQ:116-117) and takes <c>page.size</c> for the count it pages itself (SKQ:121-122).
    /// </summary>
    private static Task ResultsAsync(HttpContext http, Rest rest, string id) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(id) is not { } stream)
        {
            return LoDeAnswer.Refused(StatusCodes.Status404NotFound, NoStreamWords);
        }

        var today = rest.Calendar.BusinessDayOf(rest.Time.GetUtcNow());
        var (from, to) = Parameter(http.Request, "type", 1, 1, 4) switch
        {
            2 => (today.AddDays(-1), today.AddDays(-1)),
            3 => (today.AddDays(-6), today),
            4 => (new DateOnly(today.Year, today.Month, 1), today),
            _ => (today, today),
        };
        var size = Parameter(http.Request, "size", MostResults, 1, MostResults);
        var draws = await rest.Database.BoundedAsync(
            ct => rest.Md5.ReadSettledAsync(LoDeMd5Options.GameId, stream.Key, from, to, size, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new ResultPage([.. draws.Select(ResultRecordOf)], new ResultPaging(1, draws.Count)));
    });

    /// <summary>§5.6 (SKQ:73, 92-111): the settled draw of the stream whose code the player typed — a leading "#" taken off — or nothing.</summary>
    private static Task SearchAsync(HttpContext http, Rest rest, string id) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(id) is not { } stream)
        {
            return LoDeAnswer.Refused(StatusCodes.Status404NotFound, NoStreamWords);
        }

        var code = http.Request.Query["code"].ToString().Trim();
        if (code.StartsWith('#'))
        {
            code = code[1..];
        }

        var draw = DrawStreamSchedule.TryParseKey(code, out _, out _)
            ? await rest.Database.BoundedAsync(ct => rest.Md5.ReadSettledAsync(LoDeMd5Options.GameId, stream.Key, code, ct), cancellationToken)
            : null;
        return LoDeAnswer.Ok((IReadOnlyList<ResultRecord>)(draw is null ? [] : [ResultRecordOf(draw)]));
    });

    /// <summary>
    /// §5.1, §3.6 (SC:996, 3603, 3668): the statistics of the stream's <c>size</c> newest settled draws, not under <c>rows</c>:
    /// <c>more</c> and <c>less</c> the numbers that came most and least — <c>count</c> their appearances, <c>change</c> against the
    /// <c>size</c> draws before — and <c>not</c> those longest out, <c>count</c> the draws since each came.
    /// </summary>
    private static Task StatsAsync(HttpContext http, Rest rest, string id) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(id) is not { } stream)
        {
            return LoDeAnswer.Refused(StatusCodes.Status404NotFound, NoStreamWords);
        }

        var counted = Parameter(http.Request, "size", 100, 1, MostCounted);
        var sheets = await rest.Database.BoundedAsync(
            ct => rest.Md5.ReadSettledSheetsAsync(LoDeMd5Options.GameId, stream.Key, counted * 2, ct),
            cancellationToken);
        var statistics = LoDeNumberStatistics.Count(sheets, counted, ListedNumbers);
        return LoDeAnswer.Ok(new Stats(
            [.. statistics.Least.Select(item => new StatItem(item.Number, item.Appearances, item.Change))],
            [.. statistics.Most.Select(item => new StatItem(item.Number, item.Appearances, item.Change))],
            [.. statistics.LongestOut.Select(item => new StatItem(item.Number, item.DrawsSince, 0))]));
    });

    // ---------------------------------------------------------------------------------------------------------------------
    // Selling
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>One ticket into <paramref name="drawId"/>: null when its outcome is not known (never "not sold").</summary>
    private static Task<LoDeSale?> SellAsync(Rest rest, Session session, long drawId, DecidedTicket ticket)
    {
        var order = new LoDeTicketOrder(
            Guid.NewGuid(), LoDeMd5Options.GameId, drawId, session.PlayerId, session.LoginId, ticket.CategoryId, ticket.Numbers, ticket.UnitStake, ticket.Total);
        return LoDeSales.SellAsync(
            (asked, ct) => rest.Database.BoundedAsync(t => rest.Draws.SellAsync(asked, t), ct), order, LoDeSales.Budget, rest.Time, rest.Logger);
    }

    /// <summary>A draw that took no ticket: the game paused by its switch, or a draw past its close (or between two draws).</summary>
    private static async Task<string> ClosedWordsAsync(Rest rest, CancellationToken cancellationToken)
    {
        var state = await rest.Database.BoundedAsync(ct => rest.Switches.ReadAsync(LoDeMd5Options.GameId, ct), cancellationToken);
        return state is { Open: true } ? ClosedWords : PausedWords;
    }

    private static string PreBetErrorOf(LoDeSale sale) => sale.Refusal switch
    {
        LoDeSaleRefusal.InsufficientFunds => PreBetError.InsufficientBalance,
        LoDeSaleRefusal.Ticket => PreBetError.Of(sale.Ticket) ?? PreBetError.IllegalParam,
        LoDeSaleRefusal.UnknownCategory => PreBetError.IllegalParam,
        _ => PreBetError.TransactionFailed,
    };

    private static LoDeAnswer Every(IReadOnlyList<int> ahead, string error) =>
        LoDeAnswer.Ok((IReadOnlyList<PreBetAnswer>)[.. ahead.Select(_ => new PreBetAnswer(error))]);

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading a request
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The session of the URL's token (§2.3); null when it names no live login.</summary>
    private static Task<Session?> AuthenticateAsync(HttpContext http, Rest rest, CancellationToken cancellationToken)
    {
        var token = http.Request.Query["token"].ToString();
        return token.Length == 0
            ? Task.FromResult<Session?>(null)
            : rest.Database.BoundedAsync(ct => rest.Identity.AuthenticateSocketAsync(token, ct), cancellationToken);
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

    /// <summary><c>sessionsAheadList</c>: one to <see cref="LoDeMd5Options.MostSessionsAhead"/> distinct whole numbers in [1, 20].</summary>
    internal static IReadOnlyList<int>? AheadOf(JsonNode? node)
    {
        if (node is not JsonArray list || list.Count is < 1 or > LoDeMd5Options.MostSessionsAhead)
        {
            return null;
        }

        var ahead = new List<int>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonValue value || !value.TryGetValue<int>(out var j) || j is < 1 or > LoDeMd5Options.MostSessionsAhead || ahead.Contains(j))
            {
                return null;
            }

            ahead.Add(j);
        }

        return ahead;
    }

    /// <summary>A whole-number query parameter within [<paramref name="min"/>, <paramref name="max"/>]; <paramref name="fallback"/> when absent or not a number.</summary>
    private static int Parameter(HttpRequest request, string name, int fallback, int min, int max) =>
        int.TryParse(request.Query[name].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// A settled draw as TKQ:62-99 and SC:922-960 read it: <c>{code, result: {special, prize1 … prize7}, md5, origin}</c>, each prize's numbers
    /// joined with "-" (they split on it). Only ever a SETTLED draw (§7).
    /// </summary>
    internal static ResultRecord ResultRecordOf(LoDeMd5Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        return new ResultRecord(draw.Draw.DrawKey, ResultOf(draw), draw.Md5 ?? Unrevealed(draw), draw.Origin ?? Unrevealed(draw));
    }

    /// <summary>A settled draw's sheet, prize by prize; throws for a draw that is not settled — it is never told (§7).</summary>
    internal static DrawResult ResultOf(LoDeMd5Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        if (draw.Draw.Status != LoDeDrawStatus.Settled || draw.Draw.Sheet is not { } sheet)
        {
            throw new InvalidOperationException($"Lô Đề MD5 draw {draw.Draw.Id} is not settled: its sheet is not told.");
        }

        string Joined(Prize prize) => string.Join("-", sheet.NumbersOf(prize));
        return new DrawResult(
            sheet.Special, Joined(Prize.First), Joined(Prize.Second), Joined(Prize.Third), Joined(Prize.Fourth), Joined(Prize.Fifth),
            Joined(Prize.Sixth), Joined(Prize.Seventh));
    }

    private static string Unrevealed(LoDeMd5Draw draw) =>
        throw new InvalidOperationException($"Lô Đề MD5 draw {draw.Draw.Id} is settled without its commitment.");

    /// <summary>
    /// One ticket as TLS:34-80 and SC:1337-1407 read it. <c>status</c>: "RUNNING" until its draw is SETTLED (open, scheduled, closed:
    /// no result is told before the settlement, §7); then "WIN" when the ticket got anything back — <c>winAmount</c> what it got back, the
    /// row printing "+" before it — else "LOSE", the row printing "-" and the ticket's <c>amount</c>. A ticket of a voided draw (refunded,
    /// cost for cost) is "REFUND" with its cost in <c>winAmount</c>: the client has no word for it (L6, the contract's question 6, the
    /// owner's to answer) and shows the row without one. <c>bets</c> are the numbers as the client sent them — one entry joined with "-"
    /// for a Xiên or a Trượt (SRH:77-81), else one a number — each with the stake a number. Times are ISO 8601 with the +07:00 offset
    /// (<c>Date.parse</c>, SC:1647-1650).
    /// </summary>
    internal static TicketRecord RecordOf(LoDeTicketLine line, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(calendar);
        var ticket = line.Ticket;
        var draw = line.Draw;
        var (status, won) = draw.Status switch
        {
            LoDeDrawStatus.Settled => (ticket.Returned ?? throw new InvalidOperationException($"Lô Đề ticket {ticket.Id} of a settled draw has no result.")) > 0
                ? ("WIN", ticket.Returned.Value)
                : ("LOSE", 0L),
            LoDeDrawStatus.Voided => ("REFUND", ticket.Cost),
            _ => ("RUNNING", 0L),
        };
        IReadOnlyList<TicketBet> bets = BetKinds.CostsPerNumber(ticket.Kind)
            ? [.. ticket.Numbers.Select(number => new TicketBet(number, ticket.UnitStake))]
            : [new TicketBet(string.Join("-", ticket.Numbers), ticket.UnitStake)];
        return new TicketRecord(
            ticket.Id,
            ticket.Id,
            status,
            ticket.Cost,
            won,
            draw.DrawKey,
            line.CategoryName,
            ticket.CategoryId,
            bets,
            ticket.Price.RateBp,
            IsoOf(calendar, ticket.PlacedAt),
            IsoOf(calendar, draw.ClosesAt));
    }

    private static string IsoOf(BusinessCalendar calendar, DateTimeOffset instant) =>
        calendar.LocalTimeOf(instant).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>What the calls are answered from.</summary>
    internal sealed record Rest(
        IIdentityService Identity,
        LoDeDrawStore Draws,
        LoDeMd5Store Md5,
        LoDeHistoryStore History,
        IGameSwitches Switches,
        DatabaseWork Database,
        BusinessCalendar Calendar,
        TimeProvider Time,
        LoDeMd5Options Options,
        ILogger Logger)
    {
        /// <summary>The stream a query's or a path's id names; null for none.</summary>
        public LoDeMd5Stream? StreamOf(string id) =>
            int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) ? Options.StreamOf(minutes) : null;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A sale's success: the client reads nothing of it, but a POST's body must be truthy JSON (GHM:184-192).</summary>
    internal sealed record Empty;

    internal sealed record CategoryGroup(
        [property: JsonPropertyName("id")] short Id,
        [property: JsonPropertyName("betTypes")] IReadOnlyList<BetType> BetTypes);

    internal sealed record BetType(
        [property: JsonPropertyName("id")] short Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("rate"), JsonConverter(typeof(LoDeRateConverter))] long Rate,
        [property: JsonPropertyName("guide")] string Guide,
        [property: JsonPropertyName("payNumber")] int PayNumber,
        [property: JsonPropertyName("maxSelection")] int MaxSelection,
        [property: JsonPropertyName("minAmount")] long MinAmount,
        [property: JsonPropertyName("maxAmount")] long MaxAmount);

    internal sealed record StreamRow(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("name")] string Name);

    /// <summary>NSXS:74-99: an element without <c>error</c> is a draw bought; <c>roundCode</c> the client does not read (§8).</summary>
    internal sealed record PreBetAnswer(
        [property: JsonPropertyName("error"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error,
        [property: JsonPropertyName("roundCode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RoundCode = null);

    internal sealed record HistoryPage(
        [property: JsonPropertyName("records")] IReadOnlyList<TicketRecord> Records,
        [property: JsonPropertyName("page")] HistoryPaging Page);

    /// <summary>SLS:73-79, 102-103: <c>last</c> the last page's number, <c>size</c> a page's rows, <c>total</c> every row.</summary>
    internal sealed record HistoryPaging(
        [property: JsonPropertyName("last")] int Last,
        [property: JsonPropertyName("size")] int Size,
        [property: JsonPropertyName("total")] int Total);

    internal sealed record TicketRecord(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("betId")] long BetId,
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("winAmount")] long WinAmount,
        [property: JsonPropertyName("roundCode")] string RoundCode,
        [property: JsonPropertyName("betName")] string BetName,
        [property: JsonPropertyName("betTypeId")] short BetTypeId,
        [property: JsonPropertyName("bets")] IReadOnlyList<TicketBet> Bets,
        [property: JsonPropertyName("rate"), JsonConverter(typeof(LoDeRateConverter))] long Rate,
        [property: JsonPropertyName("time")] string Time,
        [property: JsonPropertyName("drawTime")] string DrawTime);

    internal sealed record TicketBet(
        [property: JsonPropertyName("number")] string Number,
        [property: JsonPropertyName("amount")] long Amount);

    internal sealed record ResultPage(
        [property: JsonPropertyName("records")] IReadOnlyList<ResultRecord> Records,
        [property: JsonPropertyName("page")] ResultPaging Page);

    internal sealed record ResultPaging(
        [property: JsonPropertyName("last")] int Last,
        [property: JsonPropertyName("size")] int Size);

    internal sealed record ResultRecord(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("result")] DrawResult Result,
        [property: JsonPropertyName("md5")] string Md5,
        [property: JsonPropertyName("origin")] string Origin);

    internal sealed record DrawResult(
        [property: JsonPropertyName("special")] string Special,
        [property: JsonPropertyName("prize1")] string Prize1,
        [property: JsonPropertyName("prize2")] string Prize2,
        [property: JsonPropertyName("prize3")] string Prize3,
        [property: JsonPropertyName("prize4")] string Prize4,
        [property: JsonPropertyName("prize5")] string Prize5,
        [property: JsonPropertyName("prize6")] string Prize6,
        [property: JsonPropertyName("prize7")] string Prize7);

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
        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề Siêu Tốc MD5: Nuôi số of player {PlayerId} stopped at draw {DrawKey}, which could not be scheduled; the tickets sold before it stand, nothing was tried after it")]
        public static partial void ScheduleFailed(ILogger logger, Exception exception, long playerId, string drawKey);
    }
}

/// <summary>The codes a Nuôi số draw's refusal is told by: the client's own (NSXS:10-23), but <see cref="OutcomeUnknown"/>.</summary>
internal static class PreBetError
{
    public const string IllegalParam = "ILLEGAL_PARAM";
    public const string ExceededQuantity = "EXCEEDED_QUANTITY";
    public const string Maintenance = "MAINTENANCE";
    public const string MinAmount = "MIN_AMOUNT";
    public const string MaxAmount = "MAX_AMOUNT";
    public const string InvalidNumber = "INVALID_NUMBER";
    public const string InsufficientBalance = "INSUFFICIENT_BALANCE";
    public const string TransactionFailed = "TRANSACTION_FAILED";

    /// <summary>
    /// The sale's outcome is not known: the ticket may stand (CLAUDE.md rule 10). Not one of the client's codes — it shows "Có lỗi xảy ra,
    /// vui lòng thử lại" — and never "TRANSACTION_FAILED", which says nothing was bought.
    /// </summary>
    public const string OutcomeUnknown = "OUTCOME_UNKNOWN";

    /// <summary>The code of a ticket the rules refused; null for a rule the client's codes do not name.</summary>
    public static string? Of(TicketRefusal? refusal) => refusal switch
    {
        TicketRefusal.NoNumbers or TicketRefusal.WrongCount or TicketRefusal.MalformedNumber or TicketRefusal.RepeatedNumber => InvalidNumber,
        TicketRefusal.TooManyNumbers => ExceededQuantity,
        TicketRefusal.UnitBelowMinimum => MinAmount,
        TicketRefusal.TotalAboveMaximum or TicketRefusal.ReturnOutOfRange => MaxAmount,
        TicketRefusal.TotalMismatch or TicketRefusal.NotOffered => IllegalParam,
        _ => null,
    };
}

/// <summary>A ticket as the client asks it (§5.4, §8): its stream, sub-mode and group, and its entries <c>{number, amount}</c>.</summary>
internal sealed record AskedTicket(int GameId, int BetTypeId, int CategoryId, IReadOnlyList<(string Number, long? Amount)> Entries)
{
    /// <summary>Whether every <c>amount</c> is a whole number of coins (L1: the client may send 2009.9999999999998).</summary>
    public bool WholeCoins => Entries.All(entry => entry.Amount is not null);

    /// <summary>
    /// The body's <c>gameId</c>, <c>betTypeId</c>, <c>categoryId</c> (whole numbers) and <c>selectedNumbers</c> (one to ten entries, each a
    /// string <c>number</c> and a numeric <c>amount</c>); null for anything else. An <c>amount</c> that is a number but not whole coins in
    /// [0, 2^53 − 1] is kept as null: the ticket is refused, saying why.
    /// </summary>
    public static AskedTicket? Read(JsonObject body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!WholeOf(body["gameId"], out var gameId) || !WholeOf(body["betTypeId"], out var betTypeId) || !WholeOf(body["categoryId"], out var categoryId)
            || body["selectedNumbers"] is not JsonArray selected || selected.Count is < 1 or > 10)
        {
            return null;
        }

        var entries = new List<(string, long?)>(selected.Count);
        foreach (var item in selected)
        {
            if (item is not JsonObject entry
                || entry["number"] is not JsonValue number || !number.TryGetValue<string>(out var text)
                || entry["amount"] is not JsonValue amount || amount.GetValueKind() != JsonValueKind.Number)
            {
                return null;
            }

            entries.Add((text, amount.TryGetValue<long>(out var coins) && coins is >= 0 and <= MoneyLimits.MaxAbsoluteAmount ? coins : null));
        }

        return new AskedTicket(gameId, betTypeId, categoryId, entries);
    }

    /// <summary>
    /// The ticket decided against the catalog: null when no enabled sub-mode of that id is in that group, or when an amount is not whole
    /// coins. Its refusal — told before anything is written — when the entries do not make one ticket of the sub-mode: a Xiên or a
    /// Trượt is ONE entry of its numbers joined with "-" (SRH:77-81), any other kind an entry a number; every entry stakes the same.
    /// The total is what the client showed: each entry's amount × the sub-mode's pay count (SC:1180), the sale's own check.
    /// </summary>
    public DecidedTicket? Ticket(IReadOnlyList<LoDeCategory> catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!WholeCoins
            || catalog.FirstOrDefault(category => category.Enabled && category.Id == BetTypeId && category.TypeOrder == CategoryId) is not { } category)
        {
            return null;
        }

        var unit = Entries[0].Amount!.Value;
        if (Entries.Any(entry => entry.Amount != unit))
        {
            return DecidedTicket.Refused(category.Id, LoDeMd5Rest.AmountsDifferWords, PreBetError.IllegalParam);
        }

        IReadOnlyList<string> numbers;
        if (BetKinds.CostsPerNumber(category.Kind))
        {
            numbers = [.. Entries.Select(entry => entry.Number)];
        }
        else if (Entries.Count == 1)
        {
            numbers = Entries[0].Number.Split('-');
        }
        else
        {
            return DecidedTicket.Refused(category.Id, LoDeMd5Rest.BadRequestWords, PreBetError.IllegalParam);
        }

        var total = (Int128)unit * category.Price.PayCount * Entries.Count;
        if (total > MoneyLimits.MaxAbsoluteAmount)
        {
            return DecidedTicket.Refused(category.Id, LoDeSales.TicketWords(TicketRefusal.TotalAboveMaximum, 0), PreBetError.MaxAmount);
        }

        var verdict = TicketAdmission.Decide(category.Kind, SheetLayout.North, numbers, unit, category.Price, (long)total);
        return verdict.Refusal is { } refusal
            ? DecidedTicket.Refused(category.Id, LoDeSales.TicketWords(refusal, verdict.Count), PreBetError.Of(refusal) ?? PreBetError.IllegalParam)
            : new DecidedTicket(category.Id, numbers, unit, verdict.Cost, null, null);
    }

    private static bool WholeOf(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue json && json.TryGetValue(out value) && value >= 1;
    }
}

/// <summary>A ticket the rules took — or the words and the Nuôi số code of why they refused it.</summary>
internal sealed record DecidedTicket(short CategoryId, IReadOnlyList<string> Numbers, long UnitStake, long Total, string? Refusal, string? RefusalCode)
{
    public static DecidedTicket Refused(short categoryId, string words, string code) => new(categoryId, [], 0, 0, words, code);
}
