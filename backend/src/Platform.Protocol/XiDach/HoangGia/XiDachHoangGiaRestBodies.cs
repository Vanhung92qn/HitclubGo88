using System.Text.Json.Nodes;

namespace Platform.Protocol.XiDach.HoangGia;

/// <summary>
/// One gate of a hand in the history: <c>gateType</c> 0 the main bet ("TỤ CHÍNH"), 1 the dealer's pair ("CÁI ĐÔI"), 2 the hand's pair ("CON ĐÔI") —
/// the popup's rows by its titles and its <c>txtBet</c> order (PopupHistory3966.prefab: Common-HistoryItem and Common-HistoryItem-Main).
/// <paramref name="WinAmount"/> is what the gate won or lost, signed: the popup prints it with its sign, green, red or white (HI:156-171).
/// </summary>
public readonly record struct XiDachHoangGiaHistoryGate(int GateType, long BetAmount, long WinAmount);

/// <summary>A hand as the history draws it (CardContainerItem3966.ts:62-104): its cards' codes, its score, its strength word (CFG:217-226).</summary>
public sealed record XiDachHoangGiaHistoryCards(IReadOnlyList<string> Cards, string Score, string Strength);

/// <summary>
/// One of the player's hands: 0 the middle, 1 the left, 2 the right (a public table's is 0); its result word (<see cref="XiDachHoangGiaRestBodies.HistoryWin"/>…);
/// its main bet and its side bets (the dealer's pair on hand 0 only).
/// </summary>
public sealed record XiDachHoangGiaHistoryHand(int HandId, XiDachHoangGiaHistoryCards Cards, string Status, XiDachHoangGiaHistoryGate Main, IReadOnlyList<XiDachHoangGiaHistoryGate> SideBets);

/// <summary>A cross bet of the player's on another player's pair: the other's name, the bet, what it won or lost, the other's cards.</summary>
public sealed record XiDachHoangGiaHistoryCross(string DisplayName, long BetAmount, long WinAmount, IReadOnlyList<string> TargetCards);

/// <summary>
/// One settled round of the player's, as the history popup shows it, one round a page: its table's kind, its number, when it opened, the dealer's
/// hand, the player's hands with a main bet (at most one at a public table) and its cross bets (a public table's only).
/// </summary>
public sealed record XiDachHoangGiaHistoryRound(
    bool Solo,
    long GameNumber,
    long OpensAtMilliseconds,
    XiDachHoangGiaHistoryCards Dealer,
    IReadOnlyList<XiDachHoangGiaHistoryHand> Hands,
    IReadOnlyList<XiDachHoangGiaHistoryCross> Crosses);

/// <summary>One line of the top winners, best first: its name, its winnings in whole coins, its avatar ("avatar_NN").</summary>
public sealed record XiDachHoangGiaWinner(string DisplayName, long WinAmount, string Avatar);

/// <summary>
/// The bodies of Xì Hoàng Gia's REST answers under API_URL (docs/HOP-DONG-XI-HOANG-GIA.md §10), each the <c>{data: …}</c> every cc30 call answers
/// with, every name as the client reads it. Money is in WHOLE coins here: the popups print amounts as they come. Client sources (X =
/// cc30-xi-hoang-gia-3966/_restored_scripts): PH = X/r008/PopupHistory3966.ts, HI = X/r008/HistoryItem3966.ts, PTW = X/r008/PopupTopWinner3966.ts,
/// CFG = X/r000/Config3966.ts.
/// </summary>
public static class XiDachHoangGiaRestBodies
{
    /// <summary>The history's result words (CFG:227-233 CARD_RESULT): the popup's only reader of them (HI:117) lights the winner's frame on WIN or LOSE.</summary>
    public const string HistoryWinDouble = "WINx2";

    public const string HistoryWin = "WIN";

    public const string HistoryTie = "TIE";

    public const string HistoryLose = "LOSE";

    public const string HistoryLoseDouble = "LOSEx2";

    /// <summary>CFG:421-424 HISTORY_TABLE_TYPE.</summary>
    public const int PublicTable = 1;

    public const int SoloTable = 2;

    /// <summary>
    /// <c>history/getUserHistory</c> of gameId ktrng_3966 (PH:122-265; params size 1, curPage, type 1): data {curPage, totalPage, resultList}, one
    /// round a page, each {tableType, timeMilli, gameNum} and —
    /// <list type="bullet">
    /// <item>a public table's: <c>result[0]</c> = {dealer, player, status, betInfos, crossBetInfos, crossPlayers} (PH:190-201). Without a main bet
    ///   there is no player: the popup shows the cross bets and "Không Cược Tụ Chính." (PH:233-237).</item>
    /// <item>a solo table's: dealer and <c>hands</c> [{handId, cards, score, strength, status, betAmount, winAmount, sideBetInfos}] — the popup adds
    ///   the main bet to the side bets as gateType 0 itself (PH:203-221).</item>
    /// </list>
    /// </summary>
    public static JsonObject UserHistory(IReadOnlyList<XiDachHoangGiaHistoryRound> rounds, int curPage, int totalPage)
    {
        ArgumentNullException.ThrowIfNull(rounds);
        var list = new JsonArray();
        foreach (var round in rounds)
        {
            ArgumentNullException.ThrowIfNull(round);
            if (!round.Solo && (round.Hands.Count > 1 || round.Hands.Any(hand => hand.HandId != 0)))
            {
                throw new ArgumentException("A public table's round has at most one hand of the player's, hand 0.", nameof(rounds));
            }

            if (round.Solo && round.Crosses.Count > 0)
            {
                throw new ArgumentException("A solo table has no cross bet.", nameof(rounds));
            }

            var item = new JsonObject
            {
                ["tableType"] = round.Solo ? SoloTable : PublicTable,
                ["timeMilli"] = round.OpensAtMilliseconds,
                ["gameNum"] = XiDachHoangGiaFrames.GameNumber(round.GameNumber),
            };
            if (round.Solo)
            {
                item["dealer"] = Cards(round.Dealer);
                item["hands"] = new JsonArray([.. round.Hands.Select(SoloHand)]);
            }
            else
            {
                var result = new JsonObject { ["dealer"] = Cards(round.Dealer) };
                var betInfos = new JsonArray();
                if (round.Hands.SingleOrDefault() is { } hand)
                {
                    var player = Cards(hand.Cards);
                    player["handId"] = hand.HandId;
                    result["player"] = player;
                    result["status"] = hand.Status;
                    betInfos.Add(Gate(hand.Main));
                    foreach (var side in hand.SideBets)
                    {
                        betInfos.Add(Gate(side));
                    }
                }

                result["betInfos"] = betInfos;
                result["crossBetInfos"] = new JsonArray([.. round.Crosses.Select(cross => (JsonNode)new JsonObject
                {
                    ["displayName"] = cross.DisplayName,
                    ["betAmount"] = cross.BetAmount,
                    ["winAmount"] = cross.WinAmount,
                })]);
                result["crossPlayers"] = new JsonArray([.. round.Crosses.Select(cross => (JsonNode)new JsonObject { ["cards"] = Codes(cross.TargetCards) })]);
                item["result"] = new JsonArray(result);
            }

            list.Add(item);
        }

        return Reply(new JsonObject
        {
            ["curPage"] = curPage,
            ["totalPage"] = totalPage,
            ["resultList"] = list,
        });
    }

    /// <summary>
    /// <c>action/3966/getTopWinnersInfo</c> (PTW:81-126; params size 100 when it opens, 10 when it refreshes): data.winners[] of {rank, displayName,
    /// winAmount, avt}, best first, ranked from 1 — the first three on the podium (NUM_RANK.TOP), the rest listed.
    /// </summary>
    public static JsonObject TopWinners(IReadOnlyList<XiDachHoangGiaWinner> bestFirst)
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

    private static JsonNode SoloHand(XiDachHoangGiaHistoryHand hand)
    {
        var node = Cards(hand.Cards);
        node["handId"] = hand.HandId;
        node["status"] = hand.Status;
        node["betAmount"] = hand.Main.BetAmount;
        node["winAmount"] = hand.Main.WinAmount;
        node["sideBetInfos"] = new JsonArray([.. hand.SideBets.Select(Gate)]);
        return node;
    }

    private static JsonObject Cards(XiDachHoangGiaHistoryCards hand) => new()
    {
        ["cards"] = Codes(hand.Cards),
        ["score"] = hand.Score,
        ["strength"] = hand.Strength,
    };

    private static JsonArray Codes(IReadOnlyList<string> codes) => new([.. codes.Select(code => (JsonNode)code)]);

    private static JsonNode Gate(XiDachHoangGiaHistoryGate gate) => new JsonObject
    {
        ["gateType"] = gate.GateType,
        ["betAmount"] = gate.BetAmount,
        ["winAmount"] = gate.WinAmount,
    };

    private static JsonObject Reply(JsonObject data) => new() { ["data"] = data };
}
