using System.Globalization;
using System.Text;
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

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// Lô Đề Nhanh's REST calls under <see cref="Prefix"/> (docs/HOP-DONG-LO-DE.md §2): the remote configuration, the player, the
/// catalog, the streams, the draw on now, an order, the results, the player's tickets, the numbers' statistics and the day's
/// winners. Client sources are cited from <c>Client/assets/lodesieutoc/_restored_scripts/</c>: SC = r001/LDSTController.ts,
/// SCA = r002/LDSTCallApi.ts, SLR = r006/LDSTLiveResult.ts, SRH = r006/LDSTResultHistory.ts, SBH = r000/LDSTBettingHistory.ts,
/// SBR = r000/LDSTBettingHistoryRow.ts. The conventions — a JSON body with <c>msg</c> on every refusal, the raw token — are
/// the family's (<see cref="LoDeAnswers"/>).
/// </summary>
/// <remarks>
/// <c>{gid}</c> is a STREAM's id (60, 180, 300: its period in seconds, <see cref="LoDeSieuTocOptions"/>), never 303. Money is in
/// whole coins (contract §1.5). A sheet is never told before its draw is closed — and the stream's results and statistics
/// only count draws whose reveal window is over: the client's machine shows the sheet first (contract §2.4).
/// </remarks>
internal static partial class LoDeSieuTocRest
{
    /// <summary>Where <c>lodesieutocEndpoint</c> points (get-bid): the client appends "/user", "/order/60"… (SCA:26-193).</summary>
    public const string Prefix = "/lodesieutoc";

    /// <summary>The remote configuration (endpoints.json's <c>lodesieutoc.RemoteConfigURL</c>, read by SCA:37-44).</summary>
    public const string ConfigPath = Prefix + "/config";

    /// <summary>The chat socket (the configuration's <c>ws_sport_domain</c>).</summary>
    public const string SocketPath = Prefix + "/ws";

    /// <summary>SC:183: an order succeeded only when its <c>msg</c> is exactly these words.</summary>
    public const string Sold = "Đánh đề thành công";

    /// <summary>A stream's newest drawn draws the time-left shows: the result table's picker has six places, the last "Xem Tất Cả" (scene ComboResultSessionPicker).</summary>
    public const int ShownDraws = 5;

    /// <summary>The most draws a statistics answer counts (the client asks 100 or 300, LDSTAnalytics.ts:68-78) and the window it compares with.</summary>
    public const int MostCounted = 500;

    /// <summary>Rows of a ranking: the panel has ten (LDSTRankingPanel.ts:54).</summary>
    public const int RankedPlayers = 10;

    /// <summary>The most numbers a statistics list shows (LDSTAnalytics.ts:110-121: ten places a list).</summary>
    public const int ListedNumbers = 10;

    /// <summary>The most rows one page of results or history holds: far above the client's 3 and 5.</summary>
    private const int PageLimit = 50;

    /// <summary>The highest page number taken: far above any stream's, and a number whose rows' offset stays small.</summary>
    private const int MaxPage = 100_000;

    /// <summary>The most bytes of an order's body read: the client's is about two hundred (SC:158-164).</summary>
    private const int OrderBodyLimit = 4 * 1024;

    /// <summary>
    /// How long one order may take to be known: its attempts under ONE request id (the sale's ledger key), each within the
    /// database door's budget. Past it the outcome is said to be unknown — never retried under a new id (CLAUDE.md rule 10).
    /// </summary>
    internal static readonly TimeSpan SaleBudget = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan SaleRetryPause = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Lô Đề Nhanh's calls. Requires what the host has from <c>AddPlatformDefaults</c> (the database, the ledger, the clock, the
    /// calendar), <c>AddPlatformIdentity</c>, the realtime services (<see cref="DatabaseWork"/>) and <see cref="LoDeSieuTocHosting"/>.
    /// </summary>
    public static WebApplication MapLoDeSieuTocRest(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var rest = new Rest(
            app.Services.GetRequiredService<IIdentityService>(),
            app.Services.GetRequiredService<ILedgerAccounts>(),
            app.Services.GetRequiredService<LoDeDrawStore>(),
            app.Services.GetRequiredService<LoDeHistoryStore>(),
            app.Services.GetRequiredService<IGameSwitches>(),
            app.Services.GetRequiredService<DatabaseWork>(),
            app.Services.GetRequiredService<BusinessCalendar>(),
            app.Services.GetRequiredService<TimeProvider>(),
            app.Services.GetRequiredService<LoDeSieuTocOptions>(),
            app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(LoDeSieuTocRest)),
            // The virtual top, shown by its switch at each answer (the bot settings', or LoDeSieuTocBotOptions'); a host without the bots'
            // options has none.
            app.Services.GetService<LoDeSieuTocBotOptions>() is not null
                ? app.Services.GetRequiredKeyedService<LoDeVirtualTop>(LoDeSieuTocOptions.GameId)
                : null);

        // The answers are built outside the route handlers (the ASP0016 analyzer reads a nested lambda's Task as the handler's).
        app.MapGet(ConfigPath, ConfigAsync);
        app.MapGet(Prefix + "/user", (HttpContext http) => UserAsync(http, rest));
        app.MapGet(Prefix + "/categories", (HttpContext http) => CategoriesAsync(http, rest));
        app.MapGet(Prefix + "/game-list", (HttpContext http) => GameListAsync(http, rest));
        app.MapGet(Prefix + "/time-left/{gid}", (HttpContext http, string gid) => TimeLeftAsync(http, rest, gid));
        app.MapPost(Prefix + "/order/{gid}", (HttpContext http, string gid) => OrderAsync(http, rest, gid));
        app.MapGet(Prefix + "/results/{gid}", (HttpContext http, string gid) => ResultsAsync(http, rest, gid));
        app.MapGet(Prefix + "/history/{gid}", (HttpContext http, string gid) => HistoryAsync(http, rest, gid));
        app.MapGet(Prefix + "/analytics/{gid}", (HttpContext http, string gid) => AnalyticsAsync(http, rest, gid));
        app.MapGet(Prefix + "/winner-list", (HttpContext http) => WinnersAsync(http, rest));
        return app;
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // The calls
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The remote configuration, as base64 of its JSON (SCA:37-44 reads it with <c>atob</c>): <c>ws_sport_domain</c> is the
    /// chat socket, <c>api_domain</c> the base of the token's renewal (LDSTConfig.ts:36-41: <c>api_domain + "/id?command=
    /// refreshToken&amp;refreshToken="</c>, the lobby's own <c>/id</c>), <c>sport_domain</c> the base only the dead
    /// get-token used (SC:609-611): this game's prefix. The host is the one the request came to, as Sicbo's.
    /// </summary>
    private static Task ConfigAsync(HttpContext http)
    {
        var host = http.Request.Host.ToUriComponent();
        var json = JsonSerializer.Serialize(new RemoteConfig($"https://{host}{Prefix}", $"wss://{host}{SocketPath}", $"https://{host}"));
        http.Response.StatusCode = StatusCodes.Status200OK;
        http.Response.Headers.CacheControl = "no-store";
        http.Response.ContentType = "text/plain; charset=utf-8";
        return http.Response.WriteAsync(Convert.ToBase64String(Encoding.UTF8.GetBytes(json)), http.RequestAborted);
    }

    /// <summary>SCA:26-35 (rows): the main balance in coins and the name the chat compares its own lines with (SC:214, 540).</summary>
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

    /// <summary>
    /// SCA:117-126 (rows), SC:572-584: the groups, each <c>{type, name, children}</c> — the client keeps the six types it knows
    /// and puts them in its own order, its six buttons indexed without a check (LDSTModePicker.ts:74-79) — and each sub-mode
    /// <c>{id, code, name, rate, pay_number, guide}</c> (LDSTModePicker.ts:114-124; SC:794-798). The rate is the catalog's,
    /// the very price a ticket is sold at; a disabled sub-mode is not shown.
    /// </summary>
    private static Task CategoriesAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        var catalog = await rest.Database.BoundedAsync(
            ct => rest.Draws.ReadCatalogAsync(LoDeSieuTocOptions.GameId, LoDeSieuTocOptions.SheetRegion, ct),
            cancellationToken);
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

    /// <summary>SCA:151-160 (rows): every stream <c>{id, name}</c> — at most three, the picker's places (contract §2.2).</summary>
    private static Task GameListAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, _ =>
        Task.FromResult(LoDeAnswer.Ok(new Rows<IReadOnlyList<StreamRow>>([.. rest.Options.Streams.Select(stream => new StreamRow(stream.Id, stream.Name))]))));

    /// <summary>
    /// SCA:161-170 (rows), SC:732-753: the stream's draw on now (<see cref="TimeLeftOf"/>). No token: the client sends none.
    /// </summary>
    private static Task TimeLeftAsync(HttpContext http, Rest rest, string gid) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(gid) is not { } stream)
        {
            return NoSuchStream;
        }

        var view = await rest.Database.BoundedAsync(
            ct => rest.History.ReadStreamAsync(LoDeSieuTocOptions.GameId, stream.Key, ShownDraws, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new Rows<TimeLeft>(TimeLeftOf(view, stream, rest.Calendar)));
    });

    /// <summary>
    /// The draw on now, as SC:732-753 and SLR:185-279 read it:
    /// <list type="bullet">
    /// <item><b>status 1</b> while the newest drawn draw is in its reveal window: <c>current</c> is that draw, <c>result[0]</c>
    ///   its sheet (SLR:188) — the machine shows it — and <c>timeleft</c> the window's seconds left. It is never 1 without
    ///   <c>result[0]</c>: a draw past its close and not yet drawn is no reveal at all.</item>
    /// <item><b>status 0</b> otherwise: <c>next</c> is the open draw and <c>timeleft</c> the seconds to its close (the client
    ///   opens its machine for it then, SC:749, and asks again half a second later, SC:745) — 0 when its close has come and it is
    ///   not drawn yet: the client asks again every half second until it is. With no open draw (the switch closed, the driver
    ///   not there yet) <c>next</c> is the draw the schedule has open now.</item>
    /// </list>
    /// <c>last</c> is the newest drawn draws, newest first (the result table's picker; SRH:91-101 appends "Xem Tất Cả"), and
    /// <c>result</c> has each of them — the table looks <c>current</c> and every one of <c>last</c> up unchecked (SRH:106-110).
    /// Seconds are rounded up: the client never asks again before the change it waits for.
    /// </summary>
    internal static TimeLeft TimeLeftOf(LoDeStreamView view, LoDeSieuTocStream stream, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(stream);
        var now = view.Now;
        var newest = view.Drawn.Count > 0 ? view.Drawn[0] : null;
        var revealing = newest is { Status: LoDeDrawStatus.Closed } && now < newest.SettlesAt ? newest : null;
        var scheduled = view.Open is null ? stream.Schedule.OpenAt(calendar, now) : (StreamDraw?)null;
        var next = view.Open?.DrawKey ?? scheduled!.Value.Key;
        var nextCloses = view.Open?.ClosesAt ?? scheduled!.Value.ClosesAt;
        return new TimeLeft(
            revealing is null ? 0 : 1,
            revealing is null ? SecondsUntil(nextCloses, now) : SecondsUntil(revealing.SettlesAt, now),
            newest?.DrawKey ?? string.Empty,
            next,
            [.. view.Drawn.Select(draw => draw.DrawKey)],
            [.. view.Drawn.Select(LiveSheetOf)]);
    }

    /// <summary>
    /// SC:174-205, SCA:127-136: one ticket, one POST — <c>{amount, category_id, numbers, amount_one, times}</c> (SC:158-164; the
    /// body's <c>token</c> is not read: Authorization is). Sold ⇒ <c>{success: true, msg: "Đánh đề thành công"}</c>, after the
    /// sale's COMMIT (CLAUDE.md rule 19); refused ⇒ HTTP 4xx and the client's own words where it has them. The request id —
    /// the sale's ledger key — is chosen HERE, once, when the POST arrives: a sale whose outcome is not known is asked again
    /// under it (<see cref="SellAsync"/>), and a second POST is a second ticket, as the client's double click always was.
    /// </summary>
    private static Task OrderAsync(HttpContext http, Rest rest, string gid) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(gid) is not { } stream)
        {
            return OrderRefused(StatusCodes.Status404NotFound, NoSuchDrawWords);
        }

        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return OrderRefused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        // A person the admin banned from this game buys no ticket (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G7); the page shows msg.
        if (Platform.GameHost.Realtime.GameGate.RefusalOf(http.RequestServices, session.PlayerId, LoDeSieuTocOptions.GameId) is { } banned)
        {
            return OrderRefused(StatusCodes.Status403Forbidden, banned);
        }

        if (await ReadOrderAsync(http.Request, cancellationToken) is not { } asked)
        {
            return OrderRefused(StatusCodes.Status400BadRequest, "Dữ liệu không hợp lệ!");
        }

        var draw = await rest.Database.BoundedAsync(
            ct => rest.Draws.ReadDrawAsync(LoDeSieuTocOptions.GameId, stream.Key, asked.Times, ct),
            cancellationToken);
        if (draw is null)
        {
            return OrderRefused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken));
        }

        var order = new LoDeTicketOrder(
            Guid.NewGuid(), LoDeSieuTocOptions.GameId, draw.Id, session.PlayerId, session.LoginId, asked.CategoryId, asked.Numbers, asked.UnitStake, asked.Total);
        if (await SellAsync((asked, ct) => rest.Database.BoundedAsync(t => rest.Draws.SellAsync(asked, t), ct), order, SaleBudget, rest.Time, rest.Logger) is not { } sale)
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
            LoDeSaleRefusal.Ticket => OrderRefused(StatusCodes.Status400BadRequest, TicketWords(sale.Ticket, sale.Count)),
            LoDeSaleRefusal.UnknownCategory => OrderRefused(StatusCodes.Status400BadRequest, NotSoldWords),
            _ => OrderRefused(StatusCodes.Status400BadRequest, await ClosedWordsAsync(rest, cancellationToken)),
        };
    });

    /// <summary>
    /// The sale of <paramref name="order"/>, asked under ITS request id until its outcome is known: a COMMIT without an answer,
    /// a database gone, a budget out — none says whether the ticket was sold, so the same order goes again (its key finds what
    /// an attempt applied) and never under a new id (CLAUDE.md rule 10). Once <paramref name="budget"/> is out, ONE last attempt
    /// is made on its own — bounded by the database door alone — and says what the earlier ones did. Not the client's to
    /// cancel: a sale begun is seen to its end, the page there or not. Null — "not known", never "not sold" — when that last
    /// attempt cannot tell either, or when an attempt fails in a way the ledger's contract names no outcome for (any fault but
    /// the named ones, CLAUDE.md §3.3): answered "try again", the player would buy a second ticket while the first may stand
    /// (review of step 3, LOW 1). <paramref name="sell"/> is one sale of the order it is handed; every attempt is handed this one.
    /// </summary>
    internal static async Task<LoDeSale?> SellAsync(
        Func<LoDeTicketOrder, CancellationToken, Task<LoDeSale>> sell, LoDeTicketOrder order, TimeSpan budget, TimeProvider time, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sell);
        ArgumentNullException.ThrowIfNull(order);
        using var left = new CancellationTokenSource(budget, time);
        while (true)
        {
            // The budget's token, while it lasts; the last attempt's own, after (review of step 3, LOW 4: on the spent token it
            // never reached the database).
            var last = left.IsCancellationRequested;
            try
            {
                return await sell(order, last ? CancellationToken.None : left.Token);
            }
            catch (Exception ex) when (ex is LedgerOutcomeUnknownException or LedgerUnavailableException || DatabaseWork.IsTransient(ex))
            {
                if (last)
                {
                    Log.SaleUnknown(logger, order.RequestId, order.PlayerId, order.DrawId, DatabaseWork.Describe(ex));
                    return null;
                }

                Log.SaleAskedAgain(logger, order.RequestId, DatabaseWork.Describe(ex));
            }
            catch (Exception ex)
            {
                Log.SaleFaulted(logger, ex, order.RequestId, order.PlayerId, order.DrawId);
                return null;
            }

            try
            {
                await Task.Delay(SaleRetryPause, time, left.Token);
            }
            catch (OperationCanceledException)
            {
                // The budget ran out in the pause: the last attempt follows.
            }
        }
    }

    /// <summary>
    /// SCA:90-116 (the whole body): <c>?&amp;limit=3&amp;page=N</c> pages the stream's revealed draws, newest first, under
    /// <c>{rows, attrs: {total, per_page}}</c> (LDSTResultHistoryPopup.ts:94-106); <c>?type=yyyyMMdd-NNNN</c> is one draw
    /// (SBR:109-116 reads <c>rows[0]</c>). Each row has its prizes 2–7 joined with " - ", which both readers split (contract §2.7).
    /// </summary>
    private static Task ResultsAsync(HttpContext http, Rest rest, string gid) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(gid) is not { } stream)
        {
            return NoSuchStream;
        }

        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is null)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        var key = http.Request.Query["type"].ToString();
        if (key.Length > 0)
        {
            var one = DrawStreamSchedule.TryParseKey(key, out _, out _)
                ? await rest.Database.BoundedAsync(ct => rest.History.ReadRevealedAsync(LoDeSieuTocOptions.GameId, stream.Key, key, ct), cancellationToken)
                : null;
            return LoDeAnswer.Ok(new ResultPage(one is null ? [] : [ResultRowOf(one)], new ResultAttrs(one is null ? 0 : 1, 1)));
        }

        var limit = Parameter(http.Request, "limit", 3, 1, PageLimit);
        var page = Parameter(http.Request, "page", 1, 1, MaxPage);
        var draws = await rest.Database.BoundedAsync(
            ct => rest.History.ReadRevealedAsync(LoDeSieuTocOptions.GameId, stream.Key, (page - 1) * limit, limit, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new ResultPage([.. draws.Draws.Select(ResultRowOf)], new ResultAttrs(draws.Total, limit)));
    });

    /// <summary>
    /// SCA:137-150 (the whole body), SBH:161-177, SBR:77-103: the player's tickets of the stream, newest first, under
    /// <c>{rows, attrs: {last_page}}</c> (<see cref="HistoryRowOf"/>).
    /// </summary>
    private static Task HistoryAsync(HttpContext http, Rest rest, string gid) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(gid) is not { } stream)
        {
            return NoSuchStream;
        }

        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is not { } session)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        var size = Parameter(http.Request, "size", 5, 1, PageLimit);
        var page = Parameter(http.Request, "page", 1, 1, MaxPage);
        var tickets = await rest.Database.BoundedAsync(
            ct => rest.History.ReadPlayerTicketsAsync(LoDeSieuTocOptions.GameId, stream.Key, session.PlayerId, (page - 1) * size, size, ct),
            cancellationToken);
        return LoDeAnswer.Ok(new HistoryPage(
            [.. tickets.Lines.Select(HistoryRowOf)],
            new HistoryAttrs(Math.Max(1, (tickets.Total + size - 1) / size))));
    });

    /// <summary>
    /// SCA:171-183 (rows): the statistics of the stream's <c>limit</c> newest revealed draws (<see cref="LoDeSieuTocAnalytics"/>).
    /// </summary>
    private static Task AnalyticsAsync(HttpContext http, Rest rest, string gid) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        if (rest.StreamOf(gid) is not { } stream)
        {
            return NoSuchStream;
        }

        if (await LoDeAnswers.AuthenticateAsync(http, rest.Identity, rest.Database, cancellationToken) is null)
        {
            return LoDeAnswer.Refused(StatusCodes.Status401Unauthorized, LoDeAnswers.TokenRefused);
        }

        var counted = Parameter(http.Request, "limit", 100, 1, MostCounted);
        var draws = await rest.Database.BoundedAsync(
            ct => rest.History.ReadRevealedSheetsAsync(LoDeSieuTocOptions.GameId, stream.Key, counted * 2, ct),
            cancellationToken);
        var sheets = draws.Select(draw => draw.Sheet ?? throw new InvalidOperationException($"Lô Đề draw {draw.Id} is drawn without a sheet.")).ToList();
        var statistics = LoDeSieuTocAnalytics.Count(sheets, counted, ListedNumbers);
        return LoDeAnswer.Ok(new Rows<AnalyticsRows>(new AnalyticsRows(
            [.. statistics.LongestOut.Select(item => new LongTimeItem(item.Number, item.DrawsSince))],
            [.. statistics.Most.Select(item => new FrequencyItem(item.Number, item.Appearances, item.Change))],
            [.. statistics.Least.Select(item => new FrequencyItem(item.Number, item.Appearances, item.Change))])));
    });

    /// <summary>
    /// SCA:184-193 (the whole body), LDSTRankingPanel.ts:53-55: today's ten best net winners of the game — real players
    /// (<see cref="LoDeHistoryStore.ReadWinnersAsync"/>), today the business day of now (Asia/Ho_Chi_Minh) — and, with the
    /// virtual top on (<see cref="LoDeSieuTocBotOptions.VirtualTopEnabled"/>), ranked by amount among its racers
    /// (<see cref="LoDeVirtualTop"/>), each real winner with its own amount. No token.
    /// </summary>
    private static Task WinnersAsync(HttpContext http, Rest rest) => LoDeAnswers.RespondAsync(http, rest.Logger, async cancellationToken =>
    {
        var now = rest.Time.GetUtcNow();
        var day = rest.Calendar.BusinessDayOf(now);
        IEnumerable<LoDeWinner> winners = await rest.Database.BoundedAsync(
            ct => rest.History.ReadWinnersAsync(LoDeSieuTocOptions.GameId, day, RankedPlayers, ct),
            cancellationToken);
        if (rest.Top is { Shows: true } top)
        {
            winners = winners.Concat(await top.StandingsAsync(now, cancellationToken))
                .OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId).Take(RankedPlayers);
        }

        return LoDeAnswer.Ok(new Rows<IReadOnlyList<WinnerRow>>([.. winners.Select(winner => new WinnerRow(winner.DisplayName, winner.Net))]));
    });

    // ---------------------------------------------------------------------------------------------------------------------
    // Reading an order, and the words of a refusal
    // ---------------------------------------------------------------------------------------------------------------------

    private const string NoSuchDrawWords = "Kỳ quay không hợp lệ, vui lòng thử lại!";

    private const string NotSoldWords = "Loại cược không hợp lệ!";

    private static LoDeAnswer NoSuchStream => LoDeAnswer.Refused(StatusCodes.Status404NotFound, NoSuchDrawWords);

    private static LoDeAnswer OrderRefused(int status, string message) => new(status, new OrderReply(false, message));

    /// <summary>A draw that takes no ticket: the game paused by its switch, or a draw past its close (or none of that key).</summary>
    private static async Task<string> ClosedWordsAsync(Rest rest, CancellationToken cancellationToken)
    {
        var state = await rest.Database.BoundedAsync(ct => rest.Switches.ReadAsync(LoDeSieuTocOptions.GameId, ct), cancellationToken);
        return state is { Open: true } ? "Kỳ quay đã đóng, vui lòng đặt kỳ tiếp theo!" : "Trò chơi đang bảo trì";
    }

    /// <summary>The client's own words for a ticket it would refuse itself (LDSTNumberEditBox.ts:114, 116; SC:158, 805, 822).</summary>
    internal static string TicketWords(TicketRefusal? refusal, int count) => refusal switch
    {
        TicketRefusal.NoNumbers => "Vui lòng chọn số!",
        TicketRefusal.WrongCount => $"Bạn cần chọn {count.ToString(CultureInfo.InvariantCulture)} số!",
        TicketRefusal.TooManyNumbers => $"Bạn chỉ được chọn tối đa {count.ToString(CultureInfo.InvariantCulture)} số!",
        TicketRefusal.UnitBelowMinimum => "Tiền cược tối thiểu cho 1 con là 1,000",
        TicketRefusal.TotalAboveMaximum => "Tổng cược tối đa là 900,000,000",
        TicketRefusal.TotalMismatch => "Tổng tiền cược không khớp, vui lòng đặt lại!",
        TicketRefusal.NotOffered or TicketRefusal.ReturnOutOfRange => NotSoldWords,
        _ => "Số đã chọn không hợp lệ!",
    };

    /// <summary>
    /// The order as SC:158-164 writes it, read strictly: <c>amount</c> and <c>amount_one</c> whole coins (strings of digits, as
    /// the client sends them, or whole numbers), <c>category_id</c> a whole number, <c>numbers</c> strings, <c>times</c> a draw's
    /// key. Null for anything else — nothing is guessed. A body longer than <see cref="OrderBodyLimit"/> is not the client's.
    /// </summary>
    internal static async Task<AskedOrder?> ReadOrderAsync(HttpRequest request, CancellationToken cancellationToken)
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
            || body["category_id"] is not JsonValue category || !category.TryGetValue<int>(out var categoryId) || categoryId is < 1 or > short.MaxValue
            || body["times"] is not JsonValue times || !times.TryGetValue<string>(out var key) || !DrawStreamSchedule.TryParseKey(key, out _, out _)
            || body["numbers"] is not JsonArray numbers || numbers.Count > 64)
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

        return new AskedOrder(total, unit, (short)categoryId, picked, key);
    }

    /// <summary>Whole coins: a string of at most 15 digits or a whole number, in [0, 2^53 − 1]; null for anything else.</summary>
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

        return value.TryGetValue<long>(out var whole) && whole is >= 0 and <= MoneyLimits.MaxAbsoluteAmount ? whole : null;
    }

    /// <summary>A whole-number query parameter within [<paramref name="min"/>, <paramref name="max"/>]; <paramref name="fallback"/> when absent or not a number.</summary>
    private static int Parameter(HttpRequest request, string name, int fallback, int min, int max) =>
        int.TryParse(request.Query[name].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, min, max)
            : fallback;

    /// <summary>Whole seconds from <paramref name="now"/> to <paramref name="at"/>, rounded up; 0 once it has come.</summary>
    private static int SecondsUntil(DateTimeOffset at, DateTimeOffset now)
    {
        var ticks = (at - now).Ticks;
        return ticks <= 0 ? 0 : (int)((ticks + TimeSpan.TicksPerSecond - 1) / TimeSpan.TicksPerSecond);
    }

    // ---------------------------------------------------------------------------------------------------------------------
    // Rows
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>A draw's <c>times</c>: its key without the dash (SC:752 compares <c>current.replace("-", "")</c> with it).</summary>
    private static string TimesOf(string drawKey) => drawKey.Replace("-", string.Empty, StringComparison.Ordinal);

    private static PrizeSheet SheetOf(LoDeDrawRecord draw) =>
        draw.Sheet ?? throw new InvalidOperationException($"Lô Đề draw {draw.Id} is drawn without a sheet.");

    /// <summary>A sheet as the machine and the result table read it: prizes 2–7 as arrays, indexed number by number (SLR:190-218, SRH:113-131).</summary>
    private static LiveSheet LiveSheetOf(LoDeDrawRecord draw)
    {
        var sheet = SheetOf(draw);
        return new LiveSheet(
            TimesOf(draw.DrawKey),
            sheet.Special,
            sheet.NumbersOf(Prize.First)[0],
            sheet.NumbersOf(Prize.Second),
            sheet.NumbersOf(Prize.Third),
            sheet.NumbersOf(Prize.Fourth),
            sheet.NumbersOf(Prize.Fifth),
            sheet.NumbersOf(Prize.Sixth),
            sheet.NumbersOf(Prize.Seventh));
    }

    /// <summary>A sheet as the results popup and the ticket's detail read it: prizes 2–7 joined with " - " (SRH:140-181, SBH:261-310).</summary>
    private static ResultRow ResultRowOf(LoDeDrawRecord draw)
    {
        var sheet = SheetOf(draw);
        return new ResultRow(
            TimesOf(draw.DrawKey),
            sheet.Special,
            sheet.NumbersOf(Prize.First)[0],
            Joined(sheet, Prize.Second),
            Joined(sheet, Prize.Third),
            Joined(sheet, Prize.Fourth),
            Joined(sheet, Prize.Fifth),
            Joined(sheet, Prize.Sixth),
            Joined(sheet, Prize.Seventh));
    }

    private static string Joined(PrizeSheet sheet, Prize prize) => string.Join(" - ", sheet.NumbersOf(prize));

    /// <summary>
    /// One ticket as SBR:77-103 reads it. <c>status</c> (SBR:100): 1 "Thắng" when the settled ticket got back more than it cost,
    /// 2 "Thua" otherwise, 3 "Huỷ vé" when its draw was voided, 0 "Đang chờ" until its draw is settled — the detail button is on
    /// for 1 and 2 only. <c>amount_win</c> is what the ticket made: got back less cost (the row prints "+" before it for a win,
    /// and the bare number, negative, for a loss). <c>numbers_win</c> are its numbers that came out and <c>resultWin</c> the
    /// prizes they came out in, each the full numbers joined with "," (LDSTResultNumber.ts:39-44): both from the family's own
    /// settlement of the stored sheet, told only once the draw is settled. Never null: the detail reads them unchecked (SBH:254-319).
    /// </summary>
    internal static HistoryRow HistoryRowOf(LoDeTicketLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var ticket = line.Ticket;
        var draw = line.Draw;
        IReadOnlyList<string> numbersOut = [];
        var won = WonPrizes.None;
        int status;
        long made = 0;
        switch (draw.Status)
        {
            case LoDeDrawStatus.Settled:
                var result = Settlement.SettleOne(SheetOf(draw), ticket.ToTicket());
                var returned = ticket.Returned ?? throw new InvalidOperationException($"Lô Đề ticket {ticket.Id} of a settled draw has no result.");
                made = returned - ticket.Cost;
                status = made > 0 ? 1 : 2;
                numbersOut = result.NumbersOut;
                won = WonPrizes.Of(result.Matched);
                break;

            case LoDeDrawStatus.Voided:
                status = 3;
                break;

            default:
                status = 0;
                break;
        }

        return new HistoryRow(
            TimesOf(draw.DrawKey),
            ticket.Numbers,
            numbersOut,
            ticket.CategoryId,
            new CategoryName(line.CategoryName),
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
        IGameSwitches Switches,
        DatabaseWork Database,
        BusinessCalendar Calendar,
        TimeProvider Time,
        LoDeSieuTocOptions Options,
        ILogger Logger,
        LoDeVirtualTop? Top)
    {
        /// <summary>The stream a path's <c>{gid}</c> names; null for none.</summary>
        public LoDeSieuTocStream? StreamOf(string gid) =>
            int.TryParse(gid, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? Options.StreamOf(id) : null;
    }

    /// <summary>An order as the client wrote it, read but not yet decided.</summary>
    internal sealed record AskedOrder(long Total, long UnitStake, short CategoryId, IReadOnlyList<string> Numbers, string Times);

    // ---------------------------------------------------------------------------------------------------------------------
    // The answers' shapes: every name as the client reads it, written out (CLAUDE.md §2).
    // ---------------------------------------------------------------------------------------------------------------------

    /// <summary>The configuration's three keys (LDSTConfig.ts:36-41).</summary>
    private sealed record RemoteConfig(
        [property: JsonPropertyName("sport_domain")] string SportDomain,
        [property: JsonPropertyName("ws_sport_domain")] string WsSportDomain,
        [property: JsonPropertyName("api_domain")] string ApiDomain);

    /// <summary>Most calls answer <c>{rows: …}</c>; the client takes <c>rows</c> out itself where SCA says so.</summary>
    private sealed record Rows<T>([property: JsonPropertyName("rows")] T Value);

    private sealed record UserRow(
        [property: JsonPropertyName("balance")] long Balance,
        [property: JsonPropertyName("displayName")] string DisplayName);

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

    private sealed record StreamRow(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("name")] string Name);

    internal sealed record TimeLeft(
        [property: JsonPropertyName("status")] int Status,
        [property: JsonPropertyName("timeleft")] int TimeLeftSeconds,
        [property: JsonPropertyName("current")] string Current,
        [property: JsonPropertyName("next")] string Next,
        [property: JsonPropertyName("last")] IReadOnlyList<string> Last,
        [property: JsonPropertyName("result")] IReadOnlyList<LiveSheet> Result);

    internal sealed record LiveSheet(
        [property: JsonPropertyName("times")] string Times,
        [property: JsonPropertyName("special")] string Special,
        [property: JsonPropertyName("prize1")] string Prize1,
        [property: JsonPropertyName("prize2")] IReadOnlyList<string> Prize2,
        [property: JsonPropertyName("prize3")] IReadOnlyList<string> Prize3,
        [property: JsonPropertyName("prize4")] IReadOnlyList<string> Prize4,
        [property: JsonPropertyName("prize5")] IReadOnlyList<string> Prize5,
        [property: JsonPropertyName("prize6")] IReadOnlyList<string> Prize6,
        [property: JsonPropertyName("prize7")] IReadOnlyList<string> Prize7);

    /// <summary>SC:183 reads <c>success</c> and <c>msg</c>; the POST's error path reads <c>msg</c> (LDSTGameHTTPManager.ts:194).</summary>
    private sealed record OrderReply(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("msg")] string Msg);

    private sealed record ResultPage(
        [property: JsonPropertyName("rows")] IReadOnlyList<ResultRow> Rows,
        [property: JsonPropertyName("attrs")] ResultAttrs Attrs);

    private sealed record ResultAttrs(
        [property: JsonPropertyName("total")] int Total,
        [property: JsonPropertyName("per_page")] int PerPage);

    private sealed record ResultRow(
        [property: JsonPropertyName("times")] string Times,
        [property: JsonPropertyName("special")] string Special,
        [property: JsonPropertyName("prize1")] string Prize1,
        [property: JsonPropertyName("prize2")] string Prize2,
        [property: JsonPropertyName("prize3")] string Prize3,
        [property: JsonPropertyName("prize4")] string Prize4,
        [property: JsonPropertyName("prize5")] string Prize5,
        [property: JsonPropertyName("prize6")] string Prize6,
        [property: JsonPropertyName("prize7")] string Prize7);

    private sealed record HistoryPage(
        [property: JsonPropertyName("rows")] IReadOnlyList<HistoryRow> Rows,
        [property: JsonPropertyName("attrs")] HistoryAttrs Attrs);

    private sealed record HistoryAttrs([property: JsonPropertyName("last_page")] int LastPage);

    internal sealed record HistoryRow(
        [property: JsonPropertyName("times")] string Times,
        [property: JsonPropertyName("numbers")] IReadOnlyList<string> Numbers,
        [property: JsonPropertyName("numbers_win")] IReadOnlyList<string> NumbersWin,
        [property: JsonPropertyName("category_id")] short CategoryId,
        [property: JsonPropertyName("category")] CategoryName Category,
        [property: JsonPropertyName("amount")] long Amount,
        [property: JsonPropertyName("amount_one")] long AmountOne,
        [property: JsonPropertyName("amount_win")] long AmountWin,
        [property: JsonPropertyName("resultWin")] WonPrizes ResultWin,
        [property: JsonPropertyName("status")] int Status);

    internal sealed record CategoryName([property: JsonPropertyName("name")] string Name);

    /// <summary>The prizes a ticket's numbers came out in, each its full numbers joined with "," (SBH:267-319); "" for none. No eighth prize: the North's sheet.</summary>
    internal sealed record WonPrizes(
        [property: JsonPropertyName("SPECIAL")] string Special,
        [property: JsonPropertyName("PRIZE1")] string Prize1,
        [property: JsonPropertyName("PRIZE2")] string Prize2,
        [property: JsonPropertyName("PRIZE3")] string Prize3,
        [property: JsonPropertyName("PRIZE4")] string Prize4,
        [property: JsonPropertyName("PRIZE5")] string Prize5,
        [property: JsonPropertyName("PRIZE6")] string Prize6,
        [property: JsonPropertyName("PRIZE7")] string Prize7)
    {
        public static WonPrizes None { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);

        public static WonPrizes Of(IReadOnlyList<SheetPosition> matched)
        {
            string Of(Prize prize) => string.Join(",", matched.Where(position => position.Prize == prize).Select(position => position.Number));
            return new WonPrizes(
                Of(Prize.Special), Of(Prize.First), Of(Prize.Second), Of(Prize.Third), Of(Prize.Fourth), Of(Prize.Fifth), Of(Prize.Sixth), Of(Prize.Seventh));
        }
    }

    private sealed record AnalyticsRows(
        [property: JsonPropertyName("longtimes")] IReadOnlyList<LongTimeItem> LongTimes,
        [property: JsonPropertyName("inc")] IReadOnlyList<FrequencyItem> Inc,
        [property: JsonPropertyName("aba")] IReadOnlyList<FrequencyItem> Aba);

    /// <summary>LDSTAnalyticsItem.ts:43-44: without <c>existed</c> the item shows <c>longtimes</c>.</summary>
    private sealed record LongTimeItem(
        [property: JsonPropertyName("number")] string Number,
        [property: JsonPropertyName("longtimes")] int LongTimes);

    private sealed record FrequencyItem(
        [property: JsonPropertyName("number")] string Number,
        [property: JsonPropertyName("existed")] int Existed,
        [property: JsonPropertyName("change")] int Change);

    private sealed record WinnerRow(
        [property: JsonPropertyName("displayName")] string DisplayName,
        [property: JsonPropertyName("amount")] long Amount);

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Lô Đề Nhanh: the sale of request {RequestId} is asked again under the same id: {Reason}")]
        public static partial void SaleAskedAgain(ILogger logger, Guid requestId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề Nhanh: the sale of request {RequestId} (player {PlayerId}, draw {DrawId}) is still unknown after its budget: {Reason}; the ticket exists in game.lode_ticket with that request id or nothing was sold")]
        public static partial void SaleUnknown(ILogger logger, Guid requestId, long playerId, long drawId, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Lô Đề Nhanh: the sale of request {RequestId} (player {PlayerId}, draw {DrawId}) failed in a way that tells nothing of its outcome; answered as not known: the ticket exists in game.lode_ticket with that request id or nothing was sold")]
        public static partial void SaleFaulted(ILogger logger, Exception exception, Guid requestId, long playerId, long drawId);
    }
}

/// <summary>
/// Writes a rate kept in ten-thousandths as the decimal number it is — 980000 is 98, 29000 is 2.9 — computed in whole numbers,
/// never through a double (CLAUDE.md rule 8: rates are whole ten-thousandths; the client prints "1 ăn " + rate, LDSTModePicker.ts:124).
/// </summary>
internal sealed class LoDeRateConverter : JsonConverter<long>
{
    public override long Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("A rate is only ever written.");

    public override void Write(Utf8JsonWriter writer, long value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteRawValue(TextOf(value), skipInputValidation: true);
    }

    internal static string TextOf(long rateBp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rateBp);
        var whole = (rateBp / Price.RateScale).ToString(CultureInfo.InvariantCulture);
        var part = rateBp % Price.RateScale;
        return part == 0 ? whole : whole + "." + part.ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');
    }
}
