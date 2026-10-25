using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The classic Xóc Đĩa's golden frames (docs/HOP-DONG-XOC-DIA.md §11.6): every name the client reads, character for character in
/// JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec, not
/// produced by the encoder under test. No frame carries a gid: the page at a table reads its socket's frames as the table's.
/// </summary>
public sealed class XocDiaClassicFramesTests
{
    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 904}]: 904 = 0x0388 as uint16.
        Assert.Equal("92-05-81-A3-63-6D-64-CD-03-88", Hex(XocDiaClassicFrames.StartGame()));
        // [5, {"cmd": 1105, "ruc": 3}]: 1105 = 0x0451.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-04-51-A3-72-75-63-03", Hex(XocDiaClassicFrames.HiddenPlayers(3)));
        // [5, {"cmd": 1, "mgs": "x"}]
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(XocDiaClassicFrames.Error("x")));
    }

    [Fact]
    public void The_six_tables_are_the_create_popups_stakes_in_the_house_range_of_gid_9()
    {
        // CreateTablePopup.ts:87 (bet_mapping); one table each (owner, 2026-10-16).
        Assert.Equal([100L, 1_000, 5_000, 10_000, 50_000, 100_000], XocDiaClassicWire.Stakes);
        // HOP-DONG-PHONG-NHA §2: 2.1e9 + 9 × 10,000 + the index — inside int32, as every rid the client has ever run with.
        Assert.Equal(2_100_090_000, XocDiaClassicWire.RoomOf(0));
        Assert.Equal(2_100_090_005, XocDiaClassicWire.RoomOf(5));
        Assert.True(XocDiaClassicWire.RoomOf(5) <= int.MaxValue);
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicWire.RoomOf(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicWire.RoomOf(6));
    }

    [Fact]
    public void Quick_play_and_a_new_table_answer_the_table_of_its_stake_on_the_asking_socket()
    {
        AssertBothCodecs(
            """[5,{"cmd":307,"ri":{"rid":2100090000,"sid":0,"gid":9,"b":100,"Mu":50}}]""",
            XocDiaClassicFrames.TableFound(TableWire.QuickPlay, table: 0, serverId: 0));
        AssertBothCodecs(
            """[5,{"cmd":308,"ri":{"rid":2100090005,"sid":3,"gid":9,"b":100000,"Mu":50}}]""",
            XocDiaClassicFrames.TableFound(TableWire.CreateTable, table: 5, serverId: 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.TableFound(TableWire.QuickPlayWithBet, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.TableFound(TableWire.QuickPlay, 6, 0));
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_join_reads()
    {
        var frame = XocDiaClassicFrames.JoinTableInfo(new XocDiaClassicTable(
            XocDiaClassicPhase.Betting,
            RemainingMilliseconds: 14_250,
            GateTotals: [10_000, 0, 25_000, 0, 0, 5_000],
            Players:
            [
                new XocDiaClassicPlayer(42, "fakeshow", 1_250_000, "https://lab.example/a/42.png", [new XocDiaClassicStake(0, 10_000), new XocDiaClassicStake(5, 5_000)]),
                new XocDiaClassicPlayer(44, "othershow", 9_000_000, "https://lab.example/a/44.png", [new XocDiaClassicStake(2, 25_000)]),
            ],
            HiddenPlayers: 3,
            Chips: [1_000, 5_000, 10_000, 50_000, 100_000],
            Results: [0, 4, 2, 1]));

        AssertBothCodecs(
            """[5,{"cmd":202,"ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":25000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":5000}],"gS":4,"rmT":14250,"Mu":50,"ps":["""
            + """{"uid":"42","dn":"fakeshow","m":1250000,"a":"https://lab.example/a/42.png","b":[{"eid":0,"v":10000},{"eid":5,"v":5000}]},"""
            + """{"uid":"44","dn":"othershow","m":9000000,"a":"https://lab.example/a/44.png","b":[{"eid":2,"v":25000}]}],"ruc":3,"coins":[1000,5000,10000,50000,100000],"tr":[0,4,2,1]}]""",
            frame);
    }

    [Fact]
    public void A_table_before_any_result_still_carries_every_list_the_client_reads_unchecked()
    {
        var frame = XocDiaClassicFrames.JoinTableInfo(new XocDiaClassicTable(XocDiaClassicPhase.Waiting, 0, [0, 0, 0, 0, 0, 0], [], 0, [100, 500, 1_000], []));

        Assert.Equal(
            """[5,{"cmd":202,"ets":["""
            + """{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}],"gS":0,"rmT":0,"Mu":50,"ps":[],"ruc":0,"coins":[100,500,1000],"tr":[]}]""",
            Json(frame));
    }

    [Fact]
    public void A_table_carries_no_more_results_than_the_soi_cau_keeps()
    {
        Assert.Equal(32, XocDiaClassicWire.ResultsShown);
        var all = Enumerable.Repeat(2, XocDiaClassicWire.ResultsShown).ToList();
        XocDiaClassicFrames.JoinTableInfo(Waiting(results: all));

        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.JoinTableInfo(Waiting(results: [.. all, 1])));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.JoinTableInfo(Waiting(results: [5])));
    }

    [Fact]
    public void A_table_offers_three_to_five_rising_chips()
    {
        // PF:1745-1761: five chip slots; the panel opens on the third (ChipPanel.ts:40, 77-79).
        XocDiaClassicFrames.JoinTableInfo(Waiting(chips: [100, 500, 1_000, 5_000, 10_000]));

        Assert.Throws<ArgumentException>(() => XocDiaClassicFrames.JoinTableInfo(Waiting(chips: [100, 500])));
        Assert.Throws<ArgumentException>(() => XocDiaClassicFrames.JoinTableInfo(Waiting(chips: [100, 500, 1_000, 5_000, 10_000, 50_000])));
        Assert.Throws<ArgumentException>(() => XocDiaClassicFrames.JoinTableInfo(Waiting(chips: [100, 1_000, 500])));
        Assert.Throws<ArgumentException>(() => XocDiaClassicFrames.JoinTableInfo(Waiting(chips: [0, 500, 1_000])));
    }

    [Fact]
    public void Players_come_and_go_by_their_uid()
    {
        AssertBothCodecs(
            """[5,{"cmd":200,"t":1,"p":{"uid":"44","dn":"othershow","m":9000000,"a":"https://lab.example/a/44.png"}}]""",
            XocDiaClassicFrames.PlayerJoined(44, "othershow", 9_000_000, "https://lab.example/a/44.png"));
        AssertBothCodecs("""[5,{"cmd":200,"t":2,"p":{"uid":"44"}}]""", XocDiaClassicFrames.PlayerLeft(44));
    }

    [Fact]
    public void A_bet_taken_tells_the_chip_and_the_gold_after_it_and_leaves_the_gates_total_to_the_next_901()
    {
        // teb 0: the client sets a gate's total only from a positive one (XV:1337).
        AssertBothCodecs(
            """[5,{"cmd":900,"eid":4,"b":10000,"m":1240000,"teb":0}]""",
            XocDiaClassicFrames.SelfBet(gate: 4, added: 10_000, gold: 1_240_000));
    }

    [Fact]
    public void Others_bet_tells_all_six_totals_and_what_each_bettor_holds_in_all_on_the_gates_it_bet_on()
    {
        var frame = XocDiaClassicFrames.OthersBet(
            [10_000, 0, 0, 25_000, 0, 1_000],
            [new XocDiaClassicBettor(44, "othershow", 8_975_000, [new XocDiaClassicStake(3, 25_000)])]);

        AssertBothCodecs(
            """[5,{"cmd":901,"ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":25000},{"eid":4,"v":0},{"eid":5,"v":1000}],"ps":["""
            + """{"uid":"44","dn":"othershow","m":8975000,"b":[{"eid":3,"v":25000}]}]}]""",
            frame);
        Assert.Throws<ArgumentException>(() => XocDiaClassicFrames.OthersBet([1, 2, 3], []));
        Assert.Throws<ArgumentException>(() => XocDiaClassicFrames.OthersBet([0, 0, 0, 0, 0, 0], [new XocDiaClassicBettor(44, "othershow", 1, [])]));
    }

    /// <summary>
    /// The virtual table's crowd bet too: a last row of nobody's — uid "0", no name, no money, NO gate — so that the client flies
    /// one hidden chip for each gate whose total rose (XV:1404-1429), never two; a guest before it is told as a player.
    /// </summary>
    [Fact]
    public void Others_bet_tells_the_crowd_as_a_last_row_of_nobodys_with_no_gate()
    {
        var frame = XocDiaClassicFrames.OthersBet(
            [150_000, 0, 30_000, 0, 0, 1_000],
            [new XocDiaClassicBettor(7_001, "guestshow", 240_000, [new XocDiaClassicStake(2, 500)])],
            crowdLast: true);

        AssertBothCodecs(
            """[5,{"cmd":901,"ets":[{"eid":0,"v":150000},{"eid":1,"v":0},{"eid":2,"v":30000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":1000}],"ps":["""
            + """{"uid":"7001","dn":"guestshow","m":240000,"b":[{"eid":2,"v":500}]},{"uid":"0","dn":"","m":0,"b":[]}]}]""",
            frame);

        // The crowd alone: its row is the list.
        AssertBothCodecs(
            """[5,{"cmd":901,"ets":[{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":100},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}],"ps":[{"uid":"0","dn":"","m":0,"b":[]}]}]""",
            XocDiaClassicFrames.OthersBet([0, 0, 100, 0, 0, 0], [], crowdLast: true));
        Assert.Equal("0", XocDiaClassicFrames.CrowdUid);
    }

    [Fact]
    public void The_finish_opens_the_bowl_and_pays_in_one_frame()
    {
        var frame = XocDiaClassicFrames.FinishGame(
            whiteCount: 3,
            [new XocDiaClassicPayee("fakeshow", 1_290_000, 49_600), new XocDiaClassicPayee("othershow", 8_975_000, 0)],
            [new XocDiaClassicWinningGate(3, [42]), new XocDiaClassicWinningGate(5, [])]);

        AssertBothCodecs(
            """[5,{"cmd":907,"rt":3,"ps":[{"dn":"fakeshow","m":1290000,"wm":49600},{"dn":"othershow","m":8975000,"wm":0}],"ew":["""
            + """{"eid":3,"wns":["42"]},{"eid":5,"wns":[]}]}]""",
            frame);
    }

    [Fact]
    public void A_finish_with_nobody_paid_still_carries_its_list_so_the_client_pays_and_not_only_opens()
    {
        // XV:857: without ps the client only opens the bowl.
        AssertBothCodecs("""[5,{"cmd":907,"rt":0,"ps":[],"ew":[]}]""", XocDiaClassicFrames.FinishGame(0, [], []));
    }

    [Fact]
    public void A_chat_line_money_updates_errors_and_a_closing_spell_their_names()
    {
        AssertBothCodecs("""[5,{"cmd":102,"uid":"42","mgs":"emo_7"}]""", XocDiaClassicFrames.Chat(42, "emo_7"));
        AssertBothCodecs(
            """[5,{"cmd":205,"ps":[{"uid":"42","m":1250000}]}]""",
            XocDiaClassicFrames.MoneyUpdated([new XocDiaClassicGold(42, 1_250_000)]));
        // The JSON codec writes non-ASCII as \u escapes (WireCodecTests): "Cược không hợp lệ".
        AssertBothCodecs("""[5,{"cmd":1,"mgs":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}]""", XocDiaClassicFrames.InvalidBet());
        AssertBothCodecs("""[5,{"cmd":7,"message":"closing","t":3}]""", XocDiaClassicFrames.Closing("closing"));
    }

    [Fact]
    public void Nothing_the_client_cannot_read_is_ever_built()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.SelfBet(6, 1_000, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.SelfBet(-1, 1_000, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.SelfBet(0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.SelfBet(0, 1_000, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.FinishGame(5, [], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.FinishGame(2, [new XocDiaClassicPayee("x", 0, -1)], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.FinishGame(2, [], [new XocDiaClassicWinningGate(6, [])]));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaClassicFrames.HiddenPlayers(-1));
        // An ERROR_MESSAGE without its words would throw in the client (it reads mgs.length).
        Assert.ThrowsAny<ArgumentException>(() => XocDiaClassicFrames.Error(""));
        Assert.ThrowsAny<ArgumentException>(() => XocDiaClassicFrames.Chat(42, ""));
        Assert.ThrowsAny<ArgumentException>(() => XocDiaClassicFrames.Closing(""));
    }

    private static XocDiaClassicTable Waiting(IReadOnlyList<long>? chips = null, IReadOnlyList<int>? results = null) =>
        new(XocDiaClassicPhase.Waiting, 0, [0, 0, 0, 0, 0, 0], [], 0, chips ?? [100, 500, 1_000, 5_000, 10_000], results ?? []);

    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
