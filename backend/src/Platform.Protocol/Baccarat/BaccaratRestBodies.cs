using Platform.Protocol.Cc30;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Baccarat;

/// <summary>One of the player's settled rounds, as the history popup shows it (one round a page).</summary>
/// <param name="OpensAtMilliseconds">When the round opened, epoch milliseconds (<c>timeMilli</c>).</param>
/// <param name="Reveal">The round's cards and key.</param>
/// <param name="Md5">The commitment shown before the bets.</param>
/// <param name="Gates">The player's gates: its stake on each and what each returned.</param>
public sealed record BaccaratHistoryRound(long GameNumber, long OpensAtMilliseconds, BaccaratReveal Reveal, string Md5, IReadOnlyList<BaccaratGateWin> Gates);

/// <summary>One line of the top winners, best first: its name, its winnings in whole coins, its avatar (a frame of the clients' atlas).</summary>
public sealed record BaccaratWinner(string DisplayName, long WinAmount, string Avatar);

/// <summary>
/// The bodies of Baccarat's REST answers under API_URL (docs/HOP-DONG-BACCARAT.md §8), each the <c>{data: …}</c> every cc30
/// call answers with (SR:65-67 → the popups' <c>t.data</c>, as Sicbo's), every name as the client reads it. Money is in WHOLE
/// coins here: the popups print amounts as they come. Client sources: PA = r006/PopupAnalytic3971.ts, PH =
/// r009/PopupHistory3971.ts, PW = r000/PlayerWriter3971.ts of cc30-bacc-kimtai-3971, BTW = cc-common/…/r038/BTPopupTopWinner.ts.
/// </summary>
public static class BaccaratRestBodies
{
    /// <summary>
    /// <c>history/getStatisticBaccarat</c> (PA:159-171, 297-331; the client sends no token): data {results, statistics, cIdx,
    /// latestGate, countLatestGate} over <paramref name="newestFirst"/>.
    /// <list type="bullet">
    /// <item><c>results[]</c> NEWEST first — the client reverses it (PA:302): {rs, pair, natr, score}. <c>rs</c> a NUMBER, 1
    ///   Player · 2 Banker · 3 Tie: the score road switches on it strictly and draws nothing for "1" (ScoreRoadItem3971.ts:94);
    ///   <c>pair</c> "bankerPair;playerPair", "0" none (DishRoadItem3971.ts:82-85); <c>natr</c> 1 on a natural (:79-81);
    ///   <c>score</c> "bankerPoints;playerPoints" (ScoreRoadItem3971.ts:93-110). <c>pair</c> and <c>score</c> are split
    ///   unchecked: always written.</item>
    /// <item><c>statistics</c> an ARRAY of {tp, cWin, per} — tp "1".."5" matched loosely with the prefab's item names
    ///   (StatisticAnalytic3971.ts:44-52; PopupAnalytic3971.prefab:3435-3479): Player wins, Banker wins, Tie, Player pair,
    ///   Banker pair; <c>cWin</c> the rounds, <c>per</c> their share in percent, printed with a "%" after it.</item>
    /// <item><c>cIdx</c> the rounds counted (StatisticAnalytic3971.ts:44, 51; PA:312).</item>
    /// <item><c>latestGate</c>, <c>countLatestGate</c> the running streak (<see cref="BaccaratFrames.Streak"/>): used only when
    ///   both are truthy (PA:508-516) — 0 and 0 when there is none.</item>
    /// </list>
    /// No results: the popup says it has no statistics (PA:248).
    /// </summary>
    public static JsonObject Statistic(IReadOnlyList<BaccaratRoadResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        // The road checks every result (a winner its points do not name is refused) before anything is counted.
        _ = BaccaratFrames.Road(newestFirst);
        var results = new JsonArray();
        foreach (var result in newestFirst)
        {
            results.Add(new JsonObject
            {
                ["rs"] = result.Winner,
                ["pair"] = Flag(result.BankerPair) + ";" + Flag(result.PlayerPair),
                ["natr"] = result.Natural ? 1 : 0,
                ["score"] = string.Create(CultureInfo.InvariantCulture, $"{result.BankerPoints};{result.PlayerPoints}"),
            });
        }

        var total = newestFirst.Count;
        int[] wins =
        [
            newestFirst.Count(result => result.Winner == BaccaratWire.PlayerGate),
            newestFirst.Count(result => result.Winner == BaccaratWire.BankerGate),
            newestFirst.Count(result => result.Winner == BaccaratWire.TieGate),
            newestFirst.Count(result => result.PlayerPair),
            newestFirst.Count(result => result.BankerPair),
        ];
        var statistics = new JsonArray();
        for (var i = 0; i < wins.Length; i++)
        {
            statistics.Add(new JsonObject
            {
                ["tp"] = (i + 1).ToString(CultureInfo.InvariantCulture),
                ["cWin"] = wins[i],
                ["per"] = Percent(wins[i], total),
            });
        }

        var streak = BaccaratFrames.Streak(newestFirst);
        return Reply(new JsonObject
        {
            ["results"] = results,
            ["statistics"] = statistics,
            ["cIdx"] = total,
            ["latestGate"] = streak?.Side ?? 0,
            ["countLatestGate"] = streak?.Count ?? 0,
        });
    }

    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktrng_3971 (PH:362-431; params size 1, curPage): data {resultList, curPage,
    /// totalPage}, one round a page — {gameNum, timeMilli, items [{code: the gate, value: its stake, gain: what it returned
    /// less its stake, signed — 0 for a stake given back on a tie (HistoryItem3971.ts:49-57)}], result [{pScore, bScore,
    /// pIds, bIds: the card numbers, two or three (PH:409-421), md5, keyR, key, keyIndex — a NUMBER: the popup splits the
    /// key at <c>keyIndex + 1</c> (PH:427, 494-499)}]}.
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<BaccaratHistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);

            // The same checks as the frames: a hand the client cannot draw, or a key index outside the key, is refused.
            _ = BaccaratFrames.CardResult(round.Reveal);
            var items = new JsonArray();
            foreach (var gate in round.Gates.Where(gate => gate.Stake > 0).OrderBy(gate => gate.Gate))
            {
                items.Add(new JsonObject { ["code"] = gate.Gate, ["value"] = gate.Stake, ["gain"] = gate.Net });
            }

            list.Add(new JsonObject
            {
                ["gameNum"] = BaccaratFrames.GameNumber(round.GameNumber),
                ["timeMilli"] = round.OpensAtMilliseconds,
                ["items"] = items,
                ["result"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["pScore"] = round.Reveal.Player.Points,
                        ["bScore"] = round.Reveal.Banker.Points,
                        ["pIds"] = Cards(round.Reveal.Player),
                        ["bIds"] = Cards(round.Reveal.Banker),
                        ["md5"] = round.Md5,
                        ["keyR"] = round.Reveal.KeyR,
                        ["key"] = round.Reveal.Key,
                        ["keyIndex"] = round.Reveal.KeyIndex,
                    },
                },
            });
        }

        return Reply(new JsonObject
        {
            ["resultList"] = list,
            ["curPage"] = curPage,
            ["totalPage"] = totalPage,
        });
    }

    /// <summary>
    /// <c>action/3971/getTablePlayers</c>: data {totalHits, players} — NOT Sicbo's {currPage, totalPage, players}: this client
    /// reads <c>totalHits</c> (everybody at the table) and pages by it, ceil((totalHits − 7) / 16) (PW:68-89;
    /// PopupListUser3971.ts:106-108). <c>players</c> as the seats are written, money in hundredths (PW:22-30), the client
    /// dropping itself and the seated.
    /// </summary>
    public static JsonObject TablePlayers(long totalHits, IEnumerable<Cc30TableSeat> players) =>
        Reply(new JsonObject
        {
            ["totalHits"] = totalHits,
            ["players"] = BaccaratFrames.Seats(players),
        });

    /// <summary>
    /// <c>action/3971/getTopWinnersInfo</c> (BTW:87-99, 136-157): data.winners[] of {rank, displayName, winAmount, avt}, best
    /// first, ranked from 1 — the popup places a line by its rank (1–3 the podium, 4–10 the list, PopupTopWinner3971.ts:77-88)
    /// and prints <c>winAmount</c> only as a NUMBER (RankItem3971.ts:61).
    /// </summary>
    public static JsonObject TopWinners(IReadOnlyList<BaccaratWinner> bestFirst)
    {
        ArgumentNullException.ThrowIfNull(bestFirst);
        var winners = new JsonArray();
        for (var i = 0; i < bestFirst.Count; i++)
        {
            winners.Add(new JsonObject
            {
                ["rank"] = i + 1,
                ["displayName"] = bestFirst[i].DisplayName,
                ["winAmount"] = bestFirst[i].WinAmount,
                ["avt"] = bestFirst[i].Avatar,
            });
        }

        return Reply(new JsonObject { ["winners"] = winners });
    }

    /// <summary>Every answer of the calls is <c>{data: …}</c>.</summary>
    private static JsonObject Reply(JsonObject data) => new() { ["data"] = data };

    /// <summary>A share in percent to two places, rounded half up: 1 of 3 → 33.33, 1 of 2 → 50, none → 0.</summary>
    private static decimal Percent(int count, int total) =>
        total == 0 ? 0m : ((((long)count * 20_000) + total) / (2L * total)) / 100m;

    private static JsonArray Cards(BaccaratHand hand)
    {
        var cards = new JsonArray();
        foreach (var card in hand.Cards)
        {
            cards.Add(card);
        }

        return cards;
    }

    private static string Flag(bool pair) => pair ? "1" : "0";
}
