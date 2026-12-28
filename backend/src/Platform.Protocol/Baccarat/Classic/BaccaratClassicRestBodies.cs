using System.Globalization;
using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;

namespace Platform.Protocol.Baccarat.Classic;

/// <summary>
/// The bodies of Baccarat Classic's REST answers (docs/cong/go88/HOP-DONG-BACCARAT-3997.md §10), each the <c>{data: …}</c>
/// every cc30 call answers with. Two of the family's three differ, and only in their GATE NUMBERS and in how a gate is
/// named — the paths, the keys and the money are Kim Tài's; the top winners are the same body
/// (<see cref="BaccaratRestBodies.TopWinners"/>, read by the shared BTPopupTopWiner.js:102-141).
/// Money is in WHOLE coins here: the popups print the amounts as they come.
/// Client sources, from <c>Client/hitclub/assets/</c>: AN = scripts/T186/BTAnalytics_v2.js,
/// SI = subgames/ktek_rng_3997/scripts/T184/BTStatisticAnalyticItem.js, DI = …/T184/BTDishRoadItem.js,
/// SC = …/T184/BTScoreItem.js, PH = …/T131/PopupHistoryBacarat.js, HI = …/T350/HistoryItem3997.js,
/// DIR = scripts/T187/BTDirector.js, GW = subgames/ktek_rng_3997/scripts/T132/GameWriterBacarat.js,
/// LIST = scripts/T200/BTPopupListUser.js.
/// </summary>
public static class BaccaratClassicRestBodies
{
    /// <summary>
    /// What this bundle's history popup calls each gate (HI:8-29, which reads <c>o[t.code].name</c> and throws on a code it
    /// has no entry for): the NAME, not a number. Indexed by the FAMILY's gate, 1 to 5.
    /// </summary>
    private static readonly string[] GateNames = ["", "PLAYER", "BANKER", "TIE", "PLAYER_PAIR", "BANKER_PAIR"];

    /// <summary>
    /// <c>history/getStatisticBaccarat</c> of gameId ktrng_3997 (AN:37-66; the client sends no token): data {results,
    /// statistics, cIdx, latestGate, countLatestGate}, the same five keys as Kim Tài's — and 🔴 EVERY gate number in them is
    /// this bundle's (<see cref="BaccaratClassicGates"/>), never the family's:
    /// <list type="bullet">
    /// <item><c>results[]</c> NEWEST first — DIR:839 reverses it before the roads read it. Each element {rs, pair, natr,
    ///   score}: <c>rs</c> a NUMBER in WIRE numbering — 2 the Player, 4 the Banker, 3 a tie (AN:9-11, 146-147: it folds 6,
    ///   this family's no-commission Banker, into 4, and the roads pick a sprite by "rs" + rs, DI:34); <c>pair</c> =
    ///   "bankerPair;playerPair", "1" or "0" (DI:38-56, split unchecked: always written); <c>score</c> =
    ///   "bankerPoints;playerPoints" (SC:34-57 reads the Banker's first). <c>natr</c> is written honestly and read by
    ///   nothing in this bundle.</item>
    /// <item><c>statistics</c> an ARRAY of {tp, cWin, per} — <c>tp</c> matched against the prefab's item NAMES, which in
    ///   this bundle are its own gate ids "4","2","3","5","1" (SI:26-34; PopupAnalytics.prefab node 73): wire gate 1 the
    ///   Player pair, 2 the Player, 3 a tie, 4 the Banker, 5 the Banker pair.</item>
    /// <item><c>cIdx</c> the rounds counted (SI:25, 35), <c>latestGate</c> and <c>countLatestGate</c> the running streak
    ///   (<see cref="BaccaratFrames.Streak"/>, its side in wire numbering) — 0 and 0 when there is none.</item>
    /// </list>
    /// No results: the popup says it has no statistics (DIR:834-838).
    /// </summary>
    public static JsonObject Statistic(IReadOnlyList<BaccaratRoadResult> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);

        // The family's road checks every result (a winner its points do not name is refused) before anything is counted.
        _ = BaccaratFrames.Road(newestFirst);
        var results = new JsonArray();
        foreach (var result in newestFirst)
        {
            results.Add(new JsonObject
            {
                ["rs"] = BaccaratClassicGates.WireOf(result.Winner),
                ["pair"] = Flag(result.BankerPair) + ";" + Flag(result.PlayerPair),
                ["natr"] = result.Natural ? 1 : 0,
                ["score"] = string.Create(CultureInfo.InvariantCulture, $"{result.BankerPoints};{result.PlayerPoints}"),
            });
        }

        var total = newestFirst.Count;
        var statistics = new JsonArray();
        for (var wire = 1; wire <= BaccaratClassicWire.GateCount; wire++)
        {
            var count = BaccaratClassicGates.FamilyOf(wire) switch
            {
                BaccaratWire.PlayerGate => newestFirst.Count(result => result.Winner == BaccaratWire.PlayerGate),
                BaccaratWire.BankerGate => newestFirst.Count(result => result.Winner == BaccaratWire.BankerGate),
                BaccaratWire.TieGate => newestFirst.Count(result => result.Winner == BaccaratWire.TieGate),
                BaccaratWire.PlayerPairGate => newestFirst.Count(result => result.PlayerPair),
                BaccaratWire.BankerPairGate => newestFirst.Count(result => result.BankerPair),
                var gate => throw new InvalidOperationException($"Wire gate {wire} is no gate of Baccarat ({gate})."),
            };
            statistics.Add(new JsonObject
            {
                ["tp"] = wire.ToString(CultureInfo.InvariantCulture),
                ["cWin"] = count,
                ["per"] = Percent(count, total),
            });
        }

        var streak = BaccaratFrames.Streak(newestFirst);
        return Reply(new JsonObject
        {
            ["results"] = results,
            ["statistics"] = statistics,
            ["cIdx"] = total,
            ["latestGate"] = streak is { } running ? BaccaratClassicGates.WireOf(running.Side) : 0,
            ["countLatestGate"] = streak?.Count ?? 0,
        });
    }

    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktrng_3997 (PH:167-183, 112-149; params size 1, curPage): data {resultList,
    /// curPage, totalPage}, one round a page — {gameNum, timeMilli, items [{code, value, gain}], result [{pScore, bScore,
    /// pIds, bIds}]}. 🔴 <c>code</c> is the gate's NAME (<see cref="GateNames"/>), not Kim Tài's number: HI:42 reads
    /// <c>o[t.code].name</c> and a number would throw inside the popup while it draws the row. <c>gain</c> is what the gate
    /// returned less its stake, signed — 0 for a stake given back on a tie (HI:45-55). This popup shows no commitment, so
    /// the round's MD5 and key are not written.
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<BaccaratHistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);

            // The same checks as the frames: a hand the client cannot draw is refused before the page goes out.
            _ = BaccaratFrames.CardResult(round.Reveal);
            var items = new JsonArray();
            foreach (var gate in round.Gates.Where(gate => gate.Stake > 0).OrderBy(gate => BaccaratClassicGates.WireOf(gate.Gate)))
            {
                items.Add(new JsonObject { ["code"] = NameOf(gate.Gate), ["value"] = gate.Stake, ["gain"] = gate.Net });
            }

            list.Add(new JsonObject
            {
                ["gameNum"] = BaccaratClassicFrames.GameNumber(round.GameNumber),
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

    /// <summary>The name this bundle's history popup draws a family gate by; a number that is no gate throws.</summary>
    public static string NameOf(int familyGate) =>
        familyGate >= 1 && familyGate <= BaccaratWire.GateCount
            ? GateNames[familyGate]
            : throw new ArgumentOutOfRangeException(nameof(familyGate), familyGate, "No gate of Baccarat has this number.");

    /// <summary>
    /// <c>action/3997/getTablePlayers</c>: data {currPage, totalPage, players} — NOT Kim Tài's {totalHits, players}. This
    /// bundle reads the three keys and pages by them (GW:926-953: it takes min(currPage, totalPage) and drops the answer
    /// whole when currPage is missing or 0), asking page 1 when the list opens and the next page at every scroll to the
    /// bottom (LIST:115-134). <paramref name="players"/> is the comma list the family writes its seats in
    /// (<see cref="BaccaratFrames.Seats"/>, money in hundredths): GW:111-120 parses each row with the very same
    /// _parsePlayerByStr the table frame's <c>ps</c> is parsed with, and the client itself leaves out its own row and the
    /// people it already seats (GW:936-942).
    /// </summary>
    public static JsonObject TablePlayers(int currPage, int totalPage, IEnumerable<Cc30TableSeat> players) =>
        Reply(new JsonObject
        {
            ["currPage"] = currPage,
            ["totalPage"] = totalPage,
            ["players"] = BaccaratFrames.Seats(players),
        });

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
