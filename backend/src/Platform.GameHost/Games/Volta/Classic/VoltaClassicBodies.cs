using System.Globalization;
using System.Text.Json.Nodes;
using Games.Volta;
using Games.Volta.Classic;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>Where the 313 page is pointed (absolute, built from the request's host like every game host REST: LoDeClassicRest.cs:96).</summary>
/// <param name="Expose">The page's REST base (<c>domains.expose</c> and <c>domains.betting</c>): <c>https://host/volta</c>.</param>
/// <param name="Socket">The match socket (<c>domains.socket</c>, no query: the page adds <c>?token=</c>): <c>wss://host/ws/volta</c>.</param>
/// <param name="Player">The player page base (<c>domains.urlVideoJS</c>): <c>https://host/volta/player</c>, which sends the iframe on to the provider's.</param>
internal sealed record VoltaClassicUrls(string Expose, string Socket, string Player)
{
    /// <summary>The URLs on <paramref name="host"/> (the request's own, as <c>Host</c> names it).</summary>
    public static VoltaClassicUrls On(string host) =>
        new($"https://{host}{VoltaClassicPaths.Rest}", $"wss://{host}{VoltaClassicPaths.Socket}", $"https://{host}{VoltaClassicPaths.Player}");
}

/// <summary>The 313 shell's paths on the game host (Caddy: <c>/volta/*</c> to the game host; <c>/ws/*</c> already is).</summary>
internal static class VoltaClassicPaths
{
    public const string Rest = "/volta";

    public const string Socket = "/ws/volta";

    public const string Player = "/volta/player";
}

/// <summary>
/// A bet of the 313 page as its ticket names it: our round and the desk's request id (<c>"&lt;round&gt;-&lt;request&gt;"</c>). The page keeps the
/// ticket and, when its bet's fate was not known, asks for it again by it (<c>/bet/getStatusByTicketId</c>, r005/VoltaSuccessPopup.ts:283-305).
/// </summary>
internal static class VoltaClassicTickets
{
    public static string Of(long roundId, Guid requestId) => roundId.ToString(CultureInfo.InvariantCulture) + "-" + requestId.ToString("N");

    public static bool TryRead(string? ticket, out long roundId, out Guid requestId)
    {
        roundId = 0;
        requestId = Guid.Empty;
        var dash = ticket?.IndexOf('-', StringComparison.Ordinal) ?? -1;
        return dash > 0
            && long.TryParse(ticket.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out roundId) && roundId > 0
            && Guid.TryParseExact(ticket.AsSpan(dash + 1), "N", out requestId);
    }
}

/// <summary>
/// The bodies of the 313 page's REST calls (docs/HOP-DONG-VOLTA.md §3), each with exactly the fields the page reads. Four of them — the
/// statistics, a match's statistics, the player's stakes, the results — the page parses TWICE (r006/VoltaHttp.ts:460-468): their body is a
/// JSON string holding the JSON (<see cref="Twice"/>). Every body is answered 200: anything else re-logs the page in 10 s later
/// (r004/VoltaHttpManager.ts:582-606). Pure.
/// </summary>
internal static class VoltaClassicBodies
{
    /// <summary>The longest history the page asks for (<c>size=20</c>, r006/VoltaHttp.ts:386).</summary>
    public const int MostHistory = 50;

    /// <summary>The bets the page's history popup lists (<c>size=50</c>, r006/VoltaHttp.ts:263).</summary>
    public const int MostTickets = 50;

    /// <summary>
    /// The page's setting (r004/VoltaHttpManager.ts:68-108): its domains, and its balance asked every <see cref="BalanceEvery"/> seconds
    /// (<c>/user/getBalanceUser</c>, r005/VoltaMenuPopup.ts:62-84). The lobby's cmd 310 does not reach the page's label: the lobby gives
    /// its <c>update-money</c> the whole frame (lobby r000/GamePlayManager.ts:720-721), and the page reads a number from it
    /// (r005/VoltaMenuPopup.ts:93-95) — on the real client the label stood still after a bet (e2e/volta-flow.mjs, 2026-11-18). A cmd 310
    /// still sets the page's count back to its start (refreshInfo(true)): the page asks at its next second, so a change shows at once.
    /// </summary>
    /// <summary>How often the page asks its balance, in seconds (the page's own default: r004/VoltaHttpManager.ts <c>_timeRefreshBalance</c>).</summary>
    public const int BalanceEvery = 5;

    public static JsonObject Setting(VoltaClassicUrls urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        return new JsonObject
        {
            ["domains"] = new JsonObject
            {
                ["expose"] = urls.Expose,
                ["betting"] = urls.Expose,
                ["socket"] = urls.Socket,
                ["urlVideoJS"] = urls.Player,
                ["urlVirtualVideoJS"] = urls.Player,
                ["oAuth"] = "",
            },
            ["updateBalance"] = new JsonObject { ["timeRefeshBalance"] = BalanceEvery, ["refeshWithAPI"] = true },
        };
    }

    /// <summary>
    /// The setting answer of a game in maintenance — the one error the page reads (r004/VoltaHttpManager.ts:87-94): sent with a non-2xx status,
    /// it shows "Hệ thống đang bảo trì" and goes back to the lobby.
    /// </summary>
    public static JsonObject Maintenance() => new() { ["errorCode"] = 418 };

    /// <summary>The page's sbConfig (r005/VoltaLogin.ts:83-91): its logo maps, which the page never uses (r003/VoltaLogoHelper.ts:37-39).</summary>
    public static JsonObject SbConfig() => new() { ["team"] = new JsonObject(), ["league"] = new JsonObject(), ["volta"] = new JsonObject() };

    /// <summary>
    /// The player as <c>/user/getUserByToken</c> and <c>/user/getBalanceUser</c> tell it (r004/VoltaHttpManager.ts:171-185): the balance in
    /// whole coins (the page strips every '.', then divides by 1 000 for its x1k display); <c>cust_login</c> the name the chat marks as one's
    /// own (r002/VoltaChatItemView.ts:68).
    /// </summary>
    public static JsonObject User(long playerId, string displayName, long balance) => new()
    {
        ["uid"] = playerId.ToString(CultureInfo.InvariantCulture),
        ["displayName"] = displayName,
        ["cust_login"] = displayName,
        ["cust_id"] = playerId.ToString(CultureInfo.InvariantCulture),
        ["balance"] = balance,
        ["currency"] = "VND",
        ["status"] = "Active",
    };

    /// <summary>
    /// The results strip (<c>/volta/statistics</c>, r006/VoltaHttp.ts:84-138): <c>[list, homeCount, awayCount, homePercent, awayPercent]</c>, the
    /// list <c>"H"</c>/<c>"A"</c> OLDEST first (the page reverses it and keeps 50, r006/VoltaPopup.ts:477-543). Parsed twice.
    /// </summary>
    public static string Statistics(IReadOnlyList<VoltaResult> newestFirst)
    {
        var (list, home, away) = Strip(newestFirst);
        return Twice(new JsonArray(list, home, away, Percent(home, list.Count), Percent(away, list.Count)));
    }

    /// <summary>
    /// The results strip's list — <c>"H"</c>/<c>"A"</c>, the newest <see cref="MostHistory"/> OLDEST first — and how many of them Home and Away
    /// won (both versions' statistics).
    /// </summary>
    internal static (JsonArray List, int Home, int Away) Strip(IReadOnlyList<VoltaResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var list = new JsonArray();
        for (var i = Math.Min(newestFirst.Count, MostHistory) - 1; i >= 0; i--)
        {
            list.Add(newestFirst[i].Winner == VoltaGate.Home ? "H" : "A");
        }

        var home = list.Count(letter => (string)letter! == "H");
        return (list, home, list.Count - home);
    }

    /// <summary>
    /// A match's statistics (<c>/volta/statistics/2008/&lt;match&gt;</c>, r006/VoltaHttp.ts:139-214): <c>h</c> the provider's MD5, shown before
    /// the result; <c>r</c> the code it is the MD5 of, shown with the result — so given only once the match has its result; <c>m</c> the two
    /// teams' last ten results (<c>"W"</c> a win), <c>m[6]</c>/<c>m[7]</c> their names; <c>"1"</c>/<c>"2"</c> their logos. Parsed twice.
    /// </summary>
    public static string MatchStatistics(VoltaMatchRow? match, bool decided, IReadOnlyList<VoltaResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (match is null)
        {
            return Twice(new JsonObject());
        }

        var home = FormOf(match.Home, newestFirst);
        var away = FormOf(match.Away, newestFirst);
        return Twice(new JsonObject
        {
            ["h"] = match.Hash ?? "",
            ["r"] = decided ? match.ResultCode ?? "" : "",
            ["m"] = new JsonObject
            {
                ["0"] = home,
                ["1"] = away,
                ["2"] = Percent(Wins(home), home.Count),
                ["3"] = Percent(Wins(away), away.Count),
                ["4"] = Wins(home),
                ["5"] = Wins(away),
                ["6"] = match.Home,
                ["7"] = match.Away,
            },
            ["1"] = match.HomeLogo ?? "",
            ["2"] = match.AwayLogo ?? "",
        });
    }

    /// <summary>
    /// What the player holds on a match (<c>/volta/statistics/player?eventId=</c>, r006/VoltaHttp.ts:289-331): <c>[1]</c> the match, <c>[3]</c>
    /// Home, <c>[4]</c> Away, in coins. Parsed twice.
    /// </summary>
    public static string PlayerStatistics(long eventId, IReadOnlyDictionary<short, long>? stakes) =>
        Twice(new JsonArray(
            null, eventId, null,
            stakes?.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Home)) ?? 0, stakes?.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Away)) ?? 0));

    /// <summary>
    /// The decided matches (<c>/volta/history</c>, r006/VoltaHttp.ts:369-399, 471-489), newest first, in <c>"1"</c>: each <c>[0]</c> its start,
    /// <c>[2]</c>/<c>[3]</c> its teams, <c>[11]</c> the WINNER'S NAME (the page ticks the team whose name it is), <c>[13]</c> <c>{h, r}</c>,
    /// <c>[14]</c>/<c>[15]</c> its logos. Parsed twice.
    /// </summary>
    public static string History(IReadOnlyList<(VoltaResult Result, VoltaMatchRow? Match)> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var rows = new JsonArray();
        foreach (var (result, match) in newestFirst.Take(MostHistory))
        {
            rows.Add(HistoryRow(result, match));
        }

        return Twice(new JsonObject { ["1"] = rows });
    }

    /// <summary>A decided match's 16-cell row of the matches' history (<see cref="History"/>; both versions'): <c>[1]</c> left null.</summary>
    internal static JsonArray HistoryRow(VoltaResult result, VoltaMatchRow? match)
    {
        ArgumentNullException.ThrowIfNull(result);
        var row = Cells(16);
        row[0] = match is null ? "" : VoltaClassicFrames.Iso(match.StartsAt);
        row[2] = result.Home;
        row[3] = result.Away;
        row[11] = result.Winner == VoltaGate.Home ? result.Home : result.Away;
        row[12] = "";
        row[13] = new JsonObject { ["h"] = match?.Hash ?? "", ["r"] = match?.ResultCode ?? "" };
        row[14] = match?.HomeLogo ?? "";
        row[15] = match?.AwayLogo ?? "";
        return row;
    }

    /// <summary>
    /// The player's bets (<c>/volta/bet/groupReporting</c>, r006/VoltaHttp.ts:252-288; r007/VoltaHistoryPopup.ts:99-171): in <c>"1"</c>, one
    /// 33-cell row a settled round of the player's — <c>[1]</c> when it was placed, Vietnam time as the page cuts it (no zone: it splits on
    /// <c>T</c> and <c>:</c>), <c>[4]</c> <c>"Home vs Away"</c> (the page splits on <c>vs</c>), <c>[5]</c> <c>"Home"</c>/<c>"Away"</c>,
    /// <c>[9]</c> the stake, <c>[12]</c> <c>"Settled"</c>, <c>[13]</c> what came back, <c>[14]</c> the score <c>"h:a"</c> (a row without one
    /// is not drawn), <c>[30]</c> the match. A refunded round is not listed (the provider's list has settled and open bets only, and the page
    /// draws no row without a score); neither is one still in play.
    /// </summary>
    public static JsonObject BetReporting(IReadOnlyList<LivePlayerRound> rounds, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        ArgumentNullException.ThrowIfNull(calendar);
        var rows = new JsonArray();
        foreach (var round in rounds)
        {
            if (round.Status != LiveBetRoundStatus.Settled || round.ResultRaw is not { } raw || VoltaResult.TryRead(raw) is not { } result
                || round.Returned is not { } returned)
            {
                continue;
            }

            var row = TicketRow(
                round, TimeZoneInfo.ConvertTime(round.FirstBetAt, calendar.TimeZone).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                result.Home + " vs " + result.Away, "Settled");
            row[13] = returned;
            row[14] = result.Score;
            rows.Add(row);
            if (rows.Count == MostTickets)
            {
                break;
            }
        }

        return new JsonObject { ["1"] = rows };
    }

    /// <summary>
    /// A round's 33-cell row of the player's bets (<see cref="BetReporting"/>; both versions'): <c>[0]</c> the round, <c>[1]</c>
    /// <paramref name="placedAt"/>, <c>[4]</c> <paramref name="teams"/>, <c>[5]</c> the side the player is on, <c>[8]</c> the odds, <c>[9]</c>
    /// the stake, <c>[12]</c> <paramref name="status"/>, <c>[30]</c> the match; what came back and the score are the caller's.
    /// </summary>
    internal static JsonArray TicketRow(LivePlayerRound round, string placedAt, string teams, string status)
    {
        ArgumentNullException.ThrowIfNull(round);
        var gate = round.Stakes.GetValueOrDefault(VoltaGates.IdOf(VoltaGate.Home)) > 0 ? VoltaGate.Home : VoltaGate.Away;
        var row = Cells(33);
        row[0] = round.RoundId.ToString(CultureInfo.InvariantCulture);
        row[1] = placedAt;
        row[4] = teams;
        row[5] = VoltaGates.NameOf(gate);
        row[8] = VoltaClassicRules.DisplayOdds;
        row[9] = round.Stake;
        row[12] = status;
        row[30] = round.SessionId;
        return row;
    }

    /// <summary>
    /// A bet taken (r006/VoltaBetting.ts:122-136; r005/VoltaSuccessPopup.ts:222-305): its ticket, <c>"Active"</c>, and in <c>selections[0]</c>
    /// the stake and what it wins, in coins.
    /// </summary>
    public static JsonObject BetTaken(string ticketId, long stake) => new()
    {
        ["ticketId"] = ticketId,
        ["status"] = "Active",
        ["selections"] = new JsonArray(new JsonObject { ["stake"] = stake, ["winnings"] = VoltaPaytable.WinningOf(stake, VoltaClassicRules.WinBp) }),
    };

    /// <summary>
    /// A bet whose fate nobody knows yet (docs/THIET-KE-LIVE.md §5.4, the core's <c>MayBeTaken</c>): its ticket and no status — the page says
    /// it waits and asks <c>/bet/getStatusByTicketId</c> every 3 s. Never "Declined": it may be taken.
    /// </summary>
    public static JsonObject BetPending(string ticketId, long stake) => new()
    {
        ["ticketId"] = ticketId,
        ["status"] = "Pending",
        ["selections"] = new JsonArray(new JsonObject { ["stake"] = stake, ["winnings"] = VoltaPaytable.WinningOf(stake, VoltaClassicRules.WinBp) }),
    };

    /// <summary>A bet refused, nothing written (a 200 without a ticket: the page says "Đặt cược thất bại!", r006/VoltaBetting.ts:136-144).</summary>
    public static JsonObject BetRefused() => new();

    /// <summary>What <c>/bet/getStatusByTicketId</c> answers: the page strips the quotes and reads <c>Active</c> or <c>Declined</c>; anything else waits.</summary>
    public static string TicketStatus(bool? taken) => taken switch
    {
        true => "Active",
        false => "Declined",
        null => "Pending",
    };

    /// <summary>A match's clip (<c>/streaming/get-live-link/&lt;match&gt;/</c>, r006/VoltaPopup.ts:417): <c>h5Link</c>, played by the player page (type 4).</summary>
    public static JsonObject LiveLink(string? link) => new() { ["h5Link"] = link ?? "", ["type"] = 4 };

    /// <summary>The ranking popup's body (r006/VoltaPopup.ts:1074; r007/VoltaRankPopup.ts:25-35): <c>message</c> "Success", <c>data</c> <c>{name, score}</c>.</summary>
    public static JsonObject Ranking(IEnumerable<(string Name, long Score)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var data = new JsonArray();
        foreach (var (name, score) in rows)
        {
            data.Add(new JsonObject { ["name"] = name, ["score"] = score });
        }

        return new JsonObject { ["message"] = "Success", ["data"] = data };
    }

    /// <summary>A body the page parses twice: the JSON, written as a JSON string.</summary>
    public static string Twice(JsonNode body) => JsonValue.Create(body.ToJsonString())!.ToJsonString();

    /// <summary>A team's last ten results, newest first: <c>"W"</c> for a win, <c>"L"</c> for a loss (the page counts the <c>"W"</c>).</summary>
    private static JsonArray FormOf(string team, IReadOnlyList<VoltaResult> newestFirst)
    {
        var form = new JsonArray();
        foreach (var result in newestFirst)
        {
            if (result.Home == team || result.Away == team)
            {
                var won = (result.Winner == VoltaGate.Home ? result.Home : result.Away) == team;
                form.Add(won ? "W" : "L");
                if (form.Count == 10)
                {
                    break;
                }
            }
        }

        return form;
    }

    private static int Wins(JsonArray form) => form.Count(letter => (string)letter! == "W");

    /// <summary>A whole percent, half up, in integers.</summary>
    internal static int Percent(int part, int whole) => whole == 0 ? 0 : ((200 * part) + whole) / (2 * whole);

    /// <summary>A row of <paramref name="count"/> null cells.</summary>
    private static JsonArray Cells(int count)
    {
        var row = new JsonArray();
        for (var i = 0; i < count; i++)
        {
            row.Add(null);
        }

        return row;
    }
}
