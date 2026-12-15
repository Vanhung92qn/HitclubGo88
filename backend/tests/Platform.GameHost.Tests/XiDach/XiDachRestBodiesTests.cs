using System.Text.Json.Nodes;
using Platform.Protocol.XiDach.HoangGia;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// The bodies of Xì Hoàng Gia's REST answers, every name as the client reads it (docs/HOP-DONG-XI-HOANG-GIA.md §10): the history popup's two shapes
/// (PopupHistory3966.ts:122-265, HistoryItem3966.ts:93-171) and the top winners (PopupTopWinner3966.ts:81-126).
/// </summary>
public sealed class XiDachRestBodiesTests
{
    private static readonly XiDachHoangGiaHistoryCards Dealer = new(["9B", "6R", "4H"], "19", "POINT");

    [Fact]
    public void A_public_round_is_its_result_entry_with_the_hand_its_gates_and_its_cross_bets()
    {
        var round = new XiDachHoangGiaHistoryRound(
            Solo: false,
            GameNumber: 123,
            OpensAtMilliseconds: 1_762_400_000_000,
            Dealer,
            [new XiDachHoangGiaHistoryHand(0, new(["8B", "8C"], "16", "POINT"), "LOSE", new(0, 10_000, -10_000), [new(1, 1_000, -1_000), new(2, 1_000, 15_000)])],
            [new XiDachHoangGiaHistoryCross("Bình", 2_000, 30_000, ["MH", "MR"])]);

        var body = XiDachHoangGiaRestBodies.UserHistory([round], 1, 7);

        Assert.Equal(
            """{"data":{"curPage":1,"totalPage":7,"resultList":[{"tableType":1,"timeMilli":1762400000000,"gameNum":"#123","result":[{"dealer":{"cards":["9B","6R","4H"],"score":"19","strength":"POINT"},"player":{"cards":["8B","8C"],"score":"16","strength":"POINT","handId":0},"status":"LOSE","betInfos":[{"gateType":0,"betAmount":10000,"winAmount":-10000},{"gateType":1,"betAmount":1000,"winAmount":-1000},{"gateType":2,"betAmount":1000,"winAmount":15000}],"crossBetInfos":[{"displayName":"Bình","betAmount":2000,"winAmount":30000}],"crossPlayers":[{"cards":["MH","MR"]}]}]}]}}""",
            body.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void A_public_round_with_cross_bets_alone_has_no_player_and_no_status_so_the_popup_says_no_main_bet()
    {
        var round = new XiDachHoangGiaHistoryRound(false, 9, 0, Dealer, [], [new XiDachHoangGiaHistoryCross("An", 1_000, -1_000, ["2C", "9B"])]);

        var result = XiDachHoangGiaRestBodies.UserHistory([round], 1, 1)["data"]!["resultList"]![0]!["result"]![0]!.AsObject();

        // PH:233-237: no player ⇒ the cross bets shown and "Không Cược Tụ Chính.".
        Assert.False(result.ContainsKey("player"));
        Assert.False(result.ContainsKey("status"));
        Assert.Empty(result["betInfos"]!.AsArray());
        Assert.Equal("An", result["crossBetInfos"]![0]!["displayName"]!.GetValue<string>());
        Assert.Equal(2, result["crossPlayers"]![0]!["cards"]!.AsArray().Count);
    }

    [Fact]
    public void A_solo_round_is_its_dealer_and_its_hands_each_with_its_main_bet_and_side_bets()
    {
        var round = new XiDachHoangGiaHistoryRound(
            true,
            77,
            5,
            Dealer,
            [
                new XiDachHoangGiaHistoryHand(0, new(["AB", "KC"], "21", "BLACKJACK"), "WINx2", new(0, 10_000, 20_000), [new(1, 1_000, -1_000)]),
                new XiDachHoangGiaHistoryHand(2, new(["2C", "3R"], "5", "LOWER_POINT"), "LOSEx2", new(0, 5_000, -10_000), []),
            ],
            []);

        var item = XiDachHoangGiaRestBodies.UserHistory([round], 3, 4)["data"]!["resultList"]![0]!.AsObject();

        Assert.Equal((2, "#77", 5L), (item["tableType"]!.GetValue<int>(), item["gameNum"]!.GetValue<string>(), item["timeMilli"]!.GetValue<long>()));
        Assert.False(item.ContainsKey("result"));
        Assert.Equal("""{"cards":["9B","6R","4H"],"score":"19","strength":"POINT"}""", item["dealer"]!.ToJsonString());
        Assert.Equal(
            """[{"cards":["AB","KC"],"score":"21","strength":"BLACKJACK","handId":0,"status":"WINx2","betAmount":10000,"winAmount":20000,"sideBetInfos":[{"gateType":1,"betAmount":1000,"winAmount":-1000}]},{"cards":["2C","3R"],"score":"5","strength":"LOWER_POINT","handId":2,"status":"LOSEx2","betAmount":5000,"winAmount":-10000,"sideBetInfos":[]}]""",
            item["hands"]!.ToJsonString());
    }

    [Fact]
    public void A_public_round_never_holds_two_hands_and_a_solo_one_never_a_cross_bet()
    {
        var hand = new XiDachHoangGiaHistoryHand(0, Dealer, "WIN", new(0, 1_000, 1_000), []);
        Assert.Throws<ArgumentException>(() => XiDachHoangGiaRestBodies.UserHistory([new XiDachHoangGiaHistoryRound(false, 1, 0, Dealer, [hand, hand with { HandId = 1 }], [])], 1, 1));
        Assert.Throws<ArgumentException>(() => XiDachHoangGiaRestBodies.UserHistory([new XiDachHoangGiaHistoryRound(true, 1, 0, Dealer, [hand], [new("An", 1, 1, [])])], 1, 1));
    }

    [Fact]
    public void The_top_winners_are_ranked_from_one_best_first()
    {
        var body = XiDachHoangGiaRestBodies.TopWinners([new XiDachHoangGiaWinner("An", 50_000, "avatar_03"), new XiDachHoangGiaWinner("Bình", 20_000, "avatar_07")]);

        Assert.Equal(
            """{"data":{"winners":[{"rank":1,"displayName":"An","winAmount":50000,"avt":"avatar_03"},{"rank":2,"displayName":"Bình","winAmount":20000,"avt":"avatar_07"}]}}""",
            body.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        Assert.Empty(XiDachHoangGiaRestBodies.TopWinners([])["data"]!["winners"]!.AsArray());
    }
}
