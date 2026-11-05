using System.Text.Json.Nodes;

namespace Platform.Protocol.Xeng;

/// <summary>One of the player's settled rounds, as the history popup shows it (one round a page).</summary>
/// <param name="OpensAtMilliseconds">When the round opened, epoch milliseconds (<c>timeMilli</c>).</param>
/// <param name="Score">The Tài/Xỉu score, 1 to 13.</param>
/// <param name="LitKinds">The kinds of the cells the light lit: the stop, then LUCKY's picks — at most four (PH:200-210, 266-268).</param>
/// <param name="Gates">The player's gates: its stake on each and what each returned.</param>
public sealed record XengHistoryRound(long GameNumber, long OpensAtMilliseconds, int Score, IReadOnlyList<int> LitKinds, IReadOnlyList<XengGateWin> Gates);

/// <summary>One line of the top winners, best first: its name, its winnings in whole coins, its avatar ("avatar_NN").</summary>
public sealed record XengWinner(string DisplayName, long WinAmount, string Avatar);

/// <summary>
/// The bodies of Xèng's REST answers under API_URL (docs/HOP-DONG-XENG.md §8), each the <c>{data: …}</c> every cc30 call answers with,
/// every name as the client reads it. Money is in WHOLE coins here: the popups print amounts as they come. Client sources (X =
/// cc30-xeng-3985/_restored_scripts): PH = X/r008/PopupHistory3985.ts, PTW = X/r008/PopupTopWiner3985.ts.
/// </summary>
public static class XengRestBodies
{
    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktrng_3985 (PH:82-244; params size 1, curPage): data {resultList, curPage, totalPage}, one
    /// round a page — {gameNum, timeMilli, gain: the round's net, items [{code: the gate id, value: its stake, gain: what it returned less
    /// its stake, signed (PH:82-95)}], result [{commonSIds: the lit cells' kinds, scoreSId: 20/21/22, score}] (PH:200-242)}.
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<XengHistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);
            if (round.LitKinds.Count is < 1 or > XengWire.MostResultCells || round.LitKinds.Any(kind => kind is < 1 or > XengWire.HighestKind))
            {
                throw new ArgumentException("A round lit 1 to 4 cells, each of a kind 1 to 19.", nameof(rounds));
            }

            var items = new JsonArray();
            foreach (var gate in round.Gates.Where(gate => gate.Stake > 0).OrderBy(gate => gate.Gate))
            {
                items.Add(new JsonObject { ["code"] = gate.Gate, ["value"] = gate.Stake, ["gain"] = gate.Net });
            }

            var kinds = new JsonArray();
            foreach (var kind in round.LitKinds)
            {
                kinds.Add(kind);
            }

            list.Add(new JsonObject
            {
                ["gameNum"] = XengFrames.GameNumber(round.GameNumber),
                ["timeMilli"] = round.OpensAtMilliseconds,
                ["gain"] = round.Gates.Sum(gate => gate.Net),
                ["items"] = items,
                ["result"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["commonSIds"] = kinds,
                        ["scoreSId"] = XengWire.SideCodeOf(round.Score),
                        ["score"] = round.Score,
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
    /// <c>action/3985/getTablePlayers</c>: data {currPage, totalPage, players} — Sicbo's and Roulette's shape, NOT Kim Tài's
    /// (BTPopupListUser.ts:151-168; BTPlayerWriter.ts:140-162): <c>currPage</c> must be truthy or nothing is drawn. <c>players</c> as the
    /// seats are written, money in hundredths, the client dropping itself and the seated.
    /// </summary>
    public static JsonObject TablePlayers(int currPage, int totalPage, IEnumerable<XengSeat> players) =>
        Reply(new JsonObject
        {
            ["currPage"] = currPage,
            ["totalPage"] = totalPage,
            ["players"] = XengFrames.Seats(players),
        });

    /// <summary>
    /// <c>action/3985/getTopWinnersInfo</c> (PTW:44-126): data.winners[] of {rank, displayName, winAmount, avt}, best first, ranked from 1 —
    /// 1 to 3 get a medal; <c>winAmount</c> a NUMBER. The popup loads no avatar (its <c>_loadAvatar</c> is empty); <c>avt</c> goes as every
    /// cc30 game's.
    /// </summary>
    public static JsonObject TopWinners(IReadOnlyList<XengWinner> bestFirst)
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

    private static JsonObject Reply(JsonObject data) => new() { ["data"] = data };
}
