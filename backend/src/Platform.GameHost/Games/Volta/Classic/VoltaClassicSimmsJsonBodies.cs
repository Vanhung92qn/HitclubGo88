using System.Globalization;
using System.Text.Json.Nodes;
using Games.Volta;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Games.Volta.Classic;

/// <summary>
/// A page of a list the generation-B page asks: <c>index</c> the page, from 0, and <c>size</c> its rows (the bets: T759/VoLSCView.ts:145, 5 a
/// page; the matches: T763/VoPopupHistoryMatches.ts:15, 8 a page). A value missing or not a whole number reads as the first page of the whole
/// list: the page always sends both.
/// </summary>
internal readonly record struct VoltaClassicPage(int Index, int Size)
{
    /// <summary>The page <paramref name="query"/> asks, its size at most <paramref name="most"/>.</summary>
    public static VoltaClassicPage Of(IQueryCollection query, int most)
    {
        ArgumentNullException.ThrowIfNull(query);
        var index = int.TryParse(query["index"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? asked : 0;
        var size = int.TryParse(query["size"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var rows) && rows is > 0
            ? Math.Min(rows, most)
            : most;
        return new VoltaClassicPage(index, size);
    }

    /// <summary>This page's rows of <paramref name="all"/>.</summary>
    public IEnumerable<T> Of<T>(IReadOnlyList<T> all) => all.Skip((int)Math.Min((long)Index * Size, int.MaxValue)).Take(Size);
}

/// <summary>
/// The bodies of the 313 page's REST calls as the generation-B page reads them (docs/cong/THIET-KE-VOLTA-DOI-B.md §2, §5 W3, W5–W8; the bundle is
/// the same line for line on Go88 and Hitclub, whose folders are numbered one on from Go88's named here), where they differ from Sunwin's (<see cref="VoltaClassicBodies"/>). The page's HTTP door parses
/// every answer once (T753/VoGameHTTPManager.ts:136-145) and the statistics and both histories parse it again (T762/VoVoltaController.ts:314;
/// T759/VoLSCView.ts:59): their body is a JSON string holding the JSON (<see cref="VoltaClassicBodies.Twice"/>). Pure.
/// </summary>
internal static class VoltaClassicSimmsJsonBodies
{
    /// <summary>The thousands written with a dot, as the page strips them (<see cref="Balance"/>).</summary>
    private static readonly NumberFormatInfo Dots = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = ",", NumberGroupSizes = [3] };

    /// <summary>The player as <see cref="VoltaClassicBodies.User"/> tells it, the balance written as <see cref="Balance"/> writes it.</summary>
    public static JsonObject User(long playerId, string displayName, long balance)
    {
        var user = VoltaClassicBodies.User(playerId, displayName, balance);
        user["balance"] = Balance(balance);
        return user;
    }

    /// <summary>
    /// A balance as the page reads it: a STRING — it calls <c>balance.indexOf(".")</c> (T751/VoUserInfo.ts:47-52, 93-95) — whose thousands are
    /// dots. The page strips the dots and keeps the number; a string without one it keeps as a string, and its balance animation adds to that
    /// with <c>+=</c> (T760/VoUtils.ts:263-270): a string there is joined, not added. Below 1 000 there is no dot to write.
    /// </summary>
    public static string Balance(long coins) => coins.ToString("#,0", Dots);

    /// <summary>
    /// The results strip (<c>/volta/statistics</c>, T762/VoVoltaController.ts:312-321): <c>[0]</c> the list as Sunwin's, <c>[1]</c>/<c>[2]</c>
    /// the percent Home and Away won, <c>[3]</c>/<c>[4]</c> how many — Sunwin's counts and percents the other way round. Parsed twice.
    /// </summary>
    public static string Statistics(IReadOnlyList<VoltaResult> newestFirst)
    {
        var (list, home, away) = VoltaClassicBodies.Strip(newestFirst);
        return VoltaClassicBodies.Twice(new JsonArray(
            list, VoltaClassicBodies.Percent(home, list.Count), VoltaClassicBodies.Percent(away, list.Count), home, away));
    }

    /// <summary>
    /// The decided matches (<c>/volta/history</c>): <c>"0"</c> how many there are to page through, <c>"1"</c> the asked page's rows, newest
    /// first (T759/VoLSCView.ts:59-63: without both the page draws nothing). A row is Sunwin's (<see cref="VoltaClassicBodies.HistoryRow"/>)
    /// with <c>[1]</c> the league's name (T763/VoHistoryMatchesItem.ts:30). The newest <see cref="VoltaClassicBodies.MostHistory"/> whose
    /// match the board still holds: a row without its match would have no start, and the page draws its time from it. The query's
    /// <c>fromDate</c> and <c>timezoneOffset</c> are not read, as Sunwin's are not. Parsed twice.
    /// </summary>
    public static string History(IReadOnlyList<(VoltaResult Result, VoltaMatchRow? Match)> newestFirst, VoltaClassicPage page)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var listed = newestFirst.Where(decided => decided.Match is not null).Take(VoltaClassicBodies.MostHistory).ToList();
        var rows = new JsonArray();
        foreach (var (result, match) in page.Of(listed))
        {
            var row = VoltaClassicBodies.HistoryRow(result, match);
            row[1] = VoltaClassicFrames.LeagueName;
            rows.Add(row);
        }

        return VoltaClassicBodies.Twice(new JsonObject { ["0"] = listed.Count, ["1"] = rows });
    }

    /// <summary>
    /// The player's bets (<c>/volta/bet/groupReporting?…&amp;status=Active&amp;status=Settled</c>, T759/VoLSCView.ts:145): <c>"0"</c> how many
    /// there are to page through, <c>"1"</c> the asked page's rows, newest first — the newest <see cref="VoltaClassicBodies.MostTickets"/> of
    /// <paramref name="newestFirst"/> the page can draw:
    /// <list type="bullet">
    /// <item>a settled round: Sunwin's row (<see cref="VoltaClassicBodies.TicketRow"/>), <c>[12]</c> <c>"Settled"</c>, <c>[13]</c> what came
    /// back (the page shows the win over the stake, or the stake lost: T763/VoLSCItem.ts:46-60);</item>
    /// <item>a round in play (open, or closed waiting for the result): <c>[12]</c> <c>"Active"</c> — the page shows "-" for what it won and
    /// reads no <c>[13]</c> —, its teams from the board's match;</item>
    /// <item>a refunded round, or one being refunded, is not listed: the page would draw the stake given back as won (<c>[13]</c> &gt; 0), or
    /// lost; the provider's list is of the two statuses the page asks.</item>
    /// </list>
    /// Every row: <c>[1]</c> when the bet was placed, UTC with its <c>Z</c> (the page gives it to <c>new Date</c> and draws it in the device's
    /// zone, T760/VoUtils.ts:80-85, 117-167); <c>[3]</c> the league's name, a string (the page strips "(VLT)" from it, T763/VoLSCItem.ts:28).
    /// Parsed twice.
    /// </summary>
    /// <param name="newestFirst">The player's own rounds, in play too (<see cref="LivePlayerRoundReader.ReadAsync"/>), newest first.</param>
    /// <param name="matches">The board's matches: the teams of a round in play.</param>
    public static string BetReporting(IReadOnlyList<LivePlayerRound> newestFirst, IReadOnlyList<VoltaMatchRow> matches, VoltaClassicPage page)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        ArgumentNullException.ThrowIfNull(matches);
        var listed = new List<JsonArray>();
        foreach (var round in newestFirst)
        {
            if (TicketRow(round, matches) is { } row)
            {
                listed.Add(row);
                if (listed.Count == VoltaClassicBodies.MostTickets)
                {
                    break;
                }
            }
        }

        var rows = new JsonArray();
        foreach (var row in page.Of(listed))
        {
            rows.Add(row);
        }

        return VoltaClassicBodies.Twice(new JsonObject { ["0"] = listed.Count, ["1"] = rows });
    }

    /// <summary>A round's row of <see cref="BetReporting"/>; null for one the page is not shown.</summary>
    private static JsonArray? TicketRow(LivePlayerRound round, IReadOnlyList<VoltaMatchRow> matches)
    {
        var placedAt = VoltaClassicFrames.Iso(round.FirstBetAt);
        JsonArray row;
        switch (round.Status)
        {
            case LiveBetRoundStatus.Settled when round.ResultRaw is { } raw && VoltaResult.TryRead(raw) is { } result && round.Returned is { } returned:
                row = VoltaClassicBodies.TicketRow(round, placedAt, result.Home + " vs " + result.Away, "Settled");
                row[13] = returned;
                row[14] = result.Score;
                break;
            case LiveBetRoundStatus.Open or LiveBetRoundStatus.Closed:
                var match = matches.FirstOrDefault(shown => shown.EventId == round.SessionId);
                row = VoltaClassicBodies.TicketRow(round, placedAt, match is null ? "" : match.Home + " vs " + match.Away, "Active");
                break;
            default:
                return null;
        }

        row[3] = VoltaClassicFrames.LeagueName;
        return row;
    }

    /// <summary>
    /// The page's own words for a bet out of time: the bubble it shows when it sees the match too near itself (the label of its node
    /// <c>bubbleNoMoreBet</c>, VoMainScene.fire:13979, wired as <c>bubbleNoTimeBet</c> at :10652, shown at T762/VoVoltaController.ts:128, 132).
    /// </summary>
    public const string BetClosedWords = "Hết giờ đặt cược";

    /// <summary>The page's own words for a balance that does not cover the bet, when it sees it itself (T762/VoVoltaController.ts:136, 139).</summary>
    public const string NotEnoughMoneyWords = "Tài khoản không đủ để đặt cược";

    /// <summary>
    /// The words of the page's language file for a stake over the most (<c>STAKE_TOO_LARGE</c>, Localization.csv:36, the column the page reads:
    /// its skin <c>Skin0</c> = -1, T768/VoConfigManager.ts:15, T760/VoSkinSprite.ts:7, plus 3, T767/VoLocalizationManager.ts:47).
    /// </summary>
    public const string OverTheMostWords = "Số tiền cược phải nhỏ hơn mức cược tối đa!";

    /// <summary>Any other refusal (docs/cong/THIET-KE-VOLTA-DOI-B.md §8.1 question 2): the page has no words of its own for one.</summary>
    public const string BetFailedWords = "Đặt cược thất bại!";

    /// <summary>A bet whose fate is unknown (§8.1 question 2, as DOI-CHIEU §7.1 question 7): the bet history will tell it.</summary>
    public const string BetUnknownWords = "Lệnh cược đang được xử lý, vui lòng xem lịch sử cược";

    /// <summary>
    /// The answer to <c>/volta/place-bet</c> (W8; T762/VoVoltaController.ts:417-433): an <c>errorCode</c> — or a <c>status</c> "BAD_REQUEST" —
    /// is a popup of its <c>message</c>; ANY other body is a bet taken, whose top-level <c>stake</c> the page adds to its label of the gate. So a
    /// bet taken is the ticket with its <c>stake</c> on top; every other — refused, or its fate unknown — an <c>errorCode</c> 1 and its words.
    /// There is no ticket to ask about: an unknown bet's fate is told by the balance and the bet history.
    /// </summary>
    public static JsonObject Bet(VoltaClassicBet bet)
    {
        if (bet.Fate is VoltaClassicBetFate.Taken)
        {
            var taken = VoltaClassicBodies.BetTaken(bet.Ticket!, bet.Stake);
            taken["stake"] = bet.Stake;
            return taken;
        }

        return new JsonObject { ["errorCode"] = 1, ["message"] = WordsOf(bet) };
    }

    private static string WordsOf(VoltaClassicBet bet) => bet.Fate switch
    {
        VoltaClassicBetFate.Unknown => BetUnknownWords,
        VoltaClassicBetFate.Closed => BetClosedWords,
        VoltaClassicBetFate.Funds => NotEnoughMoneyWords,
        VoltaClassicBetFate.OverLimit => OverTheMostWords,
        VoltaClassicBetFate.Banned => bet.Banned ?? BetFailedWords,
        _ => BetFailedWords,
    };
}
