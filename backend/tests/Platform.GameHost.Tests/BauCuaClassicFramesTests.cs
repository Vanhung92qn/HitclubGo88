using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Classic's golden frames (docs/HOP-DONG-BAU-CUA.md §9): every name the client reads, character for character in
/// JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec,
/// not produced by the encoder under test. No frame carries a gid: the socket is the game's own.
/// </summary>
public sealed class BauCuaClassicFramesTests
{
    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 1100}]: 1100 = 0x044C as uint16.
        Assert.Equal("92-05-81-A3-63-6D-64-CD-04-4C", Hex(BauCuaClassicFrames.StartGame()));
        // [5, {"cmd": 1, "mgs": "x"}]
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(BauCuaClassicFrames.Error("x")));
    }

    [Fact]
    public void Quick_play_answers_the_one_room_of_the_game_in_the_house_range()
    {
        // HOP-DONG-PHONG-NHA §2: 2.1e9 + 12 × 10,000 + 0 — inside int32, as every rid the client has ever run with.
        Assert.Equal(2_100_000_000 + (12 * 10_000), BauCuaClassicWire.RoomId);
        Assert.True(BauCuaClassicWire.RoomId <= int.MaxValue);

        AssertBothCodecs(
            """[5,{"cmd":307,"ri":{"rid":2100120000,"sid":0,"gid":12,"b":1000,"Mu":8}}]""",
            BauCuaClassicFrames.RoomFound(serverId: 0));
    }

    [Fact]
    public void A_room_while_betting_spells_every_name_the_join_reads()
    {
        var frame = BauCuaClassicFrames.JoinTableInfo(new BauCuaClassicTable(
            BauCuaClassicPhase.Betting,
            RemainingMilliseconds: 14_250,
            Results: [new BauCuaDice(0, 0, 4), new BauCuaDice(1, 3, 5)],
            Players:
            [
                new BauCuaClassicPlayer(42, "fakeshow", 1_250_000, "https://lab.example/a/42.png", [new BauCuaStake(0, 10_000), new BauCuaStake(5, 5_000)]),
                new BauCuaClassicPlayer(44, "othershow", 9_000_000, "https://lab.example/a/44.png", []),
            ],
            HiddenPlayers: 0));

        AssertBothCodecs(
            """[5,{"cmd":202,"gS":4,"rmT":14250,"ps":["""
            + """{"uid":"42","dn":"fakeshow","m":1250000,"a":"https://lab.example/a/42.png","b":[{"eid":0,"v":10000},{"eid":5,"v":5000}]},"""
            + """{"uid":"44","dn":"othershow","m":9000000,"a":"https://lab.example/a/44.png","b":[]}],"ruc":0,"coins":["""
            + """1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000],"htr":[{"d1":0,"d2":0,"d3":4},{"d1":1,"d2":3,"d3":5}]}]""",
            frame);
    }

    [Fact]
    public void A_room_before_any_result_still_carries_every_list_the_client_reads_unchecked()
    {
        var frame = BauCuaClassicFrames.JoinTableInfo(new BauCuaClassicTable(BauCuaClassicPhase.Waiting, 0, [], [], 0));

        Assert.Equal(
            """[5,{"cmd":202,"gS":1,"rmT":0,"ps":[],"ruc":0,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000],"htr":[]}]""",
            Json(frame));
    }

    [Fact]
    public void A_room_carries_no_more_results_than_the_soi_cau_board_shows()
    {
        var thirty = Enumerable.Repeat(new BauCuaDice(2, 2, 2), BauCuaClassicWire.ResultsShown).ToList();
        Assert.Equal(30, BauCuaClassicWire.ResultsShown);
        BauCuaClassicFrames.JoinTableInfo(new BauCuaClassicTable(BauCuaClassicPhase.Waiting, 0, thirty, [], 0));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BauCuaClassicFrames.JoinTableInfo(new BauCuaClassicTable(BauCuaClassicPhase.Waiting, 0, [.. thirty, new BauCuaDice(1, 1, 1)], [], 0)));
    }

    [Fact]
    public void Players_come_and_go_by_their_uid()
    {
        AssertBothCodecs(
            """[5,{"cmd":200,"t":1,"p":{"uid":"44","dn":"othershow","m":9000000,"a":"https://lab.example/a/44.png"}}]""",
            BauCuaClassicFrames.PlayerJoined(44, "othershow", 9_000_000, "https://lab.example/a/44.png"));
        AssertBothCodecs("""[5,{"cmd":200,"t":2,"p":{"uid":"44"}}]""", BauCuaClassicFrames.PlayerLeft(44));
    }

    [Fact]
    public void A_bet_taken_tells_the_chip_the_gold_after_it_and_the_gates_total()
    {
        AssertBothCodecs(
            """[5,{"cmd":1101,"eid":4,"b":10000,"m":1240000,"teb":35000}]""",
            BauCuaClassicFrames.SelfBet(gate: 4, added: 10_000, gold: 1_240_000, gateTotal: 35_000));
    }

    [Fact]
    public void Others_bet_tells_all_six_totals_and_what_each_bettor_holds_in_all()
    {
        var frame = BauCuaClassicFrames.OthersBet(
            [10_000, 0, 0, 25_000, 0, 1_000],
            [new BauCuaClassicBettor(44, "othershow", 8_975_000, [new BauCuaStake(3, 25_000)])]);

        AssertBothCodecs(
            """[5,{"cmd":1103,"ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":25000},{"eid":4,"v":0},{"eid":5,"v":1000}],"ps":["""
            + """{"uid":"44","dn":"othershow","m":8975000,"b":[{"eid":3,"v":25000}]}]}]""",
            frame);
        Assert.Throws<ArgumentException>(() => BauCuaClassicFrames.OthersBet([1, 2, 3], []));
    }

    [Fact]
    public void The_finish_carries_a_fourth_die_so_the_client_lights_all_three_gates_and_pays_in_the_same_frame()
    {
        var frame = BauCuaClassicFrames.FinishGame(
            new BauCuaDice(4, 1, 4),
            [new BauCuaClassicPayee("fakeshow", 1_270_000, 30_000), new BauCuaClassicPayee("othershow", 8_975_000, 0)],
            [new BauCuaClassicWinningGate(4, [42]), new BauCuaClassicWinningGate(1, [])]);

        AssertBothCodecs(
            """[5,{"cmd":1104,"rt":{"d1":4,"d2":1,"d3":4,"d4":4},"ps":["""
            + """{"dn":"fakeshow","m":1270000,"wm":30000},{"dn":"othershow","m":8975000,"wm":0}],"ew":[{"eid":4,"wns":["42"]},{"eid":1,"wns":[]}]}]""",
            frame);
    }

    [Fact]
    public void A_chat_line_money_updates_the_hidden_list_and_a_closing_spell_their_names()
    {
        AssertBothCodecs("""[5,{"cmd":102,"uid":"42","mgs":"e_7"}]""", BauCuaClassicFrames.Chat(42, "e_7"));
        AssertBothCodecs(
            """[5,{"cmd":205,"ps":[{"uid":"42","m":1250000}]}]""",
            BauCuaClassicFrames.MoneyUpdated([new BauCuaClassicGold(42, 1_250_000)]));
        AssertBothCodecs("""[5,{"cmd":1106,"ps":[]}]""", BauCuaClassicFrames.NoHiddenPlayers());
        AssertBothCodecs("""[5,{"cmd":7,"message":"closing","t":3}]""", BauCuaClassicFrames.Closing("closing"));
    }

    [Fact]
    public void Nothing_the_client_cannot_read_is_ever_built()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaClassicFrames.SelfBet(6, 1_000, 0, 1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaClassicFrames.SelfBet(0, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaClassicFrames.FinishGame(new BauCuaDice(0, 1, 6), [], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaClassicFrames.FinishGame(new BauCuaDice(0, 1, 2), [new BauCuaClassicPayee("x", 0, -1)], []));
        // An ERROR_MESSAGE without its words would throw in the client (it reads mgs.length).
        Assert.ThrowsAny<ArgumentException>(() => BauCuaClassicFrames.Error(""));
        Assert.ThrowsAny<ArgumentException>(() => BauCuaClassicFrames.Chat(42, ""));
    }

    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
