using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's golden frames (docs/HOP-DONG-XOC-DIA-LIVE.md §3): every name the client reads, character for character, in JSON and through
/// MessagePack (the client itself speaks JSON, XocDiaLiveStreamNetworkHandler.ts:90-92, 166-170). Every frame carries gid 306, last. Where a
/// name comes from in the client is said by each test (XocDiaLiveStreamController.ts, "VC").
/// </summary>
public sealed class XocDiaLiveFramesTests
{
    private static readonly DateTimeOffset Opened = DateTimeOffset.FromUnixTimeMilliseconds(1_762_966_626_832);

    private static readonly XocDiaLiveGateAmount[] Totals =
        [new("EVEN", 30_000), new("ODD", 0), new("RED_X4", 0), new("WHITE_X4", 5_000), new("RED_X3", 0), new("WHITE_X3", 0)];

    private static readonly XocDiaLiveTable Table = new(
        SessionId: 2_585_954,
        DealerName: "Ahhri",
        StartTime: Opened,
        CountdownSeconds: 21,
        StopBetSeconds: 3,
        Totals: Totals,
        Own: [new("EVEN", 10_000)],
        Players: 2,
        History: [new(2_585_952, "0"), new(2_585_953, "1")],
        JackpotAmount: 1_879_119_681,
        Maintain: false);

    /// <summary>VC:1132-1185 — maintain, jackpotAmount, sessionId, dealerName, coins (13), startTime, timeBetCountdown, stopBetSecond, bs, b, uC, htr.</summary>
    [Fact]
    public void A_table_spells_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":1950,"sessionId":2585954,"dealerName":"Ahhri","startTime":1762966626832,"timeBetCountdown":21,"stopBetSecond":3,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"bs":[{"eid":"EVEN","v":30000},{"eid":"ODD","v":0},{"eid":"RED_X4","v":0},{"eid":"WHITE_X4","v":5000},{"eid":"RED_X3","v":0},{"eid":"WHITE_X3","v":0}],"b":[{"eid":"EVEN","v":10000}],"uC":2,"htr":[{"resultRaw":"0","sessionId":2585952},{"resultRaw":"1","sessionId":2585953}],"jackpotAmount":1879119681,"maintain":false,"gid":306}]""",
            Json(XocDiaLiveFrames.Table(Table)));
    }

    /// <summary>The client takes <c>coins</c> only when it has at least its own 13 (VC:251, 1148-1150).</summary>
    [Fact]
    public void The_table_gives_the_client_its_thirteen_chips() => Assert.Equal(13, XocDiaLiveWire.Coins.Count);

    /// <summary>VC:524-550 — jackpotAmount, timeBetCountdown, sid, dealerName, startTime.</summary>
    [Fact]
    public void A_new_round_spells_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":1955,"sid":2585954,"timeBetCountdown":25,"dealerName":"Ahhri","startTime":1762966626832,"jackpotAmount":1879119681,"gid":306}]""",
            Json(XocDiaLiveFrames.Started(2_585_954, 25, "Ahhri", Opened, 1_879_119_681)));
    }

    /// <summary>VC:551-603 — dealerName, wns[{uid, wm, m}], betTypeResult, totalBetJackpotAmount, Jws[{uid, wM}], resultRaw, id, startTime.</summary>
    [Fact]
    public void A_result_spells_every_name_the_client_reads()
    {
        var finish = new XocDiaLiveFinish(2_585_954, "Ahhri", Opened, "3", ["ODD", "RED_X3"], new XocDiaLiveOwnWin("19009", 39_100, 1_039_100), 0, null);
        Assert.Equal(
            """[5,{"cmd":1956,"id":2585954,"resultRaw":"3","betTypeResult":"ODD,RED_X3","dealerName":"Ahhri","startTime":1762966626832,"wns":[{"uid":"19009","wm":39100,"m":1039100}],"totalBetJackpotAmount":0,"Jws":[],"gid":306}]""",
            Json(XocDiaLiveFrames.Finished(finish)));
    }

    [Fact]
    public void A_result_with_no_bet_of_the_receiver_and_a_popped_jackpot()
    {
        var finish = new XocDiaLiveFinish(7, "", Opened, "4", ["EVEN", "RED_X4"], null, 125_000, new XocDiaLiveOwnJackpot("19009", 40_000_000));
        Assert.Equal(
            """[5,{"cmd":1956,"id":7,"resultRaw":"4","betTypeResult":"EVEN,RED_X4","dealerName":"","startTime":1762966626832,"wns":[],"totalBetJackpotAmount":125000,"Jws":[{"uid":"19009","wM":40000000}],"gid":306}]""",
            Json(XocDiaLiveFrames.Finished(finish)));
    }

    /// <summary>VC:1271-1283 — bs[{eid, b}] assigned, m the balance.</summary>
    [Fact]
    public void The_receivers_bets_spell_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":1952,"bs":[{"eid":"EVEN","b":20000},{"eid":"RED_X4","b":1000}],"m":979000,"gid":306}]""",
            Json(XocDiaLiveFrames.OwnBets([new("EVEN", 20_000), new("RED_X4", 1_000)], 979_000)));
    }

    /// <summary>VC:1246-1259 — bs[{eid, v}], uC.</summary>
    [Fact]
    public void The_tables_betting_spells_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":1957,"bs":[{"eid":"EVEN","v":30000},{"eid":"ODD","v":0},{"eid":"RED_X4","v":0},{"eid":"WHITE_X4","v":5000},{"eid":"RED_X3","v":0},{"eid":"WHITE_X3","v":0}],"uC":4,"gid":306}]""",
            Json(XocDiaLiveFrames.Betting(Totals, 4)));
    }

    /// <summary>VC:958-995 and XocDiaLiveStreamBetHistoryItemView.ts:47-86 — items[{sid, et, bs[{eid, b}], wm signed, gS, rs}], count.</summary>
    [Fact]
    public void A_history_page_spells_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":1954,"items":[{"sid":2585953,"et":1762966626832,"bs":[{"eid":"ODD","b":10000}],"wm":-10000,"gS":1,"rs":"2"},{"sid":2585950,"et":1762966626832,"bs":[{"eid":"EVEN","b":5000}],"wm":0,"gS":2,"rs":""}],"count":9,"gid":306}]""",
            Json(XocDiaLiveFrames.BetHistory(
                [new(2_585_953, Opened, [new("ODD", 10_000)], -10_000, XocDiaLiveWire.SettledState, "2"), new(2_585_950, Opened, [new("EVEN", 5_000)], 0, XocDiaLiveWire.VoidedState, "")],
                9)));
    }

    /// <summary>XDLiveStreamChatController.ts:97-131 — t, dn, mgs, tA (and dN for a tip).</summary>
    [Fact]
    public void Chat_lines_spell_every_name_the_client_reads()
    {
        Same("""[5,{"cmd":1958,"t":"CHAT","dn":"An","mgs":"chẵn đi","tA":0,"gid":306}]""",
            XocDiaLiveFrames.Chat(new XocDiaLiveChatLine(XocDiaLiveWire.ChatLine, "An", "chẵn đi", null, 0)));
        Same("""[5,{"cmd":1959,"d":[{"t":"TIP","dn":"An","mgs":"","tA":10000,"dN":"Ahhri"}],"gid":306}]""",
            XocDiaLiveFrames.ChatHistory([new XocDiaLiveChatLine(XocDiaLiveWire.TipLine, "An", "", "Ahhri", 10_000)]));
    }

    /// <summary>VC:1029-1040 and XocDiaLiveStreamJackpotHistoryView.ts:97-131.</summary>
    [Fact]
    public void Tip_top_jackpots_session_maintenance_and_errors_spell_what_the_client_reads()
    {
        Assert.Equal("""[5,{"cmd":1961,"m":10000,"ba":990000,"dn":"Ahhri","gid":306}]""", Json(XocDiaLiveFrames.Tipped(10_000, 990_000, "Ahhri")));
        Assert.Equal("""[5,{"cmd":1960,"t":"BET","d":[],"gid":306}]""", Json(XocDiaLiveFrames.EmptyTop(XocDiaLiveWire.TopBets)));
        Assert.Equal(
            """[5,{"cmd":1963,"items":[{"sid":2585954,"T":1762966626832,"jackpotValue":1879119681,"jackpotResult":"4,4,4,4","wns":[{"wm":40000000,"dn":"An","bA":1000}]}],"count":1,"gid":306}]""",
            Json(XocDiaLiveFrames.JackpotHistory([new(2_585_954, Opened, 1_879_119_681, "4,4,4,4", [new("An", 40_000_000, 1_000)])], 1)));
        Same("""[5,{"cmd":1964,"jackpotAmount":1879119681,"msg":"Phiên #2585954 đã huỷ, hoàn tiền cược","m":1000000,"gid":306}]""",
            XocDiaLiveFrames.SessionInfo(1_879_119_681, XocDiaLiveWire.Words.RoundRefunded(2_585_954), 1_000_000));
        Assert.Equal("""[5,{"cmd":1967,"m":true,"gid":306}]""", Json(XocDiaLiveFrames.Maintenance(true)));
        Assert.Equal("""[5,{"cmd":1951,"gid":306}]""", Json(XocDiaLiveFrames.Unsubscribed()));
        Same("""[5,{"cmd":1,"mgs":"Cược không hợp lệ","gid":306}]""", XocDiaLiveFrames.Error(XocDiaLiveWire.Words.InvalidBet));
    }

    [Fact]
    public void No_money_off_the_javascript_safe_range_reaches_the_wire()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaLiveFrames.OwnBets([], 9_007_199_254_740_992));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaLiveFrames.OwnBets([new("EVEN", -1)], 0));
        Assert.Throws<ArgumentException>(() => XocDiaLiveFrames.Chat(new XocDiaLiveChatLine(XocDiaLiveWire.TipLine, "An", "", null, 1_000)));
    }

    [Fact]
    public void Every_frame_reads_the_same_through_messagepack_and_json()
    {
        JsonNode[] frames =
        [
            XocDiaLiveFrames.Table(Table),
            XocDiaLiveFrames.Started(1, 0, "", Opened, 0),
            XocDiaLiveFrames.Finished(new XocDiaLiveFinish(1, "", Opened, "2", ["EVEN"], new XocDiaLiveOwnWin("1", 0, 5), 0, null)),
            XocDiaLiveFrames.OwnBets(Totals, 1),
            XocDiaLiveFrames.Betting(Totals, 0),
            XocDiaLiveFrames.BetHistory([new(1, Opened, [new("ODD", 1_000)], -1_000, 1, "4")], 1),
            XocDiaLiveFrames.ChatHistory([new XocDiaLiveChatLine(XocDiaLiveWire.ChatLine, "An", "lẻ", null, 0)]),
            XocDiaLiveFrames.Tipped(1_000, 0, "Ahhri"),
            XocDiaLiveFrames.SessionInfo(0, "x", 0),
            XocDiaLiveFrames.Maintenance(false),
            XocDiaLiveFrames.Error(XocDiaLiveWire.Words.BettingStopped),
        ];

        foreach (var frame in frames)
        {
            var decoded = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), int.MaxValue);
            Assert.True(JsonNode.DeepEquals(WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue), decoded), Json(frame));
        }
    }

    private static string Json(JsonNode frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    /// <summary>Text outside ASCII leaves the JSON writer escaped (the client's JSON.parse reads it back): compare what is read.</summary>
    private static void Same(string expected, JsonNode frame)
    {
        var read = WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), read), Json(frame));
    }
}
