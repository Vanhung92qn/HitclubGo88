using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu's golden frames (docs/THIET-KE-P5.md V2): every name the client reads, character for character in JSON, and
/// the short frames byte for byte in MessagePack — the expected bytes written out from the MessagePack spec, not produced
/// by the encoder under test. Field names are checked against the client in docs/HOP-DONG-TAI-XIU.md.
/// </summary>
public sealed class TaiXiuFramesTests
{
    [Fact]
    public void The_round_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 1002, "sid": 1201}]: 1002 and 1201 as uint16.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-03-EA-A3-73-69-64-CD-04-B1", Hex(TaiXiuClassicFrames.NewRound(1201)));
        // [5, {"cmd": 1003, "d1": 2, "d2": 5, "d3": 6}]
        Assert.Equal(
            "92-05-84-A3-63-6D-64-CD-03-EB-A2-64-31-02-A2-64-32-05-A2-64-33-06",
            Hex(TaiXiuClassicFrames.Result(2, 5, 6)));
        // [5, {"cmd": 1004, "gBB": 1951000}]: 1951000 = 0x1DC518 as uint32.
        Assert.Equal(
            "92-05-82-A3-63-6D-64-CD-03-EC-A3-67-42-42-CE-00-1D-C5-18",
            Hex(TaiXiuClassicFrames.SettlementForWatcher(1_951_000)));
        // [5, {"cmd": 1007, "ended": false}]: a real boolean.
        Assert.Equal(
            "92-05-82-A3-63-6D-64-CD-03-EF-A5-65-6E-64-65-64-C2",
            Hex(TaiXiuClassicFrames.SessionNotEnded()));
        // [5, {"cmd": 1, "mgs": "x"}]
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(TaiXiuClassicFrames.Error("x")));
    }

    [Fact]
    public void A_snapshot_while_betting_spells_every_name_and_reads_chat_history_and_the_own_bet()
    {
        var frame = TaiXiuClassicFrames.Snapshot(new TaiXiuSnapshot(
            Sid: 1201,
            Phase: TaiXiuPhase.Betting,
            RemainingMilliseconds: 37_000,
            BettingMilliseconds: 50_000,
            PayingMilliseconds: 15_000,
            History: [new TaiXiuPastResult(1199, 3, 4, 5), new TaiXiuPastResult(1200, 1, 2, 6)],
            Tai: new TaiXiuSideTotals(1_940_000, 16),
            Xiu: new TaiXiuSideTotals(2_500_000, 18),
            Own: new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 50_000),
            Chat: [new TaiXiuChatLine("player01", "tai")]));

        AssertBothCodecs(
            """[5,{"cmd":1005,"sid":1201,"gS":2,"rmT":37000,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6}],"gi":"""
            + """[{"aid":1,"B":{"tB":1940000,"tU":16},"S":{"tB":2500000,"tU":18},"b":{"eid":1,"v":50000}}],"cH":"""
            + """[{"fu":"player01","mgs":"tai"}]}]""",
            frame);
    }

    [Fact]
    public void A_snapshot_always_carries_history_bet_info_and_chat_even_empty_and_never_a_jackpot()
    {
        var frame = TaiXiuClassicFrames.Snapshot(new TaiXiuSnapshot(
            1, TaiXiuPhase.Waiting, 0, 50_000, 15_000, [], new TaiXiuSideTotals(0, 0), new TaiXiuSideTotals(0, 0), null, []));

        AssertBothCodecs(
            """[5,{"cmd":1005,"sid":1,"gS":1,"rmT":0,"tFB":50000,"tFP":15000,"htr":[],"gi":"""
            + """[{"aid":1,"B":{"tB":0,"tU":0},"S":{"tB":0,"tU":0}}],"cH":[]}]""",
            frame);
    }

    [Fact]
    public void A_negative_time_left_is_refused_because_minus_one_second_reads_as_a_new_round() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicFrames.Snapshot(new TaiXiuSnapshot(
            1, TaiXiuPhase.Betting, -1_000, 50_000, 15_000, [], default, default, null, [])));

    [Fact]
    public void The_settlement_of_a_bettor_carries_G_GX_gR_gB_and_gBB_case_exact()
    {
        // Stake 61,000 on Tài, not refunded, 13 wins: GX = 0 + 2 × 61,000 − 1,220 = 120,780.
        AssertBothCodecs(
            """[5,{"cmd":1004,"G":0,"GX":120780,"gR":0,"gB":61000,"gBB":1951000}]""",
            TaiXiuClassicFrames.SettlementForBettor(returned: 120_780, refund: 0, stake: 61_000, matched: 1_951_000));
        AssertBothCodecs("""[5,{"cmd":1004,"gBB":1951000}]""", TaiXiuClassicFrames.SettlementForWatcher(1_951_000));
    }

    [Fact]
    public void Totals_and_a_taken_bet_spell_their_names()
    {
        AssertBothCodecs(
            """[5,{"cmd":1008,"gi":[{"aid":1,"B":{"tB":1951000,"tU":16},"S":{"tB":2500000,"tU":18}}]}]""",
            TaiXiuClassicFrames.Totals(new TaiXiuSideTotals(1_951_000, 16), new TaiXiuSideTotals(2_500_000, 18)));
        AssertBothCodecs(
            """[5,{"cmd":1000,"aid":1,"eid":2,"tB":61000,"tEB":1951000,"tU":16}]""",
            TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Xiu, 61_000, 1_951_000, 16));
    }

    [Fact]
    public void A_finished_session_lists_every_bet_with_refunds_and_times()
    {
        var frame = TaiXiuClassicFrames.SessionDetail(
            1201,
            2,
            5,
            6,
            1_791_000_000_000,
            [
                new TaiXiuSessionBet(TaiXiuClassicWire.Tai, "player01", 50_000, 0, 1_791_000_001_000),
                new TaiXiuSessionBet(TaiXiuClassicWire.Xiu, "player02", 11_000, 9_000, 1_791_000_020_000),
            ]);

        AssertBothCodecs(
            """[5,{"cmd":1007,"ended":true,"sid":1201,"d1":2,"d2":5,"d3":6,"st":1791000000000,"bs":["""
            + """{"rf":0,"b":50000,"dn":"player01","eid":1,"crt":1791000001000},"""
            + """{"rf":9000,"b":11000,"dn":"player02","eid":2,"crt":1791000020000}]}]""",
            frame);
        AssertBothCodecs("""[5,{"cmd":1007,"ended":false}]""", TaiXiuClassicFrames.SessionNotEnded());
    }

    [Fact]
    public void The_bet_history_is_one_round_per_item_with_asset_one()
    {
        AssertBothCodecs(
            """[5,{"cmd":1009,"aid":1,"items":[{"sid":1201,"eid":1,"d1":2,"d2":5,"d3":6,"b":61000,"rf":0,"po":120780,"crt":1791000001000}]}]""",
            TaiXiuClassicFrames.BetHistory([new TaiXiuHistoryItem(1201, TaiXiuClassicWire.Tai, 2, 5, 6, 61_000, 0, 120_780, 1_791_000_001_000)]));
        AssertBothCodecs("""[5,{"cmd":1009,"aid":1,"items":[]}]""", TaiXiuClassicFrames.BetHistory([]));
    }

    [Fact]
    public void Chat_names_its_writer_and_keeps_vietnamese_text_in_both_codecs()
    {
        var frame = TaiXiuClassicFrames.Chat("player01", "tài đi");

        // JSON escapes what is not ASCII (System.Text.Json's default); JSON.parse reads it back the same.
        Assert.Equal("""[5,{"cmd":1011,"fu":"player01","mgs":"t\u00E0i \u0111i"}]""", Json(frame));
        Assert.Equal("tài đi", (string?)WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame))![1]!["mgs"]);
        Assert.Equal("tài đi", (string?)WireCodec.DecodeJson(WireCodec.EncodeJson(frame))![1]!["mgs"]);
    }

    [Fact]
    public void A_line_without_a_writer_would_turn_into_a_red_system_line_and_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => TaiXiuClassicFrames.Chat("", "x"));
        Assert.ThrowsAny<ArgumentException>(() => TaiXiuClassicFrames.Error(""));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    public void A_die_outside_one_to_six_never_reaches_the_wire(int face) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicFrames.Result(face, 1, 1));

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void A_side_other_than_tai_or_xiu_never_reaches_the_wire(int side) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicFrames.BetAccepted(side, 1, 1, 1));

    /// <summary>The JSON text is pinned; the MessagePack form must decode to the same tree (one codec, two writers).</summary>
    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame))!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
