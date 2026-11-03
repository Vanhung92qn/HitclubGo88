using System.Text.Json.Nodes;

namespace Platform.Protocol.Roulette;

/// <summary>One popped jackpot as its history popup shows it (PopupJackpotHistory3959.ts, ItemJpHistory3959.ts:189-212).</summary>
/// <param name="Gate">The popped gate (<c>extDt.gate</c>): the client draws its box's name.</param>
public sealed record RouletteJackpotPop(long AtMilliseconds, long GameNumber, long Amount, int Gate, IReadOnlyList<RouletteJackpotPopWinner> Winners);

/// <summary>A name a jackpot was shared to.</summary>
public sealed record RouletteJackpotPopWinner(string DisplayName, long Won);

/// <summary>One of the player's settled rounds, as the history popup shows it (one round a page).</summary>
/// <param name="OpensAtMilliseconds">When the round opened, epoch milliseconds (<c>timeMilli</c>).</param>
/// <param name="Number">Where the ball landed.</param>
/// <param name="Gates">The player's live gates: its stake on each and what each returned; a gate it cancelled is not among them.</param>
/// <param name="Jackpot">What the jackpot paid the player that round (<c>jpAmt</c>), whole coins; 0 is left out.</param>
public sealed record RouletteHistoryRound(long GameNumber, long OpensAtMilliseconds, int Number, IReadOnlyList<RouletteGateWin> Gates, long Jackpot = 0);

/// <summary>One line of the top winners, best first: its name, its winnings in whole coins, its avatar ("avatar_NN").</summary>
public sealed record RouletteWinner(string DisplayName, long WinAmount, string Avatar);

/// <summary>One block of the statistics popups (50, 100 or 150 rounds), every share in percent.</summary>
/// <param name="Hot">The numbers that came most, at most five.</param>
/// <param name="Cold">The numbers that came least, at most five.</param>
/// <param name="Numbers">Thirty-seven: 🔴 number 0 first, the client reads <c>[0]</c> as the zero's (HotColdAnalytic3959.ts:214-226).</param>
/// <param name="Columns">Three, column 1 first.</param>
/// <param name="Dozens">Three, the first dozen first.</param>
public sealed record RouletteStatisticBlock(
    IReadOnlyList<int> Hot,
    IReadOnlyList<int> Cold,
    IReadOnlyList<double> Numbers,
    double Red,
    double Black,
    double Odd,
    double Even,
    double Low,
    double High,
    IReadOnlyList<double> Columns,
    IReadOnlyList<double> Dozens);

/// <summary>
/// The bodies of Roulette's REST answers under API_URL (docs/HOP-DONG-ROULETTE.md §7), each the <c>{data: …}</c> every cc30 call answers
/// with, every name as the client reads it. Money is in WHOLE coins here: the popups print amounts as they come.
/// Client sources (R = cc30-roulette-3D-3959/_restored_scripts): PA = R/r007/PopupAnalytic3959.ts, HC = R/r007/HotColdAnalytic3959.ts,
/// NA = R/r007/NumberAnalytic3959.ts, CA = R/r007/ConnectAnalytic3959.ts, PH = R/r009/PopupHistory3959.ts, HI = R/r009/HistoryItem3959.ts,
/// RI = R/r009/ResultItem3959.ts.
/// </summary>
public static class RouletteRestBodies
{
    private const int DozensWritten = 5;

    /// <summary>
    /// <c>history/getStatisticHistoryFull</c> (PA:135-155, 196, 272-285; the client sends no token): data {statistic, latestRsList}.
    /// Either empty, the popup says it has no statistics (PA:196).
    /// <list type="bullet">
    /// <item><c>statistic</c>: 50, 100, 150 rounds in that order: the buttons are named "0", "1", "2" left to right (PopupAnalytic3959.prefab).</item>
    /// <item><c>latestRsList</c>: NEWEST first, {type: the number, luckyType, isWinJp} (CA:47-60, 74-96).</item>
    /// <item><c>evenOdd</c>: [odd, even]; <c>blackRed</c>: [red, black]; <c>numbers</c>: [low, high] (NA:42-48).</item>
    /// <item>🔴 <c>dozens</c> has FIVE entries, the three dozens at 2, 3 and 4 (NA:52-54).</item>
    /// </list>
    /// </summary>
    public static JsonObject Statistic(IReadOnlyList<RouletteStatisticBlock> blocks, IReadOnlyList<RouletteRoadCell> latestNewestFirst)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(latestNewestFirst);
        var statistic = new JsonArray();
        foreach (var block in blocks)
        {
            statistic.Add(Block(block));
        }

        var latest = new JsonArray();
        foreach (var cell in latestNewestFirst)
        {
            latest.Add(new JsonObject
            {
                ["type"] = cell.Number,
                ["luckyType"] = cell.BonusType,
                ["isWinJp"] = cell.IsWinJackpot,
            });
        }

        return Reply(new JsonObject { ["statistic"] = statistic, ["latestRsList"] = latest });
    }

    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktrng_3959 (PH:175-202; params size 1, curPage): data {resultList, curPage, totalPage}, one round a
    /// page — {gameNum, timeMilli, gain: the round's net, jpAmt? , items [{code: the gate id, value: its stake, gain: what it returned less
    /// its stake, signed (HI:157-170)}], result [{type: the number}] (RI:90-99)}.
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<RouletteHistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);
            var items = new JsonArray();
            foreach (var gate in round.Gates.Where(gate => gate.Stake > 0).OrderBy(gate => gate.Gate))
            {
                items.Add(new JsonObject { ["code"] = gate.Gate, ["value"] = gate.Stake, ["gain"] = gate.Net });
            }

            var line = new JsonObject
            {
                ["gameNum"] = RouletteFrames.GameNumber(round.GameNumber),
                ["timeMilli"] = round.OpensAtMilliseconds,
                ["gain"] = round.Gates.Sum(gate => gate.Net),
                ["items"] = items,
                ["result"] = new JsonArray { new JsonObject { ["type"] = round.Number } },
            };
            if (round.Jackpot > 0)
            {
                line["jpAmt"] = round.Jackpot;
            }

            list.Add(line);
        }

        return Reply(new JsonObject
        {
            ["resultList"] = list,
            ["curPage"] = curPage,
            ["totalPage"] = totalPage,
        });
    }

    /// <summary>
    /// <c>action/3959/getTablePlayers</c>: data {currPage, totalPage, players} — Sicbo's shape, NOT Kim Tài's (BTGameState.ts:1744-1762;
    /// BTPlayerWriter.ts:140-162; PopupListUser3959.ts:126-147): <c>currPage</c> must be truthy or nothing is drawn. <c>players</c> as the seats
    /// are written, money in hundredths, the client dropping itself and the seated.
    /// </summary>
    public static JsonObject TablePlayers(int currPage, int totalPage, IEnumerable<RouletteSeat> players) =>
        Reply(new JsonObject
        {
            ["currPage"] = currPage,
            ["totalPage"] = totalPage,
            ["players"] = RouletteFrames.Seats(players),
        });

    /// <summary>
    /// <c>action/3959/getTopWinnersInfo</c> (PopupTopWinner3959.ts:82-93, 139-152; BTPopupTopWinner.ts:48-56): data.winners[] of {rank, displayName,
    /// winAmount, avt}, best first, ranked from 1: 1–3 the podium, 4–10 the list; <c>winAmount</c> a NUMBER.
    /// </summary>
    public static JsonObject TopWinners(IReadOnlyList<RouletteWinner> bestFirst)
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
    /// <c>jackpothistory/rng</c> (PopupJackpotHistory3959.ts:128-160; params serviceId, from, size 5, type GRAND): {total, data [{time: epoch milliseconds, gn, jpAmt, extDt {gate}, pl [{dn, winAmt, isCU}]}]}, 🔴 NOT the <c>{data: {…}}</c> of the
    /// other calls: the popup reads <c>total</c> and <c>data</c> off the answer itself. <c>data</c> empty: "Chưa có dữ liệu Lịch Sử Hũ". No share is ever a player's: <c>isCU</c> false.
    /// </summary>
    public static JsonObject JackpotHistory(long total, IReadOnlyList<RouletteJackpotPop> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        var data = new JsonArray();
        foreach (var pop in pops)
        {
            var winners = new JsonArray();
            foreach (var winner in pop.Winners)
            {
                winners.Add(new JsonObject { ["dn"] = winner.DisplayName, ["winAmt"] = winner.Won, ["isCU"] = false });
            }

            data.Add(new JsonObject
            {
                ["time"] = pop.AtMilliseconds,
                ["gn"] = RouletteFrames.GameNumber(pop.GameNumber),
                ["jpAmt"] = pop.Amount,
                ["extDt"] = new JsonObject { ["gate"] = pop.Gate },
                ["pl"] = winners,
            });
        }

        return new JsonObject { ["total"] = total, ["data"] = data };
    }

    private static JsonObject Block(RouletteStatisticBlock block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Numbers.Count != RouletteWire.HighestNumber + 1 || block.Columns.Count != 3 || block.Dozens.Count != 3)
        {
            throw new ArgumentException("A block has 37 numbers, 3 columns and 3 dozens.", nameof(block));
        }

        var numbers = new JsonArray();
        for (var number = 0; number < block.Numbers.Count; number++)
        {
            numbers.Add(new JsonObject { ["type"] = number, ["per"] = block.Numbers[number] });
        }

        var dozens = new JsonArray();
        for (var i = 0; i < DozensWritten - block.Dozens.Count; i++)
        {
            dozens.Add(Per(0));
        }

        foreach (var dozen in block.Dozens)
        {
            dozens.Add(Per(dozen));
        }

        return new JsonObject
        {
            ["hot"] = Whole(block.Hot),
            ["cold"] = Whole(block.Cold),
            ["numberDetails"] = numbers,
            ["blackRed"] = new JsonArray(Per(block.Red), Per(block.Black)),
            ["evenOdd"] = new JsonArray(Per(block.Odd), Per(block.Even)),
            ["numbers"] = new JsonArray(Per(block.Low), Per(block.High)),
            ["columns"] = new JsonArray([.. block.Columns.Select(Per)]),
            ["dozens"] = dozens,
        };
    }

    private static JsonArray Whole(IReadOnlyList<int> numbers)
    {
        var array = new JsonArray();
        foreach (var number in numbers)
        {
            array.Add(number);
        }

        return array;
    }

    private static JsonNode Per(double percent) => new JsonObject { ["per"] = percent };

    /// <summary>Every answer of the calls is <c>{data: …}</c>.</summary>
    private static JsonObject Reply(JsonObject data) => new() { ["data"] = data };
}
