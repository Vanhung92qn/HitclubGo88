using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.BatMon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bát Môn's golden frames (docs/cong/go88/HOP-DONG-BAT-MON.md §5, §6, §7): every name the generation-B client reads, character for
/// character in JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec,
/// not produced by the encoder under test. Every eid written here is read off the contract's table (§1: eid 100..107), not computed with
/// the map under test.
/// </summary>
public sealed class BatMonFramesTests
{
    [Theory]
    [InlineData(100, 0)]
    [InlineData(101, 1)]
    [InlineData(102, 2)]
    [InlineData(103, 3)]
    [InlineData(104, 4)]
    [InlineData(105, 5)]
    [InlineData(106, 6)]
    [InlineData(107, 7)]
    public void Each_eid_is_its_gate_both_ways(int eid, int gate)
    {
        Assert.True(BatMonWire.TryGateOf(eid, out var read));
        Assert.Equal(gate, read);
        Assert.Equal(eid, BatMonWire.EidOf(gate));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(99)]
    [InlineData(108)]
    [InlineData(long.MaxValue)]
    public void No_number_outside_the_eight_eids_is_a_gate(long eid) => Assert.False(BatMonWire.TryGateOf(eid, out _));

    [Fact]
    public void No_number_outside_the_eight_gates_has_an_eid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BatMonWire.EidOf(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BatMonWire.EidOf(8));
    }

    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 1, "mgs": "x"}]: no "c" — one would silence the client (§6.10).
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(BatMonFrames.Error("x")));
        // [5, {"cmd": 6005, "sid": 1234}]: 6005 = 0x1775, 1234 = 0x04D2, both uint16.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-17-75-A3-73-69-64-CD-04-D2", Hex(BatMonFrames.Start(1234)));
        // [5, {"cmd": 6026, "sid": 1234, "bse": [3, 9, 17, 31]}]: 6026 = 0x178A; the cells a bare array of positive fixints.
        Assert.Equal(
            "92-05-83-A3-63-6D-64-CD-17-8A-A3-73-69-64-CD-04-D2-A3-62-73-65-94-03-09-11-1F",
            Hex(BatMonFrames.BonusEntries(1234, [3, 9, 17, 31])));
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_subscribe_reads_and_no_cell_and_no_result_of_its_round()
    {
        var frame = BatMonFrames.Snapshot(Table(BatMonPhase.Betting));

        AssertBothCodecs(
            """[5,{"cmd":6000,"sid":1234,"gS":2,"rmT":9500,"tFB":25000,"tFD":3000,"tTU":2,"bs":[{"eid":100,"b":0,"v":100},{"eid":101,"b":10000,"v":10000},"""
            + """{"eid":102,"b":0,"v":200},{"eid":103,"b":0,"v":300},{"eid":104,"b":0,"v":400},{"eid":105,"b":0,"v":500},{"eid":106,"b":0,"v":600},"""
            + """{"eid":107,"b":5000,"v":5000}],"p":{"b":[{"eid":100,"v":0},{"eid":101,"v":10000},{"eid":102,"v":0},{"eid":103,"v":0},{"eid":104,"v":0},"""
            + """{"eid":105,"v":0},{"eid":106,"v":0},{"eid":107,"v":5000}],"m":1250000},"htr":[{"sid":1233,"d":[3,9,17,31]}],"tJpV":50000000,"cH":["""
            + """{"cmd":6008,"uid":"44","fu":"othershow","mgs":"hi","c":0,"tst":1700000000000}]}]""",
            frame);
        var body = frame[1]!.AsObject();
        Assert.Null(body["bse"]);
        Assert.Null(body["rs"]);
    }

    [Fact]
    public void A_table_after_the_close_shows_the_X2_cells_and_still_no_result()
    {
        var frame = BatMonFrames.Snapshot(Table(BatMonPhase.Betting) with { RemainingMilliseconds = 2_000, Bonus = [3, 9, 17, 31] });

        var body = frame[1]!.AsObject();
        Assert.Equal("[3,9,17,31]", body["bse"]!.ToJsonString());
        Assert.Equal(2, body["gS"]!.GetValue<long>());
        Assert.Null(body["rs"]);
    }

    [Fact]
    public void A_table_of_a_paid_round_shows_its_result_and_its_X2_cells()
    {
        var table = Table(BatMonPhase.Result) with { RemainingMilliseconds = 17_000, Result = [1, 9, 17, 25], Bonus = [3, 9, 17, 31] };

        AssertBothCodecs(
            """[5,{"cmd":6000,"sid":1234,"gS":3,"rmT":17000,"tFB":25000,"tFD":3000,"tTU":2,"bs":[{"eid":100,"b":0,"v":100},{"eid":101,"b":10000,"v":10000},"""
            + """{"eid":102,"b":0,"v":200},{"eid":103,"b":0,"v":300},{"eid":104,"b":0,"v":400},{"eid":105,"b":0,"v":500},{"eid":106,"b":0,"v":600},"""
            + """{"eid":107,"b":5000,"v":5000}],"p":{"b":[{"eid":100,"v":0},{"eid":101,"v":10000},{"eid":102,"v":0},{"eid":103,"v":0},{"eid":104,"v":0},"""
            + """{"eid":105,"v":0},{"eid":106,"v":0},{"eid":107,"v":5000}],"m":1250000},"htr":[{"sid":1233,"d":[3,9,17,31]}],"rs":{"d":[1,9,17,25]}"""
            + ""","bse":[3,9,17,31],"tJpV":50000000,"cH":[{"cmd":6008,"uid":"44","fu":"othershow","mgs":"hi","c":0,"tst":1700000000000}]}]""",
            BatMonFrames.Snapshot(table));
    }

    [Fact]
    public void A_table_before_any_paid_round_has_no_history_and_without_the_jackpot_no_pool()
    {
        // BM1: an empty htr throws in the client (EGC:432-435), so none is sent.
        var body = BatMonFrames.Snapshot(Table(BatMonPhase.Waiting) with { RemainingMilliseconds = 0, History = [], Jackpot = null })[1]!.AsObject();

        Assert.Equal(1, body["gS"]!.GetValue<long>());
        foreach (var name in new[] { "htr", "rs", "bse", "tJpV" })
        {
            Assert.Null(body[name]);
        }
    }

    [Fact]
    public void A_table_in_its_result_phase_without_its_result_is_refused() =>
        Assert.Throws<ArgumentException>(() => BatMonFrames.Snapshot(Table(BatMonPhase.Result)));

    [Fact]
    public void The_payment_tells_the_cells_the_show_the_pool_after_and_what_the_player_got_back()
    {
        AssertBothCodecs(
            """[5,{"cmd":6006,"sid":1234,"rs":{"d":[1,9,17,25]},"tFP":18000,"iJp":false,"tJpV":50500000,"p":{"wm":80000}}]""",
            BatMonFrames.End(new BatMonEnd(1234, [1, 9, 17, 25], Jackpot: false, PoolAfter: 50_500_000, Returned: 80_000)));
        // A pop: the dragon's 5 s, iJp true, the pool back at its seed.
        AssertBothCodecs(
            """[5,{"cmd":6006,"sid":1234,"rs":{"d":[2,10,18,26]},"tFP":18000,"tfjpA":5000,"iJp":true,"tJpV":50000000,"p":{"wm":1234567}}]""",
            BatMonFrames.End(new BatMonEnd(1234, [2, 10, 18, 26], Jackpot: true, PoolAfter: 50_000_000, Returned: 1_234_567)));
        // The jackpot off, a zone that did not bet: no pool, wm 0.
        AssertBothCodecs(
            """[5,{"cmd":6006,"sid":1234,"rs":{"d":[1,9,17,25]},"tFP":18000,"iJp":false,"p":{"wm":0}}]""",
            BatMonFrames.End(new BatMonEnd(1234, [1, 9, 17, 25], Jackpot: false, PoolAfter: null, Returned: 0)));
    }

    [Fact]
    public void The_moments_of_a_round_and_the_answers_spell_their_names()
    {
        AssertBothCodecs("""[5,{"cmd":6005,"sid":1234}]""", BatMonFrames.Start(1234));
        AssertBothCodecs("""[5,{"cmd":6026,"sid":1234,"bse":[3,9,17,31]}]""", BatMonFrames.BonusEntries(1234, [3, 9, 17, 31]));
        AssertBothCodecs(
            """[5,{"cmd":6007,"sid":1234,"tTU":3,"bs":[{"eid":100,"v":100},{"eid":101,"v":10000},{"eid":102,"v":200},{"eid":103,"v":300},{"eid":104,"v":400},"""
            + """{"eid":105,"v":500},{"eid":106,"v":600},{"eid":107,"v":5000}]}]""",
            BatMonFrames.UpdateBetting(1234, Totals, atTable: 3));
        AssertBothCodecs(
            """[5,{"cmd":6002,"bs":[{"eid":100,"b":0,"v":100},{"eid":101,"b":10000,"v":10000},{"eid":102,"b":0,"v":200},{"eid":103,"b":0,"v":300},"""
            + """{"eid":104,"b":0,"v":400},{"eid":105,"b":0,"v":500},{"eid":106,"b":0,"v":600},{"eid":107,"b":5000,"v":5000}]}]""",
            BatMonFrames.OwnBets(Own, Totals));
        AssertBothCodecs(
            """[5,{"cmd":6016,"tC":30,"ps":[{"dn":"fakeshow","m":1250000,"a":"Avatar6"}]}]""",
            BatMonFrames.Players(30, [new BatMonPlayer("fakeshow", 1_250_000, 7)]));
        AssertBothCodecs(
            """[5,{"cmd":6011,"jpl":[{"T":1700000000000,"tJpV":60000000,"rs":[2,10,18,26],"us":[{"u":"fakeshow","b":10000,"jpV":60000000}]}]}]""",
            BatMonFrames.JackpotHistory([new BatMonJackpotShown(1_700_000_000_000, 60_000_000, [2, 10, 18, 26], [new BatMonJackpotWinner("fakeshow", 10_000, 60_000_000)])]));
        AssertBothCodecs(
            """[5,{"cmd":6008,"uid":"44","fu":"othershow","mgs":"xin chao","c":0,"tst":1700000000000}]""",
            BatMonFrames.Chat(new BatMonChatShown(44, "othershow", "xin chao", 1_700_000_000_000)));
    }

    [Fact]
    public void Cells_off_their_wheel_and_amounts_not_one_a_gate_are_refused()
    {
        Assert.Throws<ArgumentException>(() => BatMonFrames.BonusEntries(1, [8, 9, 17, 31]));
        Assert.Throws<ArgumentException>(() => BatMonFrames.BonusEntries(1, [3, 9, 17]));
        Assert.Throws<ArgumentException>(() => BatMonFrames.End(new BatMonEnd(1, [1, 9, 17, 32], false, null, 0)));
        Assert.Throws<ArgumentException>(() => BatMonFrames.OwnBets([1, 2, 3, 4, 5, 6, 7], Totals));
        Assert.Throws<ArgumentException>(() => BatMonFrames.UpdateBetting(1, [1, 2, 3, 4, 5, 6, 7, 8, 9], 1));
    }

    [Theory]
    [InlineData(1, "Avatar0")]
    [InlineData(7, "Avatar6")]
    [InlineData(60, "Avatar59")]
    [InlineData(0, "Avatar0")]
    [InlineData(61, "Avatar0")]
    public void An_avatar_id_is_its_frame_in_the_clients_atlas(int avatarId, string frame) => Assert.Equal(frame, BatMonFrames.Avatar(avatarId));

    // By gate 0..7: eid 100..107.
    private static readonly long[] Own = [0, 10_000, 0, 0, 0, 0, 0, 5_000];

    private static readonly long[] Totals = [100, 10_000, 200, 300, 400, 500, 600, 5_000];

    private static BatMonSnapshot Table(BatMonPhase phase) => new(
        1234,
        phase,
        9_500,
        Own,
        Totals,
        2,
        1_250_000,
        [new BatMonPast(1233, [3, 9, 17, 31])],
        Result: null,
        Bonus: null,
        Jackpot: 50_000_000,
        [new BatMonChatShown(44, "othershow", "hi", 1_700_000_000_000)]);

    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
