using System.Globalization;
using System.Text.Json.Nodes;

namespace Platform.Protocol.Keno;

/// <summary>One side gate of a past round as the bet history shows it: its result name (TYPE_RESULT), the stake, what it returned.</summary>
public sealed record KenoHistoryGate(string Code, long Stake, long Returned);

/// <summary>One ticket of a past round as the bet history shows it: its numbers rising, its price, what it returned.</summary>
public sealed record KenoHistoryTicket(IReadOnlyList<int> Numbers, long Stake, long Returned);

/// <summary>One of the player's settled rounds, as the history popup shows it (one round a page).</summary>
/// <param name="Balls">The ten balls, rising.</param>
/// <param name="ResultTypes">The five result codes: Tài/Xỉu/205, Chẵn/Lẻ, Rồng/Hổ/Hòa, Trên/Dưới/Giữa, the element (gate ids).</param>
public sealed record KenoHistoryRound(
    long GameNumber,
    long OpensAtMilliseconds,
    IReadOnlyList<int> Balls,
    int Total,
    IReadOnlyList<int> ResultTypes,
    IReadOnlyList<KenoHistoryGate> Gates,
    IReadOnlyList<KenoHistoryTicket> Tickets);

/// <summary>A gate's share of a block: how many rounds it won and that in whole per cent.</summary>
public readonly record struct KenoGateShare(int Gate, int Percent, int Won);

/// <summary>One block of the statistics popup (50, 100 or 150 rounds).</summary>
/// <param name="LatestGameNumber">The newest round of the block.</param>
/// <param name="LatestBalls">Its balls (at most ten).</param>
/// <param name="Hot">The balls that came most (eight).</param>
/// <param name="Cold">The balls that came least (eight).</param>
/// <param name="Ranks">Forty: ball 1 first, its rank 1 (came most) to 5.</param>
/// <param name="Shares">Every side gate's share, by gate.</param>
public sealed record KenoStatisticBlock(
    long LatestGameNumber,
    IReadOnlyList<int> LatestBalls,
    IReadOnlyList<int> Hot,
    IReadOnlyList<int> Cold,
    IReadOnlyList<int> Ranks,
    IReadOnlyDictionary<int, KenoGateShare> Shares);

/// <summary>A settled round on the statistics' road: its Tài 1 / Xỉu 2 / 205 3 code, and its Chẵn 10 / Lẻ 11 gate.</summary>
public readonly record struct KenoRoadCell(int TaiXiuCode, int EvenOddGate);

/// <summary>One line of the top winners, best first: its name, its winnings in whole coins, its avatar ("avatar_NN").</summary>
public sealed record KenoWinner(string DisplayName, long WinAmount, string Avatar);

/// <summary>A saved set of numbers, and those of them in the last result (<c>matchNum</c>).</summary>
public sealed record KenoSavedSet(IReadOnlyList<int> Numbers, IReadOnlyList<int> Matched);

/// <summary>A popped jackpot as a row of the jackpot history shows it (§7.4): when it popped, its round, its amount, its tier, its round's ten balls, its winners.</summary>
public sealed record KenoJackpotHistoryRow(long TimeMilliseconds, long GameNumber, long Amount, int Tier, IReadOnlyList<int> Balls, IReadOnlyList<KenoJackpotHistoryWinner> Winners);

/// <summary>A winner in a jackpot history row: its share in whole coins and the numbers of the ticket it won with.</summary>
public sealed record KenoJackpotHistoryWinner(long PlayerId, string DisplayName, long Won, IReadOnlyList<int> Numbers);

/// <summary>
/// The bodies of Keno's REST answers under API_URL (docs/HOP-DONG-KENO.md §7), each the <c>{data: …}</c> every cc30 call answers with — but the
/// jackpot history's — every name as the client reads it. Money is in WHOLE coins here: the popups print amounts as they come. Client sources
/// (K = cc30-keno-3995/_restored_scripts): PHI = K/r009/PopupHistory3995.ts, PA = K/r007/PopupAnalytic3995.ts, PJ = K/r007/PopupHistoryJP3995.ts,
/// ST = K/r002/SaveTicket3995.ts.
/// </summary>
public static class KenoRestBodies
{
    /// <summary>The order the rates popup lays its boxes in (PA initDataRate): a type missing shifts the boxes after it left.</summary>
    private static readonly int[][] RateRows = [[1, 2], [11, 10], [17, 19, 3, 18, 20], [4, 6, 5], [7, 9, 8], [12, 13, 14, 15, 16]];

    private static readonly string[] RateNames = ["bigSmall", "evenOdd", "bigSmallEvenOdd", "tigerDragon", "topBot", "elements"];

    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktrng_3995 (PHI:290-530; params size 1, curPage): data {resultList, curPage, totalPage} — the pages
    /// NUMBERS ("1" + 1 is "11", PHI:327-328) —, one round a page: {gameNum, timeMilli, gain: the round's net, result [{facesList: the ten balls as
    /// STRINGS (a ticket's numbers are matched with includes, PHI:522), score, resultTypes}], items [{code: the TYPE_RESULT name, value, gain}],
    /// numbers [{num "n1,n2,…", bet, gain, gainJp}]}. <c>result[0]</c> is read without a check (PHI:347).
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<KenoHistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);
            var items = new JsonArray();
            foreach (var gate in round.Gates)
            {
                items.Add(new JsonObject { ["code"] = gate.Code, ["value"] = gate.Stake, ["gain"] = gate.Returned - gate.Stake });
            }

            var numbers = new JsonArray();
            foreach (var ticket in round.Tickets)
            {
                numbers.Add(new JsonObject
                {
                    ["num"] = string.Join(',', ticket.Numbers.Select(n => n.ToString(CultureInfo.InvariantCulture))),
                    ["bet"] = ticket.Stake,
                    ["gain"] = ticket.Returned - ticket.Stake,
                    ["gainJp"] = 0,
                });
            }

            var faces = new JsonArray();
            foreach (var ball in round.Balls)
            {
                faces.Add(ball.ToString(CultureInfo.InvariantCulture));
            }

            var types = new JsonArray();
            foreach (var type in round.ResultTypes)
            {
                types.Add(type);
            }

            list.Add(new JsonObject
            {
                ["gameNum"] = KenoFrames.GameNumber(round.GameNumber),
                ["timeMilli"] = round.OpensAtMilliseconds,
                ["gain"] = round.Gates.Sum(gate => gate.Returned - gate.Stake) + round.Tickets.Sum(ticket => ticket.Returned - ticket.Stake),
                ["result"] = new JsonArray { new JsonObject { ["facesList"] = faces, ["score"] = round.Total, ["resultTypes"] = types } },
                ["items"] = items,
                ["numbers"] = numbers,
            });
        }

        return Reply(new JsonObject { ["resultList"] = list, ["curPage"] = curPage, ["totalPage"] = totalPage });
    }

    /// <summary>
    /// <c>history/getStatisticHistoryFull</c> (PA:332-600; params gameId, sizes 50-100-150, tableId, latestSize 100): data {latestGn, latestRsList,
    /// statistic}. <c>latestRsList</c> NEWEST first, "code,gate" — Tài 1 / Xỉu 2 / 205 3, then Chẵn 10 / Lẻ 11, compared as strings (PA:415-438).
    /// <c>statistic</c> the three blocks in the order of the buttons; each {latestGn, latestFaceList, hot, cold, numbers [{type: ball, rank}] ×40,
    /// and the six rows of rates [{type: gate, per, cWin?}]} — <c>type</c> a NUMBER (compared with ===, PA:496-506), <c>cWin</c> on the first two
    /// rows only. Either list empty, the popup says it has no statistics (PA:356-360).
    /// </summary>
    public static JsonObject Statistic(long latestGameNumber, IReadOnlyList<KenoRoadCell> latestNewestFirst, IReadOnlyList<KenoStatisticBlock> blocks)
    {
        ArgumentNullException.ThrowIfNull(latestNewestFirst);
        ArgumentNullException.ThrowIfNull(blocks);
        var road = new JsonArray();
        foreach (var cell in latestNewestFirst)
        {
            road.Add(string.Create(CultureInfo.InvariantCulture, $"{cell.TaiXiuCode},{cell.EvenOddGate}"));
        }

        var statistic = new JsonArray();
        foreach (var block in blocks)
        {
            statistic.Add(Block(block));
        }

        return Reply(new JsonObject
        {
            ["latestGn"] = KenoFrames.GameNumber(latestGameNumber),
            ["latestRsList"] = road,
            ["statistic"] = statistic,
        });
    }

    /// <summary>What a statistics call of an id no game serves is answered: no statistics ("Chưa có dữ liệu Thống Kê nào!").</summary>
    public static JsonObject NoStatistic() => Reply(new JsonObject());

    /// <summary>
    /// <c>jackpothistory/rng</c> (PJ:164-263; params serviceId, from, size 4, type GRAND-MAJOR): {total, data [...]}, 🔴 NOT <c>{data: {…}}</c>: the
    /// popup reads <c>total</c> and <c>data</c> off the answer itself. None while the jackpots do not run: "Chưa có dữ liệu Lịch Sử Hũ."
    /// </summary>
    public static JsonObject NoJackpotHistory() => new() { ["total"] = 0, ["data"] = new JsonArray() };

    /// <summary>
    /// <c>jackpothistory/rng</c> with pops: {total, data[]} — each row {time (epoch ms), gn, jpAmt (whole coins), jpType (MAJOR = JP6, GRAND = JP8), extDt
    /// {result: the round's ten balls}, pl[] {dn, winAmt (whole coins), isCU (the caller's own), extDt {betNumbers: [its ticket's numbers]}}} (PJ:233-282).
    /// 🔴 A row without its balls is dropped by the popup (PJ:242) and a name without its numbers throws in it (PJ:274): neither is written.
    /// </summary>
    public static JsonObject JackpotHistory(long total, IReadOnlyList<KenoJackpotHistoryRow> newestFirst, long callerId)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        if (newestFirst.Count > KenoWire.JackpotHistoryPage)
        {
            throw new ArgumentException($"The popup has {KenoWire.JackpotHistoryPage} rows: a fifth throws (PJ:198-206).", nameof(newestFirst));
        }

        var data = new JsonArray();
        foreach (var row in newestFirst)
        {
            if (row.Balls.Count != 10)
            {
                throw new ArgumentException($"A jackpot's row shows its round's ten balls; pop of #{row.GameNumber} has {row.Balls.Count}.", nameof(newestFirst));
            }

            var winners = new JsonArray();
            foreach (var winner in row.Winners)
            {
                winners.Add(new JsonObject
                {
                    ["dn"] = winner.DisplayName,
                    ["winAmt"] = winner.Won,
                    ["isCU"] = winner.PlayerId == callerId,
                    ["extDt"] = new JsonObject { ["betNumbers"] = new JsonArray(Numbers(winner.Numbers)) },
                });
            }

            data.Add(new JsonObject
            {
                ["time"] = row.TimeMilliseconds,
                ["gn"] = KenoFrames.GameNumber(row.GameNumber),
                ["jpAmt"] = row.Amount,
                ["jpType"] = KenoWire.JackpotType(row.Tier),
                ["extDt"] = new JsonObject { ["result"] = Numbers(row.Balls) },
                ["pl"] = winners,
            });
        }

        return new JsonObject { ["total"] = total, ["data"] = data };

        static string Numbers(IEnumerable<int> numbers) => string.Join(',', numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// <c>action/3995/getTablePlayers</c>: data {currPage, totalPage, players} — Sicbo's and Roulette's shape (docs/HOP-DONG-KENO.md §7.6):
    /// <c>players</c> as the seats are written, money in hundredths, the client dropping itself and the seated.
    /// </summary>
    public static JsonObject TablePlayers(int currPage, int totalPage, IEnumerable<KenoSeat> players) =>
        Reply(new JsonObject
        {
            ["currPage"] = currPage,
            ["totalPage"] = totalPage,
            ["players"] = KenoFrames.Seats(players),
        });

    /// <summary>
    /// <c>action/3995/getTopWinnersInfo</c> (§7.5): data.winners[] of {rank, displayName, winAmount, avt}, best first, ranked from 1; <c>winAmount</c>
    /// a NUMBER.
    /// </summary>
    public static JsonObject TopWinners(IReadOnlyList<KenoWinner> bestFirst)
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

    /// <summary>
    /// <c>action/3995/getSaveNumbers</c> (§7.7; ST:100-125): data {numbers: [{num "n1,…", matchNum "m1,…"}]}, at most twenty, OLDEST first — the
    /// client reverses the list in place, so the newest shows first. <c>matchNum</c> may be empty.
    /// </summary>
    public static JsonObject SavedNumbers(IReadOnlyList<KenoSavedSet> oldestFirst)
    {
        ArgumentNullException.ThrowIfNull(oldestFirst);
        if (oldestFirst.Count > 20)
        {
            throw new ArgumentException("The client has twenty buttons for saved sets: a twenty-first throws.", nameof(oldestFirst));
        }

        var numbers = new JsonArray();
        foreach (var set in oldestFirst)
        {
            numbers.Add(new JsonObject
            {
                ["num"] = string.Join(',', set.Numbers.Select(n => n.ToString(CultureInfo.InvariantCulture))),
                ["matchNum"] = string.Join(',', set.Matched.Select(n => n.ToString(CultureInfo.InvariantCulture))),
            });
        }

        return Reply(new JsonObject { ["numbers"] = numbers });
    }

    private static JsonObject Block(KenoStatisticBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Ranks.Count != 40)
        {
            throw new ArgumentException("A block ranks the forty balls.", nameof(block));
        }

        var numbers = new JsonArray();
        for (var ball = 1; ball <= 40; ball++)
        {
            numbers.Add(new JsonObject { ["type"] = ball, ["rank"] = block.Ranks[ball - 1] });
        }

        var body = new JsonObject
        {
            ["latestGn"] = KenoFrames.GameNumber(block.LatestGameNumber),
            ["latestFaceList"] = Numbers(block.LatestBalls),
            ["hot"] = Numbers(block.Hot),
            ["cold"] = Numbers(block.Cold),
            ["numbers"] = numbers,
        };
        for (var row = 0; row < RateRows.Length; row++)
        {
            var rates = new JsonArray();
            foreach (var gate in RateRows[row])
            {
                var share = block.Shares.TryGetValue(gate, out var found) ? found : new KenoGateShare(gate, 0, 0);
                var rate = new JsonObject { ["type"] = gate, ["per"] = share.Percent };
                if (row < 2)
                {
                    rate["cWin"] = share.Won;
                }

                rates.Add(rate);
            }

            body[RateNames[row]] = rates;
        }

        return body;
    }

    private static JsonArray Numbers(IEnumerable<int> values)
    {
        var array = new JsonArray();
        foreach (var value in values)
        {
            array.Add(value);
        }

        return array;
    }

    private static JsonObject Reply(JsonObject data) => new() { ["data"] = data };
}
