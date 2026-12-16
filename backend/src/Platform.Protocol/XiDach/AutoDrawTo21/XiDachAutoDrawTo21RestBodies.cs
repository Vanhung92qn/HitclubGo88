using System.Text.Json.Nodes;

namespace Platform.Protocol.XiDach.AutoDrawTo21;

/// <summary>
/// One gate in the history (HIS:288-322): <c>gateType</c> 0 the main bet, 1 the dealer's pair, 2 the player's own pair — the popup's three rows.
/// <paramref name="WinAmount"/> is what the gate won or lost, signed: the popup prints it with its sign, green, red or white (HIS:281-296).
/// </summary>
public readonly record struct XiDachAutoDrawTo21HistoryGate(int GateType, long BetAmount, long WinAmount);

/// <summary>A hand as the history draws it (HIS:326-351): its cards' codes, its score, its strength word (shown instead of the score when it has a name).</summary>
public sealed record XiDachAutoDrawTo21HistoryCards(IReadOnlyList<string> Cards, string Score, string Strength);

/// <summary>A cross bet of the player's: the other's name, the bet, what it won or lost, the other's hand.</summary>
public sealed record XiDachAutoDrawTo21HistoryCross(string DisplayName, long BetAmount, long WinAmount, XiDachAutoDrawTo21HistoryCards Target);

/// <summary>
/// One settled round of the player's, one a page: its number, when it opened, the dealer's hand, the player's own hand when it had a main bet
/// (the popup shows the cross bets alone otherwise, HIS:352-391), its gates and its cross bets.
/// </summary>
public sealed record XiDachAutoDrawTo21HistoryRound(
    long GameNumber,
    long OpensAtMilliseconds,
    XiDachAutoDrawTo21HistoryCards Dealer,
    XiDachAutoDrawTo21HistoryCards? Player,
    IReadOnlyList<XiDachAutoDrawTo21HistoryGate> Gates,
    IReadOnlyList<XiDachAutoDrawTo21HistoryCross> Crosses);

/// <summary>One line of the top winners, best first: its name, its winnings in whole coins.</summary>
public sealed record XiDachAutoDrawTo21Winner(string DisplayName, long WinAmount);

/// <summary>
/// The bodies of Xì Dách AutoDrawTo21's REST answers (docs/cong/go88/HOP-DONG-XI-DACH.md §6), each the <c>{data: …}</c> every cc30 call answers
/// with, every name as the client reads it. Money in whole coins: the popups print amounts as they come.
/// </summary>
public static class XiDachAutoDrawTo21RestBodies
{
    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktc_7994 (HIS:190-397; params size 1, curPage): data {totalPage, curPage, resultList}, each round
    /// {timeMilli, result: [{gn, betInfos, crossBetInfos, player, dealer, crossPlayers}]}. An empty list is "no history" (HIS:254-262).
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<XiDachAutoDrawTo21HistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);
            var result = new JsonObject
            {
                ["gn"] = XiDachAutoDrawTo21Frames.GameNumber(round.GameNumber),
                ["betInfos"] = new JsonArray([.. round.Gates.Select(gate => (JsonNode)new JsonObject
                {
                    ["gateType"] = gate.GateType,
                    ["betAmount"] = gate.BetAmount,
                    ["winAmount"] = gate.WinAmount,
                })]),
                ["crossBetInfos"] = new JsonArray([.. round.Crosses.Select(cross => (JsonNode)new JsonObject
                {
                    ["displayName"] = cross.DisplayName,
                    ["betAmount"] = cross.BetAmount,
                    ["winAmount"] = cross.WinAmount,
                })]),
                ["dealer"] = Cards(round.Dealer),
                ["crossPlayers"] = new JsonArray([.. round.Crosses.Select(cross =>
                {
                    var target = Cards(cross.Target);
                    target["displayName"] = cross.DisplayName;
                    return (JsonNode)target;
                })]),
            };
            if (round.Player is { } player)
            {
                result["player"] = Cards(player);
            }

            list.Add(new JsonObject
            {
                ["timeMilli"] = round.OpensAtMilliseconds,
                ["result"] = new JsonArray(result),
            });
        }

        return Reply(new JsonObject
        {
            ["totalPage"] = totalPage,
            ["curPage"] = curPage,
            ["resultList"] = list,
        });
    }

    /// <summary><c>action/7994/getTopWinnersInfo</c> (TOP:86-156; param size 10): data.winners[] of {rank, displayName, winAmount}, best first, ranked from 1.</summary>
    public static JsonObject TopWinners(IReadOnlyList<XiDachAutoDrawTo21Winner> bestFirst)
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
            });
        }

        return Reply(new JsonObject { ["winners"] = winners });
    }

    private static JsonObject Cards(XiDachAutoDrawTo21HistoryCards hand) => new()
    {
        ["cards"] = new JsonArray([.. hand.Cards.Select(code => (JsonNode)code)]),
        ["score"] = hand.Score,
        ["strength"] = hand.Strength,
    };

    private static JsonObject Reply(JsonObject data) => new() { ["data"] = data };
}
