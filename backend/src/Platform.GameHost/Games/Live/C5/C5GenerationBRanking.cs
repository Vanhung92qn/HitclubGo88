using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Platform.Core.Identity;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Persistence;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// The eight C5 tables' ranking on the generation-B clients (docs/cong/THIET-KE-C5-DOI-B.md §2.9, C6b). Their popup asks under the profile's
/// <c>rankingConfig.urlRanking</c> — the api's root — <c>top/&lt;page&gt;/&lt;daily|weekly&gt;/win</c> on its "Tổng thắng" tab and
/// <c>top-jp/&lt;page&gt;/&lt;daily|weekly&gt;</c> on its jackpot tab ([G] T611/PopupXepHangGame.ts:410-425, [H] :412-427), the page the
/// table's own id (<c>lctp_*</c>), the session in <c>X-TOKEN</c>. The portal's door sends these two of the api's paths here (Q4,
/// deploy/portal/Caddyfile): the tables' virtual racers live in this host, as for Sunwin's <see cref="C5Ranking"/>.
/// <list type="bullet">
/// <item>The body is the api's ranking body (SimmsJsonRest.Ranking: <c>status</c>, <c>code</c>, <c>message</c>, <c>data</c> of
/// <c>uid</c>, <c>username</c>, <c>fullname</c>, <c>game_winlost</c>), read by the popup's <c>showRank</c> (PXH:755-811); a racer's
/// <c>uid</c> is empty, so the popup never marks it the reader's own (T611/ItemPoint.ts:28).</item>
/// <item>"Tổng thắng" is Sunwin's C5 ranking over the business day or week (§8.1 câu 9, Q5): the real winners of the table's rounds settled
/// in it (<see cref="LiveBetStore.ReadTopWinnersAsync"/>) with the lane's racers — the day's as Sunwin shows them; the week's, each name's
/// days from Monday 00:00 in Vietnam (<see cref="BusinessCalendar.WeekStartOf"/>) to today summed —, merged by <see cref="C5Ranking.Merge"/>,
/// ten rows (<see cref="C5Ranking.Rows"/>).</item>
/// <item>The jackpot tab is the empty list at all eight (Q6): Sunwin keeps no C5 jackpot board.</item>
/// <item>No session: the api's answer, <c>code 401</c> in a 200 (Q4). A page this host's wire does not name, or a period the popup never
/// asks: the empty list.</item>
/// </list>
/// </summary>
internal static class C5GenerationBRanking
{
    /// <summary>The "Tổng thắng" tab's route: the api's <c>/api/history/ranking/top</c> (SimmsJsonRest.RankingWinsPath) for a C5 page.</summary>
    public const string WinsRoute = "/api/history/ranking/top/{page}/{period}/win";

    /// <summary>The jackpot tab's route: the api's <c>/api/history/ranking/top-jp</c> (SimmsJsonRest.RankingJackpotsPath) for a C5 page.</summary>
    public const string JackpotsRoute = "/api/history/ranking/top-jp/{page}/{period}";

    /// <summary>Where the gen B client puts its session (T606/GameHTTPManager.ts:49-52; SimmsJsonRest.SessionHeader).</summary>
    public const string SessionHeader = "X-TOKEN";

    private const string Daily = "daily";
    private const string Weekly = "weekly";
    private const string Ok = "OK";
    private const string Fail = "FAIL";
    private const int OkCode = 200;
    private const int SessionEndedCode = 401;

    public static async Task ServeWinsAsync(HttpContext http, string page, string period)
    {
        var services = http.RequestServices;
        if (await AskedAsync(http, page, period).ConfigureAwait(false) is not { } asked)
        {
            return;
        }

        IReadOnlyList<LiveWinner> real;
        try
        {
            real = await services.GetRequiredService<LiveBetStore>()
                .ReadTopWinnersAsync(asked.GameId, asked.From, asked.Until, C5Ranking.Rows, http.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            // Not a list made up: the popup says it cannot load, and asks again on its next click.
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        await WriteAsync(http, new TopReply(Ok, OkCode, "", [.. C5Ranking.Merge(real, RacersOf(services, asked)).Select(RowOf)])).ConfigureAwait(false);
    }

    public static async Task ServeJackpotsAsync(HttpContext http, string page, string period)
    {
        if (await AskedAsync(http, page, period).ConfigureAwait(false) is not null)
        {
            await WriteAsync(http, new TopReply(Ok, OkCode, "", [])).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The table and the bounds asked for, or null once answered: no session ⇒ the api's 401; a page or a period not served ⇒ the empty list;
    /// the session not readable now ⇒ 503.
    /// </summary>
    private static async Task<Asked?> AskedAsync(HttpContext http, string page, string period)
    {
        var services = http.RequestServices;
        http.Response.Headers.CacheControl = "no-store";
        Session? session;
        try
        {
            session = await services.GetRequiredService<IIdentityService>()
                .AuthenticateSessionAsync(http.Request.Headers[SessionHeader].ToString(), http.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (DatabaseErrors.IsTransient(ex))
        {
            http.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return null;
        }

        if (session is null)
        {
            await WriteAsync(http, new StatusReply(Fail, SessionEndedCode, IdentityMessages.SessionEnded)).ConfigureAwait(false);
            return null;
        }

        var now = services.GetRequiredService<TimeProvider>().GetUtcNow();
        var calendar = services.GetRequiredService<BusinessCalendar>();
        var today = calendar.BusinessDayOf(now);
        var first = period switch
        {
            Daily => today,
            Weekly => BusinessCalendar.WeekStartOf(today),
            _ => (DateOnly?)null,
        };
        if (GameOf(services, page) is not { } gameId || first is not { } from)
        {
            await WriteAsync(http, new TopReply(Ok, OkCode, "", [])).ConfigureAwait(false);
            return null;
        }

        var last = period == Daily ? today : from.AddDays(6);
        return new Asked(gameId, from, today, calendar.StartOf(from), calendar.StartOf(last.AddDays(1)), now);
    }

    /// <summary>
    /// The C5 table of a page id: the game this host serves at the wire id its dialect reads the page as (<see cref="IC5Dialect.WireGameIdOf"/>,
    /// the socket's own lookup), or null.
    /// </summary>
    private static short? GameOf(IServiceProvider services, string page) =>
        services.GetRequiredService<IC5Dialect>().WireGameIdOf(page) is { } wire
        && services.GetRequiredService<C5LiveGames>().ByWireGameId.TryGetValue(wire, out var game)
            ? game.GameId
            : null;

    /// <summary>
    /// The lane's racers over the days asked: the day's as Sunwin shows them; the week's, each name's days so far summed (a day gone by stands
    /// whole), a racer that cannot be shown (no name, nothing won, past what a client counts) left out before the sum.
    /// </summary>
    private static IReadOnlyList<C5Racer> RacersOf(IServiceProvider services, Asked asked)
    {
        if (asked.FirstDay == asked.Today)
        {
            return C5Ranking.RacersOf(services, asked.GameId, asked.Today, asked.Now);
        }

        var week = new Dictionary<string, long>(StringComparer.Ordinal);
        for (var day = asked.FirstDay; day <= asked.Today; day = day.AddDays(1))
        {
            foreach (var racer in C5Ranking.RacersOf(services, asked.GameId, day, asked.Now))
            {
                if (racer is { DisplayName: { } name, Amount: > 0 and <= Platform.Core.Ledger.MoneyLimits.MaxAbsoluteAmount } && !string.IsNullOrWhiteSpace(name))
                {
                    week[name] = checked(week.GetValueOrDefault(name) + racer.Amount);
                }
            }
        }

        return [.. week.Select(entry => new C5Racer(entry.Key, entry.Value))];
    }

    private static TopRow RowOf(C5Racer row) =>
        new(row.PlayerId?.ToString(CultureInfo.InvariantCulture) ?? "", row.DisplayName, row.DisplayName, row.Amount);

    private static Task WriteAsync<T>(HttpContext http, T reply)
    {
        http.Response.ContentType = "application/json; charset=utf-8";
        return http.Response.WriteAsync(JsonSerializer.Serialize(reply), http.RequestAborted);
    }

    /// <param name="FirstDay">The first business day asked: today, or the week's Monday.</param>
    /// <param name="From">The start of <paramref name="FirstDay"/>.</param>
    /// <param name="Until">The start of the day after the last one asked: tomorrow, or the next Monday.</param>
    private sealed record Asked(short GameId, DateOnly FirstDay, DateOnly Today, DateTimeOffset From, DateTimeOffset Until, DateTimeOffset Now);

    /// <summary>The api's answer without data (SimmsJsonRest StatusReply): a session that ended.</summary>
    private sealed record StatusReply(
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("message")] string Message);

    /// <summary>The api's ranking answer (SimmsJsonRest TopReply).</summary>
    private sealed record TopReply(
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("code")] int Code,
        [property: JsonPropertyName("message")] string Message,
        [property: JsonPropertyName("data")] IReadOnlyList<TopRow> Data);

    /// <summary>The api's ranking row (SimmsJsonRest TopRow): the display name twice, never the login name.</summary>
    private sealed record TopRow(
        [property: JsonPropertyName("uid")] string Uid,
        [property: JsonPropertyName("username")] string Username,
        [property: JsonPropertyName("fullname")] string Fullname,
        [property: JsonPropertyName("game_winlost")] long GameWinlost);
}
