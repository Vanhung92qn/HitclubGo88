using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Lộc Thú's golden frames (docs/HOP-DONG-BAU-CUA.md): every name the client reads, character for character in
/// JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec,
/// not produced by the encoder under test. Every frame carries gid 16, last.
/// </summary>
public sealed class BauCuaLocThuFramesTests
{
    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 904, "gid": 16}]: 904 = 0x0388 as uint16, 16 a positive fixint.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-03-88-A3-67-69-64-10", Hex(BauCuaLocThuFrames.StartGame()));
        // [5, {"cmd": 1950, "gid": 16}]: 1950 = 0x079E.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-07-9E-A3-67-69-64-10", Hex(BauCuaLocThuFrames.Subscribed()));
        // [5, {"cmd": 1, "mgs": "x", "gid": 16}]
        Assert.Equal("92-05-83-A3-63-6D-64-01-A3-6D-67-73-A1-78-A3-67-69-64-10", Hex(BauCuaLocThuFrames.Error("x")));
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_join_reads()
    {
        var frame = BauCuaLocThuFrames.JoinTableInfo(new BauCuaLocThuTable(
            BauCuaLocThuTablePhase.Betting,
            RemainingMilliseconds: 14_250,
            LastReels: new BauCuaLocThuReels(1, 3),
            Results: [new BauCuaDice(0, 0, 4), new BauCuaDice(1, 3, 5)],
            Players:
            [
                new BauCuaLocThuPlayer(42, "fakeshow", 1_250_000, "https://lab.example/a/42.png", [new BauCuaStake(0, 10_000), new BauCuaStake(5, 5_000)]),
                new BauCuaLocThuPlayer(44, "othershow", 9_000_000, "https://lab.example/a/44.png", []),
            ],
            HiddenPlayers: 7));

        AssertBothCodecs(
            """[5,{"cmd":202,"gS":4,"rmT":14250,"dices":[1,3],"ps":["""
            + """{"uid":"42","dn":"fakeshow","m":1250000,"a":"https://lab.example/a/42.png","b":[{"eid":0,"v":10000},{"eid":5,"v":5000}]},"""
            + """{"uid":"44","dn":"othershow","m":9000000,"a":"https://lab.example/a/44.png","b":[]}],"gr":["0,0,4","1,3,5"],"ruc":7,"coins":["""
            + """1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"gid":16}]""",
            frame);
    }

    [Fact]
    public void A_rejoin_carries_the_result_on_the_table_without_results_the_socket_was_given()
    {
        // The client appends gr to its soi cầu and never clears it: a socket that has every result gets none again. Its slot
        // machine stops on the last round's two reels.
        var frame = BauCuaLocThuFrames.JoinTableInfo(new BauCuaLocThuTable(BauCuaLocThuTablePhase.Waiting, 0, new BauCuaLocThuReels(2, 2), [], [], 0));

        Assert.StartsWith("""[5,{"cmd":202,"gS":1,"rmT":0,"dices":[2,2],"ps":[],"gr":[],""", Json(frame), StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_before_any_result_still_carries_every_list_the_client_reads_unchecked()
    {
        var frame = BauCuaLocThuFrames.JoinTableInfo(new BauCuaLocThuTable(BauCuaLocThuTablePhase.Waiting, 0, null, [], [], 0));

        Assert.Equal(
            """[5,{"cmd":202,"gS":1,"rmT":0,"dices":[],"ps":[],"gr":[],"ruc":0,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"gid":16}]""",
            Json(frame));
    }

    [Fact]
    public void Others_bet_tells_all_six_totals_and_the_chips_put_down_since()
    {
        var frame = BauCuaLocThuFrames.OthersBet(
            [10_000, 0, 0, 25_000, 0, 1_000],
            [new BauCuaLocThuPlayerBets(44, "othershow", 8_975_000, [new BauCuaStake(3, 25_000)])]);

        AssertBothCodecs(
            """[5,{"cmd":901,"ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":25000},{"eid":4,"v":0},{"eid":5,"v":1000}],"ps":["""
            + """{"uid":"44","dn":"othershow","m":8975000,"b":[{"eid":3,"v":25000}]}],"gid":16}]""",
            frame);
        Assert.Throws<ArgumentException>(() => BauCuaLocThuFrames.OthersBet([1, 2, 3], []));
    }

    [Fact]
    public void Finish_game_shows_the_three_dice_and_the_slot_machines_two_reels()
    {
        AssertBothCodecs(
            """[5,{"cmd":907,"rt":{"d1":2,"d2":2,"d3":5},"dice":{"d1":0,"d2":4},"gid":16}]""",
            BauCuaLocThuFrames.FinishGame(new BauCuaDice(2, 2, 5), new BauCuaLocThuReels(0, 4)));
    }

    [Fact]
    public void Pay_money_pays_by_display_name_and_flies_the_chips_back_by_uid()
    {
        var frame = BauCuaLocThuFrames.PayMoney(
            [new BauCuaLocThuPayee("fakeshow", 1_270_000, 30_000), new BauCuaLocThuPayee("othershow", 8_975_000, 0)],
            [new BauCuaLocThuWinningGate(0, [42]), new BauCuaLocThuWinningGate(2, [])]);

        AssertBothCodecs(
            """[5,{"cmd":908,"ps":[{"dn":"fakeshow","m":1270000,"wm":30000},{"dn":"othershow","m":8975000,"wm":0}],"ew":["""
            + """{"eid":0,"wns":["42"]},{"eid":2,"wns":[]}],"gid":16}]""",
            frame);
    }

    [Fact]
    public void A_bet_taken_answers_its_gate_chip_gold_and_the_gates_total()
    {
        AssertBothCodecs(
            """[5,{"cmd":900,"eid":3,"b":5000,"m":995000,"teb":30000,"gid":16}]""",
            BauCuaLocThuFrames.SelfBet(3, 5_000, 995_000, 30_000));
        AssertBothCodecs(
            """[5,{"cmd":1953,"m":970000,"bs":[{"eid":0,"b":20000},{"eid":4,"b":10000}],"gid":16}]""",
            BauCuaLocThuFrames.BetMulti(970_000, [new BauCuaStake(0, 20_000), new BauCuaStake(4, 10_000)]));
    }

    [Fact]
    public void A_bet_history_item_spells_every_name_the_popup_reads()
    {
        var frame = BauCuaLocThuFrames.BetHistory(
            [new BauCuaLocThuHistoryItem(1201, 1_760_500_000_000, [new BauCuaStake(1, 10_000), new BauCuaStake(4, 2_000)], -2_000, new BauCuaDice(1, 0, 5))],
            count: 37);

        AssertBothCodecs(
            """[5,{"cmd":1954,"items":[{"sid":1201,"et":1760500000000,"bs":[{"eid":1,"v":10000},{"eid":4,"v":2000}],"wm":-2000,"gS":1,"rs":"1,0,5","st":1}],"count":37,"gid":16}]""",
            frame);
        Assert.Equal("""[5,{"cmd":1954,"items":[],"count":0,"gid":16}]""", Json(BauCuaLocThuFrames.BetHistory([], 0)));
    }

    [Fact]
    public void The_top_spells_dN_with_a_capital_N()
    {
        AssertBothCodecs(
            """[5,{"cmd":1960,"d":[{"r":1,"dN":"fakeshow","m":4500000},{"r":2,"dN":"othershow","m":120000}],"gid":16}]""",
            BauCuaLocThuFrames.Top([new BauCuaLocThuRank(1, "fakeshow", 4_500_000), new BauCuaLocThuRank(2, "othershow", 120_000)]));
    }

    [Fact]
    public void A_player_joining_carries_what_the_client_lists_it_by_and_one_leaving_its_uid_alone()
    {
        AssertBothCodecs(
            """[5,{"cmd":200,"t":1,"p":{"uid":"20001","dn":"guest1","m":2500000,"a":"https://lab.example/a/20001.png"},"gid":16}]""",
            BauCuaLocThuFrames.PlayerJoined(20_001, "guest1", 2_500_000, "https://lab.example/a/20001.png"));
        AssertBothCodecs("""[5,{"cmd":200,"t":2,"p":{"uid":"20001"},"gid":16}]""", BauCuaLocThuFrames.PlayerLeft(20_001));
    }

    [Fact]
    public void A_chat_line_is_told_under_its_writers_uid()
    {
        AssertBothCodecs("""[5,{"cmd":102,"uid":"42","mgs":"e_3","gid":16}]""", BauCuaLocThuFrames.Chat(42, "e_3"));
        Assert.Throws<ArgumentException>(() => BauCuaLocThuFrames.Chat(42, ""));
    }

    [Fact]
    public void The_jackpot_history_is_answered_empty_and_money_is_refreshed_with_both_balances()
    {
        Assert.Equal("""[5,{"cmd":1963,"items":[],"count":0,"gid":16}]""", Json(BauCuaLocThuFrames.NoJackpotHistory()));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":1000,"safe":0},"gid":16}]""", Json(BauCuaLocThuFrames.RefreshMoney(1_000, 0)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void A_gate_outside_the_six_animals_is_never_written(int gate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaLocThuFrames.FinishGame(new BauCuaDice(0, gate, 0), new BauCuaLocThuReels(0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaLocThuFrames.FinishGame(new BauCuaDice(0, 0, 0), new BauCuaLocThuReels(0, gate)));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaLocThuFrames.SelfBet(gate, 1_000, 0, 1_000));
    }

    [Fact]
    public void A_chip_is_positive_and_a_total_or_a_return_never_negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaLocThuFrames.SelfBet(0, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaLocThuFrames.OthersBet([0, 0, 0, 0, 0, -1], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaLocThuFrames.PayMoney([new BauCuaLocThuPayee("x", 0, -1)], []));
    }

    /// <summary>A frame of the SERVER's: read back with a server frame's limit, not a client's (WireCodec.MaxNodes is 64).</summary>
    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
