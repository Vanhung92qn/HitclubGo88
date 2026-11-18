using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's golden frames (docs/HOP-DONG-TAI-XIU-LIVE.md §3): every name the client reads, character for character, in JSON and through
/// MessagePack. The client itself speaks JSON only (TaiXiuLiveStreamNetwordHandler.ts:118, 139). Every frame carries gid 305, last.
/// </summary>
public sealed class TaiXiuLiveFramesTests
{
    private static readonly DateTimeOffset Opened = DateTimeOffset.FromUnixTimeMilliseconds(1_778_137_746_026);

    private static readonly DateTimeOffset Earlier = DateTimeOffset.FromUnixTimeMilliseconds(1_778_137_688_000);

    private static readonly TaiXiuLiveGateTotal[] Gates =
        [new("BIG", 67_430_000, 83), new("SMALL", 34_111_000, 81), new("EVEN", 0, 0), new("ODD", 21_814_000, 41)];

    [Fact]
    public void A_table_spells_every_name_the_client_reads_and_its_thirteen_chips()
    {
        var table = new TaiXiuLiveTable(
            SessionId: 2_292_620,
            DealerName: "Alee",
            StartTime: Opened,
            CountdownSeconds: 21,
            StopBetSeconds: 3,
            Gates: Gates,
            Own: [new("BIG", 50_000)],
            History: [new("112", 2_292_618, Earlier), new("356", 2_292_619, Opened)],
            JackpotAmount: 804_343_530,
            Maintenance: false);

        Assert.Equal(
            """[5,{"cmd":1950,"sessionId":2292620,"dealerName":"Alee","startTime":1778137746026,"timeBetCountdown":21,"stopBetSecond":3,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"bs":[{"eid":"BIG","v":67430000,"uC":83},{"eid":"SMALL","v":34111000,"uC":81},{"eid":"EVEN","v":0,"uC":0},{"eid":"ODD","v":21814000,"uC":41}],"b":[{"eid":"BIG","v":50000}],"htr":[{"resultRaw":"112","sessionId":2292618,"st":1778137688000},{"resultRaw":"356","sessionId":2292619,"st":1778137746026}],"maintain":false,"jackpotAmount":804343530,"gid":305}]""",
            Json(TaiXiuLiveFrames.Table(table)));
    }

    [Fact]
    public void A_table_without_a_known_meter_leaves_it_out_and_one_of_exactly_a_hundred_results_cannot_be_made()
    {
        var table = new TaiXiuLiveTable(1, null, Opened, 0, 3, Gates, [], [], null, false);

        Assert.DoesNotContain("jackpotAmount", Json(TaiXiuLiveFrames.Table(table)), StringComparison.Ordinal);
        Assert.Contains("\"dealerName\":\"\"", Json(TaiXiuLiveFrames.Table(table)), StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => TaiXiuLiveFrames.Table(table with
        {
            History = [.. Enumerable.Range(1, 100).Select(i => new TaiXiuLiveHistoryResult("123", i, Opened))],
        }));
    }

    [Fact]
    public void A_new_round_always_carries_its_meter()
    {
        Assert.Equal(
            """[5,{"cmd":1955,"sessionId":2273066,"startTime":1778137746026,"timeBetCountdown":34,"dealerName":"Juni","jackpotAmount":0,"gid":305}]""",
            Json(TaiXiuLiveFrames.StartGame(2_273_066, Opened, 34, "Juni", 0)));
    }

    [Fact]
    public void A_bet_answer_names_the_gates_held_as_b_and_the_gold()
    {
        Assert.Equal(
            """[5,{"cmd":1952,"bs":[{"eid":"BIG","b":15000},{"eid":"ODD","b":5000}],"m":985000,"gid":305}]""",
            Json(TaiXiuLiveFrames.Bet([new("BIG", 15_000), new("ODD", 5_000)], 985_000)));
        Assert.Throws<ArgumentException>(() => TaiXiuLiveFrames.Bet([new("BIG", 15_000), new("SMALL", 0)], 985_000));
    }

    [Fact]
    public void The_totals_tell_each_gate_its_money_and_its_bettors()
    {
        Assert.Equal(
            """[5,{"cmd":1957,"bs":[{"eid":"BIG","v":67430000,"uC":83},{"eid":"SMALL","v":34111000,"uC":81},{"eid":"EVEN","v":0,"uC":0},{"eid":"ODD","v":21814000,"uC":41}],"gid":305}]""",
            Json(TaiXiuLiveFrames.BetInfo(Gates)));
    }

    [Fact]
    public void A_result_tells_the_receiver_its_own_line_only()
    {
        var finish = new TaiXiuLiveFinish(
            SessionId: 2_273_066,
            ResultRaw: "114",
            DealerName: "Juni",
            StartTime: Opened,
            WinningEids: ["SMALL", "EVEN"],
            JackpotPopped: 0,
            Own: new TaiXiuLiveWin(42, 19_800, 1_009_800),
            OwnJackpot: null);

        Assert.Equal(
            """[5,{"cmd":1956,"sessionId":2273066,"startTime":1778137746026,"dealerName":"Juni","resultRaw":"114","betTypeResult":"SMALL,EVEN","wns":[{"uid":"42","wm":19800,"m":1009800}],"totalBetJackpotAmount":0,"Jws":[],"gid":305}]""",
            Json(TaiXiuLiveFrames.Finish(finish)));
        Assert.Contains(
            "\"wns\":[],",
            Json(TaiXiuLiveFrames.Finish(finish with { Own = null })),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_popped_round_tells_the_jackpot_and_the_receivers_share()
    {
        var finish = new TaiXiuLiveFinish(9, "444", "Juni", Opened, ["BIG", "EVEN"], 2_073_073_140, new TaiXiuLiveWin(42, 19_800, 3_000_000), new TaiXiuLiveJackpotWin(42, 1_990_000));

        Assert.Contains(
            "\"totalBetJackpotAmount\":2073073140,\"Jws\":[{\"uid\":\"42\",\"wm\":1990000}]",
            Json(TaiXiuLiveFrames.Finish(finish)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_refund_notice_carries_the_gold_and_the_meter()
    {
        Same(
            """[5,{"cmd":1964,"msg":"Phiên #9 đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.","m":1000000,"jackpotAmount":0,"gid":305}]""",
            TaiXiuLiveFrames.SessionInfo("Phiên #9 đã bị huỷ do sự cố. Tiền cược đã được hoàn lại.", 1_000_000, 0));
    }

    [Fact]
    public void The_room_count_and_the_maintenance_screen()
    {
        Assert.Equal("""[5,{"cmd":1967,"m":false,"uC":163,"gid":305}]""", Json(TaiXiuLiveFrames.UserCount(false, 163)));
    }

    [Fact]
    public void A_bet_history_page_tells_each_round_as_the_item_reads_it()
    {
        var items = new TaiXiuLiveHistoryItem[]
        {
            new(2_292_621, "116", Refunded: false, Opened, Net: -1_000, [new("BIG", 1_000)]),
            new(2_292_620, null, Refunded: true, Earlier, Net: 0, [new("SMALL", 2_000), new("EVEN", 3_000)]),
        };

        Assert.Equal(
            """[5,{"cmd":1954,"items":[{"rs":"116","sid":2292621,"gS":1,"et":1778137746026,"wm":-1000,"bs":[{"eid":"BIG","b":1000}]},{"sid":2292620,"gS":2,"et":1778137688000,"wm":0,"bs":[{"eid":"SMALL","b":2000},{"eid":"EVEN","b":3000}]}],"count":7,"gid":305}]""",
            Json(TaiXiuLiveFrames.BetHistory(items, 7)));
    }

    [Fact]
    public void Chat_lines_are_a_players_a_tip_or_the_systems_with_no_name()
    {
        Same(
            """[5,{"cmd":1959,"d":[{"t":"CHAT","dn":"An","mgs":"tài nha"},{"t":"TIP","dn":"An","mgs":"","dN":"Juni","tA":10000}],"gid":305}]""",
            TaiXiuLiveFrames.ChatHistory([new("An", "tài nha"), new("An", "", new TaiXiuLiveTip("Juni", 10_000))]));
        Same(
            """[5,{"t":"CHAT","mgs":"Chat đang tạm đóng.","cmd":1958,"gid":305}]""",
            TaiXiuLiveFrames.Chat(new TaiXiuLiveChatLine(null, "Chat đang tạm đóng.")));
        Assert.DoesNotContain("\"dn\"", Json(TaiXiuLiveFrames.Chat(new TaiXiuLiveChatLine(null, "x"))), StringComparison.Ordinal);
    }

    [Fact]
    public void The_boards_and_the_jackpot_history_come_well_formed_and_empty()
    {
        Assert.Equal("""[5,{"cmd":1960,"t":"TIP","d":[],"gid":305}]""", Json(TaiXiuLiveFrames.Top("TIP")));
        Assert.Equal("""[5,{"cmd":1963,"items":[],"count":0,"gid":305}]""", Json(TaiXiuLiveFrames.JackpotHistory()));
    }

    /// <summary>The tip board's rows as the rank view reads them (TaiXiuLiveStreamTipRankView.ts:37-47): <c>r</c>, <c>dN</c>, <c>m</c>.</summary>
    [Fact]
    public void A_board_names_each_row_r_dN_and_m()
    {
        Assert.Equal(
            """[5,{"cmd":1960,"t":"TIP","d":[{"r":1,"dN":"a","m":10000000},{"r":2,"dN":"b","m":1000}],"gid":305}]""",
            Json(TaiXiuLiveFrames.Top("TIP", [new TaiXiuLiveTopRow(1, "a", 10_000_000), new TaiXiuLiveTopRow(2, "b", 1_000)])));
    }

    /// <summary>A tip's answer as onTXLiveSendTip reads it (TaiXiuLiveStreamController.ts:690-696): <c>m</c>, <c>ba</c>, <c>dn</c>.</summary>
    [Fact]
    public void A_tip_answer_carries_its_amount_the_gold_left_and_the_dealer()
    {
        Assert.Equal("""[5,{"cmd":1961,"m":10000,"ba":9990000,"dn":"Lan","gid":305}]""", Json(TaiXiuLiveFrames.Tip(10_000, 9_990_000, "Lan")));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuLiveFrames.Tip(10_000, -1, "Lan"));
    }

    /// <summary>
    /// The jackpot's history as TaiXiuLiveStreamJackpotHistoryView reads it (:98-141): each pop's <c>jackpotValue</c>, <c>T</c>, <c>jackpotResult</c>
    /// (the mini slot's faces, split on ","), <c>sid</c>, and its shares <c>{wm, dn, bA}</c>; <c>count</c> for the pages.
    /// </summary>
    [Fact]
    public void A_jackpot_history_lists_each_pop_with_its_shares()
    {
        var at = new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
        Same(
            $$"""[5,{"cmd":1963,"items":[{"jackpotValue":10000000,"T":{{at.ToUnixTimeMilliseconds()}},"jackpotResult":"3,3,3,3,3","sid":9,"wns":[{"wm":2000000,"dn":"an","bA":11000},{"wm":8000000,"dn":"khách","bA":44000}]}],"count":3,"gid":305}]""",
            TaiXiuLiveFrames.JackpotHistory(
                [new TaiXiuLiveJackpotPopShown(10_000_000, at, "3,3,3,3,3", 9, [new("an", 2_000_000, 11_000), new("khách", 8_000_000, 44_000)])], 3));
    }

    /// <summary>A popped round's result (TXC:590-603): <c>totalBetJackpotAmount</c> above 0 plays the pop; <c>Jws</c> the receiver's share alone.</summary>
    [Fact]
    public void A_popped_rounds_result_carries_the_amount_and_the_receivers_share()
    {
        var finish = new TaiXiuLiveFinish(9, "333", "Lan", new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero), ["SMALL", "ODD"], 10_000_000,
            new TaiXiuLiveWin(7, 21_780, 9_000_000), new TaiXiuLiveJackpotWin(7, 2_000_000));
        var frame = TaiXiuLiveFrames.Finish(finish);
        Assert.Equal(10_000_000, frame[1]!["totalBetJackpotAmount"]!.GetValue<long>());
        Assert.Equal("""[{"uid":"7","wm":2000000}]""", frame[1]!["Jws"]!.ToJsonString());
        Assert.Equal("[]", TaiXiuLiveFrames.Finish(finish with { Own = null, OwnJackpot = null })[1]!["Jws"]!.ToJsonString());
    }

    [Fact]
    public void Analytics_tell_a_known_rounds_head_and_dice_with_four_empty_lists_and_an_unknown_one_as_no_result()
    {
        Assert.Equal(
            """[5,{"cmd":1965,"sid":2292619,"st":1778137746026,"rs":"356","htr":[{"bs":[]},{"bs":[]},{"bs":[]},{"bs":[]}],"gid":305}]""",
            Json(TaiXiuLiveFrames.Analytics(2_292_619, new TaiXiuLiveHistoryResult("356", 2_292_619, Opened))));
        Assert.Equal("""[5,{"cmd":1965,"sid":1,"rs":null,"gid":305}]""", Json(TaiXiuLiveFrames.Analytics(1, null)));
    }

    /// <summary>
    /// A round's bets in 1965's four lists, Tài, Xỉu, Chẵn, Lẻ (the view reads htr[0] to htr[3]): each <c>{m, dn, st}</c>, its time in milliseconds;
    /// any other count of lists is a frame the view would throw on, refused here.
    /// </summary>
    [Fact]
    public void Analytics_list_a_rounds_bets_gate_by_gate_with_their_names_and_times()
    {
        var round = new TaiXiuLiveHistoryResult("356", 2_292_619, Opened);
        IReadOnlyList<IReadOnlyList<TaiXiuLiveAnalyticsBet>> bets =
        [
            [new(10_000, "Lan", Opened.AddSeconds(3)), new(500_000, "guest7", Opened.AddSeconds(5))],
            [],
            [new(1_000, "Minh", Opened.AddSeconds(4))],
            [],
        ];
        Assert.Equal(
            """[5,{"cmd":1965,"sid":2292619,"st":1778137746026,"rs":"356","htr":[{"bs":[{"m":10000,"dn":"Lan","st":1778137749026},{"m":500000,"dn":"guest7","st":1778137751026}]},{"bs":[]},{"bs":[{"m":1000,"dn":"Minh","st":1778137750026}]},{"bs":[]}],"gid":305}]""",
            Json(TaiXiuLiveFrames.Analytics(2_292_619, round, bets)));
        Assert.Throws<ArgumentException>(() => TaiXiuLiveFrames.Analytics(2_292_619, round, [[], [], []]));
    }

    [Fact]
    public void An_error_is_the_toast_the_client_shows()
    {
        Same("""[5,{"cmd":1,"mgs":"Đã hết thời gian đặt cược.","gid":305}]""", TaiXiuLiveFrames.Error("Đã hết thời gian đặt cược."));
    }

    [Fact]
    public void The_wire_names_the_four_gates_and_nothing_else()
    {
        Assert.Equal(["BIG", "SMALL", "EVEN", "ODD"], TaiXiuLiveWire.Eids);
        Assert.Equal((short?)1, TaiXiuLiveWire.GateOf("BIG"));
        Assert.Equal((short?)4, TaiXiuLiveWire.GateOf("ODD"));
        Assert.Null(TaiXiuLiveWire.GateOf("big"));
        Assert.Null(TaiXiuLiveWire.GateOf(null));
        Assert.Equal("EVEN", TaiXiuLiveWire.EidOf(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuLiveWire.EidOf(5));
    }

    [Fact]
    public void Every_frame_reads_the_same_through_MessagePack()
    {
        var frames = new[]
        {
            TaiXiuLiveFrames.Table(new TaiXiuLiveTable(1, "Juni", Opened, 3, 3, Gates, [new("BIG", 1_000)], [new("111", 1, Earlier)], 5, true)),
            TaiXiuLiveFrames.StartGame(2, Opened, 35, "Juni", 9_007_199_254_740_991),
            TaiXiuLiveFrames.Bet([new("SMALL", 1_000)], 0),
            TaiXiuLiveFrames.BetInfo(Gates),
            TaiXiuLiveFrames.Finish(new TaiXiuLiveFinish(2, "666", null, Opened, ["BIG", "EVEN"], 0, null, null)),
            TaiXiuLiveFrames.SessionInfo("x", 1, 1),
            TaiXiuLiveFrames.UserCount(true, 0),
            TaiXiuLiveFrames.BetHistory([new(1, "123", false, Opened, -5, [new("ODD", 5)])], 1),
            TaiXiuLiveFrames.ChatHistory([new(null, "a")]),
            TaiXiuLiveFrames.Top("BET"),
            TaiXiuLiveFrames.Top("TIP", [new TaiXiuLiveTopRow(1, "Lan", 500_000)]),
            TaiXiuLiveFrames.Tip(10_000, 1_000_000, "Lan"),
            TaiXiuLiveFrames.JackpotHistory(),
            TaiXiuLiveFrames.Analytics(1, null),
            TaiXiuLiveFrames.Error("e"),
        };

        foreach (var frame in frames)
        {
            var decoded = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), int.MaxValue);
            Assert.True(JsonNode.DeepEquals(WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue), decoded), Json(frame));
        }
    }

    private static string Json(JsonNode frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    /// <summary>
    /// The frame as the client parses it equals <paramref name="expected"/>, names and values: for frames with Vietnamese words, which the
    /// JSON writer escapes (<c>ê</c>) and the client's JSON.parse reads back.
    /// </summary>
    private static void Same(string expected, JsonNode frame) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue)), Json(frame));
}
