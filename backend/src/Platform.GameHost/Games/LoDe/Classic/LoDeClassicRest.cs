using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Games.LoDe;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.LoDe.SieuToc;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// Lô Đề's REST calls (gid 302; docs/HOP-DONG-LO-DE.md §3): under <see cref="Prefix"/>, the root get-bid's lodeEndpoint names
/// with its "/" — the client joins some paths to it with one more (CA:60-214), which the edge folds (deploy/caddy/Caddyfile).
/// Every call sends the raw access token in Authorization; an answer is JSON, a refusal HTTP ≥ 400 with its <c>msg</c>
/// (contract §1.4). The stations, the draws and the tickets are the database's; the results are the state lottery's, kept
/// for good (game.lode_sheet) once its two sources agreed on them (<see cref="LoDeClassicDriver"/>).
/// </summary>
internal static partial class LoDeClassicRest
{
    public const string Prefix = "/lode";

    public const string ConfigPath = Prefix + "/config";

    /// <summary>The chat socket (the configuration's <c>ws_sport_domain</c>).</summary>
    public const string SocketPath = Prefix + "/ws";

    /// <summary>The live board's socket (get-bid's lodeWsEndpoint).</summary>
    public const string LivePath = Prefix + "/live";

    /// <summary>LC:500: an order succeeded only when its <c>msg</c> is exactly these words.</summary>
    public const string Sold = LoDeSieuTocRest.Sold;

    /// <summary>The client's own label for a day whose sale is over (lode/LoDe.scene, LbTimeoutNote; contract §3.3).</summary>
    public const string PastCutoff = "*Đã hết thời gian chốt sổ hôm nay. Vé cược sẽ được tính cho ngày hôm sau";

    /// <summary>Rows of a ranking: the client's popup has twenty places, and more breaks it (RankingPopup.ts:44-46).</summary>
    public const int RankedPlayers = 20;

    private const int PageLimit = 50;
    private const int MaxPage = 100_000;
    private const int OrderBodyLimit = 4 * 1024;

    /// <summary>The widest span of days a history or a ranking reads: the client's pickers reach far less.</summary>
    private const int MostDays = 400;

    private static readonly string[] RegionNames = ["", "bac", "trung", "nam"];

    public static WebApplication MapLoDeClassicRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<IIdentityService>(),
            app.Services.GetRequiredService<ILedgerAccounts>(),
            app.Services.GetRequiredService<LoDeDrawStore>(),
            app.Services.GetRequiredService<LoDeHistoryStore>(),
            app.Services.GetRequiredService<LoDeClassicStore>(),
            app.Services.GetRequiredService<IGameSwitches>(),
            app.Services.GetRequiredService<DatabaseWork>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<LoDeClassicOptions>(),
            // The virtual top, shown by its switch at each answer (the bot settings', or LoDeClassicBotOptions'); none without the bots' options.
            app.Services.GetService<LoDeClassicBotOptions>() is not null
                ? app.Services.GetRequiredService<LoDeClassicVirtualTop>()
                : null,
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LoDeClassicRest)));

        // The answers are built outside the route handlers (the ASP0016 analyzer reads a nested lambda's Task as the handler's).
        app.MapGet(ConfigPath, ConfigAsync);
        app.MapGet(Prefix + "/user", (HttpContext http) => UserAsync(http, rest));
        app.MapGet(Prefix + "/startdate", (HttpContext http) => StartDateAsync(http, rest));
        app.MapGet(Prefix + "/lastdate", (HttpContext http) => LastDateAsync(http, rest));
        app.MapGet(Prefix + "/cities", (HttpContext http) => CitiesAsync(http, rest));
        app.MapGet(Prefix + "/categories/{region}", (HttpContext http, string region) => CategoriesAsync(http, rest, region));
        app.MapPost(Prefix + "/order", (HttpContext http) => OrderAsync(http, rest));
        app.MapGet(Prefix + "/results", (HttpContext http) => ResultsAsync(http, rest));
        app.MapGet(Prefix + "/history", (HttpContext http) => HistoryAsync(http, rest));
        app.MapGet(Prefix + "/winner-list", (HttpContext http) => WinnersAsync(http, rest));
        app.MapGet(Prefix + "/live-schedule", (HttpContext http) => LiveScheduleAsync(http, rest));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The remote configuration, base64 of its JSON (CA:38-42), on the host the request came to — as 303's.</summary>
    private static Task ConfigAsync(HttpContext http)
    {
        var host = http.Request.Host.ToUriComponent();
        var json = JsonSerializer.Serialize(new RemoteConfig($"https://{host}{Prefix}", $"wss://{host}{SocketPath}", $"https://{host}"));
        http.Response.StatusCode = StatusCodes.Status200OK;
        http.Response.Headers.CacheControl = "no-store";
        http.Response.ContentType = "text/plain; charset=utf-8";
        return http.Response.WriteAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(json)), http.RequestAborted);
    }

    /// <summary>CA:25-34 (rows): the main balance in coins and the name the chat compares its own lines with (LC:147, 538).</summary>
    private static Task UserAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        var balances = await rest.Database.BoundedAsync(ct => rest.Ledger.ReadPlayerBalancesAsync([session.PlayerId], ct), cancellationToken);
        var main = balances.Count == 1 ? balances[0] : throw new InvalidOperationException($"Player {session.PlayerId} has no ledger accounts.");
        return LoDeAnswer.Ok(new Rows<UserRow>(new UserRow(main.Gold, session.DisplayName)));
    });

    /// <summary>CA:58-66: the first day still on sale, "DD-MM-YYYY" — today until the North's cutoff, the last of the day; then tomorrow.</summary>
    private static Task StartDateAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, _ =>
    {
        var now = rest.Time.GetUtcNow();
        var today = rest.Calendar.BusinessDayOf(now);
        var lastCutoff = rest.Options.DrawsAt.Keys.Max(region => rest.Options.DrawTimeOf(region, today, rest.Calendar)) - rest.Options.Cutoff;
        return Task.FromResult(LoDeAnswer.Ok(new Rows<DateRow>(new DateRow(DayText(now < lastCutoff ? today : today.AddDays(1))))));
    });

    /// <summary>CA:48-56: the newest day with a result kept, "DD-MM-YYYY" — yesterday before any is.</summary>
    private static Task LastDateAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        var last = await rest.Database.BoundedAsync(rest.Classic.ReadLastSheetDayAsync, cancellationToken);
        var day = last ?? rest.Calendar.BusinessDayOf(rest.Time.GetUtcNow()).AddDays(-1);
        return LoDeAnswer.Ok(new Rows<DateRow>(new DateRow(DayText(day))));
    });

    /// <summary>
    /// CA:88-105 (rows), contract §3.3: the stations that draw on <c>date</c> (any form of D-M-YYYY), of <c>region</c> when given
    /// (bac, trung, nam), each <c>{name, code, region, second_left}</c> — <c>second_left</c> "HH:MM:SS" to its region's next
    /// draw: today's while ahead, else tomorrow's (Timer.ts:60-102 counts it down and shows the cutoff's label in its last 15
    /// minutes and its first 30 after).
    /// </summary>
    private static Task CitiesAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (DayOf(http.Request.Query["date"].ToString()) is not { } day)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, "Ngày không hợp lệ!");
        }

        Region? only = null;
        var asked = http.Request.Query["region"].ToString();
        if (asked.Length > 0)
        {
            if (RegionOf(asked) is not { } region)
            {
                return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, "Miền không hợp lệ!");
            }

            only = region;
        }

        var now = rest.Time.GetUtcNow();
        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        var rows = stations
            .Where(station => station.DrawsOn(day) && (only is null || station.Region == only))
            // The North first: the client takes the list's first station as the one picked (LC:486).
            .OrderBy(station => (int)station.Region).ThenBy(station => station.Ord)
            .Select(station => new CityRow(station.Name, station.Code, RegionNames[(int)station.Region], Countdown(NextDrawOf(rest, station.Region, now) - now)))
            .ToList();
        return LoDeAnswer.Ok(new Rows<IReadOnlyList<CityRow>>(rows));
    });

    /// <summary>CA:120-130 (rows), contract §3.4: the region's groups, each sub-mode in its group's order — chosen by place.</summary>
    private static Task CategoriesAsync(HttpContext http, Rest rest, string region) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (RegionOf(region) is not { } of)
        {
            return LoDeAnswer.Refused(StatusCodes.Status404NotFound, "Miền không hợp lệ!");
        }

        var catalog = await rest.Database.BoundedAsync(ct => rest.Draws.ReadCatalogAsync(LoDeClassicOptions.GameId, of, ct), cancellationToken);
        var groups = catalog
            .Where(category => category.Enabled)
            .GroupBy(category => (category.TypeOrder, category.Type, category.GroupName))
            .OrderBy(group => group.Key.TypeOrder)
            .Select(group => new Group(
                group.Key.Type,
                group.Key.GroupName,
                [.. group.OrderBy(category => category.Order).Select(category => new SubMode(
                    category.Id, category.Code, category.Name, category.Price.RateBp, category.Price.PayCount, category.Guide))]));
        return LoDeAnswer.Ok(new Rows<IReadOnlyList<Group>>([.. groups]));
    });

    /// <summary>
    /// CA:144-152, LC:383-529, contract §3.5: an order in two steps, the same body twice.
    /// <list type="bullet">
    /// <item><b>confirm: false</b> — a preview, nothing written: its day (DD-MM-YYYY), its numbers joined with "-", its amounts and
    ///   the seconds left to its station's cutoff (the popup counts them down) — or, the day's sale over, the cutoff's words in
    ///   <c>note</c> and the station's next draw day in <c>date</c>, which the client offers to bet on instead.</item>
    /// <item><b>confirm: true</b> — the sale, everything checked again (step 1 holds nothing): <c>{success: true, msg: "Đánh đề
    ///   thành công"}</c> after its COMMIT (CLAUDE.md rule 19), under a request id chosen here once and asked again under it
    ///   until known (<see cref="LoDeSieuTocRest.SellAsync"/>).</item>
    /// </list>
    /// </summary>
    private static Task OrderAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return OrderRefused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        // A person the admin banned from this game buys no ticket (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); the page shows msg.
        if (Platform.GameHost.Realtime.GameGate.RefusalOf(http.RequestServices, session.PlayerId, LoDeClassicOptions.GameId) is { } banned)
        {
            return OrderRefused(StatusCodes.Status403Forbidden, banned);
        }

        if (await ReadOrderAsync(http.Request, cancellationToken) is not { } asked)
        {
            return OrderRefused(StatusCodes.Status400BadRequest, "Dữ liệu không hợp lệ!");
        }

        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        if (stations.FirstOrDefault(station => station.Code == asked.Station) is not { } at || at.Region != asked.Region)
        {
            return OrderRefused(StatusCodes.Status400BadRequest, "Đài không hợp lệ!");
        }

        var now = rest.Time.GetUtcNow();
        var closes = rest.Options.DrawTimeOf(at.Region, asked.Day, rest.Calendar) - rest.Options.Cutoff;
        if (!asked.Confirm)
        {
            if (!at.DrawsOn(asked.Day) || now >= closes)
            {
                return LoDeAnswer.Ok(new Rows<OrderPreview>(new OrderPreview(DayText(NextDrawDayOf(rest, at, now)), string.Join('-', asked.Numbers), asked.UnitStake, asked.Total, 0, PastCutoff)));
            }

            return LoDeAnswer.Ok(new Rows<OrderPreview>(new OrderPreview(
                DayText(asked.Day), string.Join('-', asked.Numbers), asked.UnitStake, asked.Total, (long)Math.Floor((closes - now).TotalSeconds), string.Empty)));
        }

        var draw = await rest.Database.BoundedAsync(
            ct => rest.Draws.ReadDrawAsync(LoDeClassicOptions.GameId, at.Code, LoDeClassicOptions.KeyOf(asked.Day), ct),
            cancellationToken);
        if (draw is null || draw.Status != LoDeDrawStatus.Open)
        {
            return OrderRefused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken));
        }

        var order = new LoDeTicketOrder(
            Guid.NewGuid(), LoDeClassicOptions.GameId, draw.Id, session.PlayerId, session.LoginId, asked.CategoryId, asked.Numbers, asked.UnitStake, asked.Total);
        if (await LoDeSieuTocRest.SellAsync((order, ct) => rest.Database.BoundedAsync(t => rest.Draws.SellAsync(order, t), ct), order, LoDeSieuTocRest.SaleBudget, rest.Time, rest.Logger) is not { } sale)
        {
            return OrderRefused(StatusCodes.Status503ServiceUnavailable, "Chưa rõ kết quả đặt vé, vui lòng xem lịch sử cược trước khi đặt lại!");
        }

        if (sale.IsSold)
        {
            return LoDeAnswer.Ok(new OrderReply(true, Sold));
        }

        return sale.Refusal switch
        {
            LoDeSaleRefusal.InsufficientFunds => OrderRefused(StatusCodes.Status400BadRequest, "Số dư trong tài khoản không đủ!"),
            LoDeSaleRefusal.SessionEnded => OrderRefused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused),
            LoDeSaleRefusal.Ticket => OrderRefused(StatusCodes.Status400BadRequest, LoDeSieuTocRest.TicketWords(sale.Ticket, sale.Count)),
            LoDeSaleRefusal.UnknownCategory => OrderRefused(StatusCodes.Status400BadRequest, "Loại cược không hợp lệ!"),
            _ => OrderRefused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken)),
        };
    });

    /// <summary>
    /// CA:107-118 (rows), ResultHistory.ts:50-129: the kept sheet of <c>city</c>'s <c>date</c> — <c>result.special</c> empty
    /// while there is none ("chưa có kết quả") —, prizes 2 to 8 joined with "-" (the client splits on it); no eighth in the North.
    /// </summary>
    private static Task ResultsAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (DayOf(http.Request.Query["date"].ToString()) is not { } day)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, "Ngày không hợp lệ!");
        }

        var city = http.Request.Query["city"].ToString();
        var kept = city.Length is > 0 and <= 16
            ? await rest.Database.BoundedAsync(ct => rest.Classic.ReadSheetAsync(city, day, ct), cancellationToken)
            : null;
        return LoDeAnswer.Ok(new Rows<ResultRow>(new ResultRow(kept is null ? Prizes.None : Prizes.Of(kept.Sheet))));
    });

    /// <summary>
    /// CA:154-167 (the whole body), BH:155-190: the player's tickets of the draws of <c>from</c> to <c>to</c> (DD-MM-YYYY), newest
    /// first, <c>limit</c> a page, under <c>{rows, attrs: {last_page}}</c> (<see cref="HistoryRowOf"/>).
    /// </summary>
    private static Task HistoryAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        if (SpanOf(http.Request, rest) is not { } span)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, "Ngày không hợp lệ!");
        }

        var (from, to) = span;
        var limit = Parameter(http.Request, "limit", 10, 1, PageLimit);
        var page = Parameter(http.Request, "page", 1, 1, MaxPage);
        var stations = (await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken)).ToDictionary(station => station.Code);
        var tickets = await rest.Database.BoundedAsync(
            ct => rest.History.ReadPlayerTicketsAsync(LoDeClassicOptions.GameId, session.PlayerId, from, to, (page - 1) * limit, limit, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new HistoryPage(
            [.. tickets.Lines.Select(line => HistoryRowOf(line, stations.GetValueOrDefault(line.Draw.Stream)))],
            new HistoryAttrs(Math.Max(1, (tickets.Total + limit - 1) / limit))));
    });

    /// <summary>
    /// CA:169-182 (the whole body), RankingPopup.ts:36-50: the best net winners of the draws of <c>from</c> to <c>to</c> (the
    /// client sends YYYY-M-D, the same day twice), <c>{rank, displayName, amount, city_name}</c>, twenty at most — real players
    /// (<see cref="LoDeHistoryStore.ReadWinnersAsync"/>) and, with the virtual top on (<see cref="LoDeClassicBotOptions.VirtualTopEnabled"/>),
    /// a day's ranked by amount among its virtual winners (<see cref="LoDeClassicVirtualTop"/>), each real one with its own amount.
    /// </summary>
    private static Task WinnersAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (SpanOf(http.Request, rest) is not { } span)
        {
            return LoDeAnswer.Refused(StatusCodes.Status400BadRequest, "Ngày không hợp lệ!");
        }

        var (from, to) = span;
        var limit = Parameter(http.Request, "limit", RankedPlayers, 1, RankedPlayers);
        var stations = (await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken)).ToDictionary(station => station.Code);
        IEnumerable<LoDeStationWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.History.ReadWinnersAsync(LoDeClassicOptions.GameId, from, to, limit, ct),
            cancellationToken);
        if (rest.Top is { Shows: true } top && from == to)
        {
            winners = winners.Concat(await top.StandingsAsync(from, [.. stations.Values], rest.Time.GetUtcNow(), cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(limit);
        }

        return LoDeAnswer.Ok(new Rows<IReadOnlyList<WinnerRow>>([.. winners.Select((winner, index) => new WinnerRow(
            index + 1, winner.DisplayName, winner.Net, stations.GetValueOrDefault(winner.Station)?.Name ?? winner.Station))]));
    });

    /// <summary>
    /// CA:226-235 (rows), LC:98-114: today's stations, each <c>{sessionId: "yyyyMMdd-mien-code", status}</c> — RUNNING from its
    /// region's draw for <see cref="LoDeClassicOptions.ReadingWindow"/> (the client then opens the live socket), WAITING before,
    /// DONE after.
    /// </summary>
    private static Task LiveScheduleAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        var now = rest.Time.GetUtcNow();
        var today = rest.Calendar.BusinessDayOf(now);
        var stations = await rest.Database.BoundedAsync(rest.Classic.ReadStationsAsync, cancellationToken);
        var cities = stations.Where(station => station.DrawsOn(today)).Select(station =>
        {
            var drawsAt = rest.Options.DrawTimeOf(station.Region, today, rest.Calendar);
            var status = now < drawsAt ? "WAITING" : now < drawsAt + rest.Options.ReadingWindow ? "RUNNING" : "DONE";
            return new LiveCity(LiveKeyOf(today, station), status);
        });
        return LoDeAnswer.Ok(new Rows<LiveSchedule>(new LiveSchedule([.. cities])));
    });

    // ---------------------------------------------------------------------------------------------------------------------
    // What the calls share
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A station's key on the live board and in the schedule: "yyyyMMdd-mien-code" (LC:803-846 splits on "-").</summary>
    internal static string LiveKeyOf(DateOnly day, LoDeStation station) =>
        $"{LoDeClassicOptions.KeyOf(day)}-{RegionNames[(int)station.Region]}-{station.Code}";

    internal static Region? RegionOf(string name) => name switch
    {
        "bac" => Region.North,
        "trung" => Region.Central,
        "nam" => Region.South,
        _ => null,
    };

    /// <summary>"DD-MM-YYYY": how the client reads a day (LC:190-218).</summary>
    internal static string DayText(DateOnly day) => day.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    /// <summary>A day as the client writes one: D-M-YYYY with or without its zeros, DD/MM/YYYY, or YYYY-M-D (contract §3.2).</summary>
    internal static DateOnly? DayOf(string text)
    {
        string[] forms = ["d-M-yyyy", "dd-MM-yyyy", "d/M/yyyy", "dd/MM/yyyy", "yyyy-M-d", "yyyy-MM-dd"];
        return DateOnly.TryParseExact(text.Trim(), forms, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
    }

    /// <summary>"HH:MM:SS", rounded up, never below zero.</summary>
    internal static string Countdown(TimeSpan left)
    {
        var seconds = Math.Max(0, (long)Math.Ceiling(left.TotalSeconds));
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 3600:D2}:{seconds / 60 % 60:D2}:{seconds % 60:D2}");
    }

    private static DateTimeOffset NextDrawOf(Rest rest, Region region, DateTimeOffset now)
    {
        var today = rest.Calendar.BusinessDayOf(now);
        var drawsAt = rest.Options.DrawTimeOf(region, today, rest.Calendar);
        return now < drawsAt ? drawsAt : rest.Options.DrawTimeOf(region, today.AddDays(1), rest.Calendar);
    }

    /// <summary>
    /// The first day the station draws whose sale is still on: today while before its cutoff, then its next draw day — within
    /// the days the driver keeps open (<see cref="LoDeClassicOptions.DaysAhead"/>), so that the day offered takes the order.
    /// </summary>
    private static DateOnly NextDrawDayOf(Rest rest, LoDeStation station, DateTimeOffset now)
    {
        var day = rest.Calendar.BusinessDayOf(now);
        for (var k = 0; k < rest.Options.DaysAhead; k++, day = day.AddDays(1))
        {
            if (station.DrawsOn(day) && now < rest.Options.DrawTimeOf(station.Region, day, rest.Calendar) - rest.Options.Cutoff)
            {
                return day;
            }
        }

        return day;
    }

    /// <summary>A span of days from <c>from</c> and <c>to</c>, each in any form the client writes, at most <see cref="MostDays"/> long; null when unreadable.</summary>
    private static (DateOnly From, DateOnly To)? SpanOf(HttpRequest request, Rest rest)
    {
        var today = rest.Calendar.BusinessDayOf(rest.Time.GetUtcNow());
        var from = DayOf(request.Query["from"].ToString()) ?? today;
        var to = DayOf(request.Query["to"].ToString()) ?? today;
        if (to < from || to.DayNumber - from.DayNumber > MostDays)
        {
            return null;
        }

        return (from, to);
    }

    private static int Parameter(HttpRequest request, string name, int fallback, int least, int most)
    {
        var text = request.Query[name].ToString();
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? Math.Clamp(value, least, most) : fallback;
    }

    private static LoDeAnswer OrderRefused(int status, string message) => new(status, new OrderReply(false, message));

    /// <summary>A draw that takes no ticket: the game paused by its switch, or a draw past its cutoff (or none of that day).</summary>
    private static async Task<string> ClosedWordsAsync(Rest rest, CancellationToken cancellationToken)
    {
        var state = await rest.Database.BoundedAsync(ct => rest.Switches.ReadAsync(LoDeClassicOptions.GameId, ct), cancellationToken);
        return state is { Open: true } ? "Đã hết thời gian chốt sổ của ngày này, vui lòng chọn ngày khác!" : "Trò chơi đang bảo trì";
    }

    /// <summary>
    /// The order as LC:407-416 writes it, read strictly: <c>amount</c>, <c>amount_one</c> whole coins (strings of digits, or whole
    /// numbers), <c>city_code</c>, <c>category_id</c>, <c>numbers</c> strings, <c>date</c> a day, <c>region</c> bac/trung/nam,
    /// <c>confirm</c> a boolean. Null for anything else — nothing is guessed.
    /// </summary>
    internal static async Task<ClassicOrder?> ReadOrderAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        var buffer = new byte[OrderBodyLimit];
        var read = 0;
        while (read < buffer.Length && await request.Body.ReadAsync(buffer.AsMemory(read), cancellationToken) is var count and > 0)
        {
            read += count;
        }

        if (read == buffer.Length)
        {
            return null;
        }

        JsonObject? body;
        try
        {
            body = JsonNode.Parse(buffer.AsSpan(0, read)) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (body is null
            || Coins(body["amount"]) is not { } total
            || Coins(body["amount_one"]) is not { } unit
            || body["city_code"] is not JsonValue city || !city.TryGetValue<string>(out var station) || station.Length is < 1 or > 16
            || body["category_id"] is not JsonValue category || !category.TryGetValue<int>(out var categoryId) || categoryId is < 1 or > short.MaxValue
            || body["date"] is not JsonValue date || !date.TryGetValue<string>(out var dayText) || DayOf(dayText) is not { } day
            || body["region"] is not JsonValue region || !region.TryGetValue<string>(out var regionText) || RegionOf(regionText) is not { } of
            || body["confirm"] is not JsonValue confirm || !confirm.TryGetValue<bool>(out var confirmed)
            || body["numbers"] is not JsonArray numbers || numbers.Count > 100)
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

        return new ClassicOrder(total, unit, station, (short)categoryId, picked, day, of, confirmed);
    }

    private static long? Coins(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var text))
        {
            return text.Length is >= 1 and <= 15 && text.All(char.IsAsciiDigit) ? long.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture) : null;
        }

        return value.TryGetValue<long>(out var whole) && whole is >= 0 and <= (1L << 53) - 1 ? whole : null;
    }

    /// <summary>
    /// One ticket as BH:155-190 reads it: <c>status</c> 1 "Thắng" when the settled ticket got back more than it cost, 2 "Thua"
    /// otherwise, 3 "Huỷ vé" when its draw was voided, 0 "Đang chờ" until settled; <c>amount_win</c> what it made (got back
    /// less cost); <c>numbers_win</c> its numbers that came out and <c>resultWin</c> the prizes they came out in — both from the
    /// family's own settlement of the stored sheet, told once the draw is settled; <c>date</c> DD/MM/YYYY (the detail turns
    /// "/" into "-" for /results, BettingHistoryRow.ts:62); <c>city.region</c> a number (BH:169, L6).
    /// </summary>
    internal static HistoryRow HistoryRowOf(LoDeTicketLine line, LoDeStation? station)
    {
        ArgumentNullException.ThrowIfNull(line);
        var ticket = line.Ticket;
        var draw = line.Draw;
        IReadOnlyList<string> numbersOut = [];
        var won = WonPrizes.Empty(draw.Layout);
        int status;
        long made = 0;
        switch (draw.Status)
        {
            case LoDeDrawStatus.Settled:
                var sheet = draw.Sheet ?? throw new InvalidOperationException($"Lô Đề draw {draw.Id} is settled without a sheet.");
                var result = Settlement.SettleOne(sheet, ticket.ToTicket());
                var returned = ticket.Returned ?? throw new InvalidOperationException($"Lô Đề ticket {ticket.Id} of a settled draw has no result.");
                made = returned - ticket.Cost;
                status = made > 0 ? 1 : 2;
                numbersOut = result.NumbersOut;
                won = Prizes.WonOf(result.Matched, sheet.Layout);
                break;

            case LoDeDrawStatus.Voided:
                status = 3;
                break;

            default:
                status = 0;
                break;
        }

        return new HistoryRow(
            draw.BusinessDay.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            new CityOfRow(draw.Stream, station?.Name ?? draw.Stream, (int)draw.Region),
            new CategoryName(line.CategoryName),
            string.Join('-', ticket.Numbers),
            numbersOut,
            ticket.Cost,
            ticket.UnitStake,
            made,
            won,
            status);
    }

    /// <summary>What the calls are answered from.</summary>
    internal sealed record Rest(
        IIdentityService Identity,
        ILedgerAccounts Ledger,
        LoDeDrawStore Draws,
        LoDeHistoryStore History,
        LoDeClassicStore Classic,
        IGameSwitches Switches,
        DatabaseWork Database,
        BusinessCalendar Calendar,
        TimeProvider Time,
        LoDeClassicOptions Options,
        LoDeClassicVirtualTop? Top,
        ILogger Logger);

    /// <summary>An order as the client wrote it, read but not yet decided.</summary>
    internal sealed record ClassicOrder(long Total, long UnitStake, string Station, short CategoryId, IReadOnlyList<string> Numbers, DateOnly Day, Region Region, bool Confirm);

    // ---------------------------------------------------------------------------------------------------------------------
    // The wire (every name as the client reads it — CLAUDE.md §2)
    // ---------------------------------------------------------------------------------------------------------------------

    private sealed record RemoteConfig(
        [property: JsonPropertyName("sport_domain")] string SportDomain,
        [property: JsonPropertyName("ws_sport_domain")] string WsSportDomain,
        [property: JsonPropertyName("api_domain")] string ApiDomain);

    private sealed record Rows<T>([property: JsonPropertyName("rows")] T Value);

    private sealed record UserRow(
        [property: JsonPropertyName("balance")] long Balance,
        [property: JsonPropertyName("displayName")] string DisplayName);

    private sealed record DateRow([property: JsonPropertyName("date")] string Date);

    private sealed record CityRow(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("region")] string Region,
        [property: JsonPropertyName("second_left")] string SecondLeft);

    private sealed record Group(
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("children")] IReadOnlyList<SubMode> Children);

    private sealed record SubMode(
        [property: JsonPropertyName("id")] short Id,
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("rate"), JsonConverter(typeof(LoDeRateConverter))] long Rate,
        [property: JsonPropertyName("pay_number")] int PayNumber,
        [property: JsonPropertyName("guide")] string Guide);

    /// <summary>LC:418-437: the preview's fields, as the confirm popup shows them.</summary>
    private sealed record OrderPreview(
        [property: JsonPropertyName("date")] string Date,
        [property: JsonPropertyName("numbers")] string Numbers,
        [property: JsonPropertyName("amount_one")] long AmountOne,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("remainingTime")] long RemainingTime,
        [property: JsonPropertyName("note")] string Note);

    private sealed record OrderReply(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("msg")] string Msg);

    private sealed record ResultRow([property: JsonPropertyName("result")] Prizes Result);

    /// <summary>A sheet's prizes as ResultHistory.ts:50-129 reads them: one number for the special and the first, the others joined with "-".</summary>
    private sealed record Prizes(
        [property: JsonPropertyName("special")] string Special,
        [property: JsonPropertyName("prize1")] string Prize1,
        [property: JsonPropertyName("prize2")] string Prize2,
        [property: JsonPropertyName("prize3")] string Prize3,
        [property: JsonPropertyName("prize4")] string Prize4,
        [property: JsonPropertyName("prize5")] string Prize5,
        [property: JsonPropertyName("prize6")] string Prize6,
        [property: JsonPropertyName("prize7")] string Prize7,
        [property: JsonPropertyName("prize8"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Prize8)
    {
        public static Prizes None { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, null);

        public static Prizes Of(PrizeSheet sheet)
        {
            string Joined(Prize prize) => string.Join('-', sheet.NumbersOf(prize));
            return new Prizes(
                sheet.Special,
                Joined(Prize.First),
                Joined(Prize.Second),
                Joined(Prize.Third),
                Joined(Prize.Fourth),
                Joined(Prize.Fifth),
                Joined(Prize.Sixth),
                Joined(Prize.Seventh),
                sheet.Layout.TierOf(Prize.Eighth) is null ? null : Joined(Prize.Eighth));
        }

        // The prizes a ticket's numbers came out in, each the full numbers joined with "," — under WonPrizes' names.
        public static WonPrizes WonOf(IReadOnlyList<SheetPosition> matched, SheetLayout layout)
        {
            string Of(Prize prize) => string.Join(",", matched.Where(position => position.Prize == prize).Select(position => position.Number));
            return new WonPrizes(
                Of(Prize.Special), Of(Prize.First), Of(Prize.Second), Of(Prize.Third), Of(Prize.Fourth), Of(Prize.Fifth), Of(Prize.Sixth), Of(Prize.Seventh),
                layout.TierOf(Prize.Eighth) is null ? null : Of(Prize.Eighth));
        }
    }

    /// <summary>BH:169-171 (and its detail): the prizes a ticket came out in, as 303's, with the Central and South's eighth.</summary>
    internal sealed record WonPrizes(
        [property: JsonPropertyName("SPECIAL")] string Special,
        [property: JsonPropertyName("PRIZE1")] string Prize1,
        [property: JsonPropertyName("PRIZE2")] string Prize2,
        [property: JsonPropertyName("PRIZE3")] string Prize3,
        [property: JsonPropertyName("PRIZE4")] string Prize4,
        [property: JsonPropertyName("PRIZE5")] string Prize5,
        [property: JsonPropertyName("PRIZE6")] string Prize6,
        [property: JsonPropertyName("PRIZE7")] string Prize7,
        [property: JsonPropertyName("PRIZE8"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Prize8)
    {
        /// <summary>No prize won (a ticket not settled, voided): every one of the layout's prizes empty — never null, the detail reads them unchecked.</summary>
        public static WonPrizes Empty(SheetLayout layout) =>
            new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty,
                layout.TierOf(Prize.Eighth) is null ? null : string.Empty);
    }

    internal sealed record CityOfRow(
        [property: JsonPropertyName("code")] string Code,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("region")] int Region);

    internal sealed record CategoryName([property: JsonPropertyName("name")] string Name);

    internal sealed record HistoryRow(
        [property: JsonPropertyName("date")] string Date,
        [property: JsonPropertyName("city")] CityOfRow City,
        [property: JsonPropertyName("category")] CategoryName Category,
        [property: JsonPropertyName("numbers")] string Numbers,
        [property: JsonPropertyName("numbers_win")] IReadOnlyList<string> NumbersWin,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("amount_one")] long AmountOne,
        [property: JsonPropertyName("amount_win")] long AmountWin,
        [property: JsonPropertyName("resultWin")] WonPrizes ResultWin,
        [property: JsonPropertyName("status")] int Status);

    private sealed record HistoryPage(
        [property: JsonPropertyName("rows")] IReadOnlyList<HistoryRow> Rows,
        [property: JsonPropertyName("attrs")] HistoryAttrs Attrs);

    private sealed record HistoryAttrs([property: JsonPropertyName("last_page")] int LastPage);

    private sealed record WinnerRow(
        [property: JsonPropertyName("rank")] int Rank,
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("city_name")] string CityName);

    private sealed record LiveSchedule([property: JsonPropertyName("cities")] IReadOnlyList<LiveCity> Cities);

    private sealed record LiveCity(
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("status")] string Status);
}
