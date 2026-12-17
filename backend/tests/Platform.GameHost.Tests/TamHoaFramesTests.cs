using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tam Hoa's golden frames (docs/cong/go88/HOP-DONG-TAM-HOA.md §5, §6, §7): every name the generation-B client reads, character for
/// character in JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec, not
/// produced by the encoder under test. Every eid written here is read off the contract's table (§1: eid 1..3), not computed with the map
/// under test.
/// </summary>
public sealed class TamHoaFramesTests
{
    private const string Md5 = "9b74c9897bac770ffc029102a200c5de9b74c9897bac770ffc029102a200c5de";

    private const string Text = "#1234{2}aZ09bY18cX27dW36eV45fU54gT63hS72";

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Each_eid_is_its_gate_both_ways(int eid)
    {
        Assert.True(TamHoaWire.TryGateOf(eid, out var gate));
        Assert.Equal(eid, gate);
        Assert.Equal(eid, TamHoaWire.EidOf(gate));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(100)]
    [InlineData(long.MaxValue)]
    public void No_number_outside_the_three_eids_is_a_gate(long eid) => Assert.False(TamHoaWire.TryGateOf(eid, out _));

    [Fact]
    public void No_number_outside_the_three_gates_has_an_eid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TamHoaWire.EidOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TamHoaWire.EidOf(4));
    }

    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 1, "mgs": "x"}]: no "c" — one would silence the client (§6.9).
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(TamHoaFrames.Error("x")));
        // [5, {"cmd": 11007, "tbU": 3, "tbM": 15000}]: 11007 = 0x2AFF, 15000 = 0x3A98, both uint16; 3 a positive fixint.
        Assert.Equal("92-05-83-A3-63-6D-64-CD-2A-FF-A3-74-62-55-03-A3-74-62-4D-CD-3A-98", Hex(TamHoaFrames.UpdateBetting(3, 15_000)));
    }

    [Fact]
    public void The_odds_are_a_javascript_number_2_94_on_the_gate_shown_and_0_elsewhere()
    {
        var bytes = Hex(TamHoaFrames.End(End(Result())));

        // "od" (A2 6F 64), then a float 64 (CB): 2.94 is 0x4007851EB851EB85; 0 is eight zero bytes.
        Assert.Contains("A2-6F-64-CB-40-07-85-1E-B8-51-EB-85", bytes, StringComparison.Ordinal);
        Assert.Contains("A2-6F-64-CB-00-00-00-00-00-00-00-00", bytes, StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_subscribe_reads_its_hash_and_nothing_of_its_result()
    {
        var frame = TamHoaFrames.Snapshot(Table(TamHoaPhase.Betting));

        AssertBothCodecs(
            $$"""
            [5,{"cmd":11000,"sid":1234,"gS":2,"rmT":9500,"tFB":15000,"tFD":5000,"p":{"b":[{"eid":1,"v":0},{"eid":2,"v":10000},{"eid":3,"v":5000}]},"tJpV":5000000,"md5":"{{Md5}}","htr":[{"rs":2,"sid":1233}],"cH":[{"cmd":11008,"uid":"44","fu":"othershow","mgs":"hi"}]}]
            """,
            frame);
        var body = frame[1]!.AsObject();
        foreach (var name in new[] { "rs", "jpR", "JNV", "t" })
        {
            Assert.Null(body[name]);
        }
    }

    [Fact]
    public void A_table_of_a_paid_round_shows_its_result_its_string_its_reels_and_what_the_player_got()
    {
        var table = Table(TamHoaPhase.Result) with { RemainingMilliseconds = 20_000, Md5 = null, Pool = 5_000_400, Result = Result() };

        AssertBothCodecs(
            $$"""
            [5,{"cmd":11000,"sid":1234,"gS":3,"rmT":20000,"tFB":15000,"tFD":5000,"p":{"b":[{"eid":1,"v":0},{"eid":2,"v":10000},{"eid":3,"v":5000}],"wm":29400,"jpV":0},"tJpV":5000400,"rs":{"e":[2],"t":"{{Text}}","rs":2,"pc":3,"bm":45000},"jpR":[2,1,3,4],"JNV":5000400,"htr":[{"rs":2,"sid":1233}],"cH":[{"cmd":11008,"uid":"44","fu":"othershow","mgs":"hi"}]}]
            """,
            TamHoaFrames.Snapshot(table));
        Assert.Null(TamHoaFrames.Snapshot(table)[1]!["md5"]);
    }

    [Fact]
    public void A_table_between_rounds_shows_neither_a_hash_nor_a_result_and_before_any_paid_round_no_road()
    {
        var body = TamHoaFrames.Snapshot(Table(TamHoaPhase.Waiting) with { RemainingMilliseconds = 0, Md5 = null, History = [] })[1]!.AsObject();

        Assert.Equal(1, body["gS"]!.GetValue<long>());
        foreach (var name in new[] { "htr", "rs", "jpR", "JNV", "md5" })
        {
            Assert.Null(body[name]);
        }

        // What the client reads unchecked, always (DWC:263, 303, 305).
        foreach (var name in new[] { "p", "tJpV", "cH", "tFB", "tFD" })
        {
            Assert.NotNull(body[name]);
        }
    }

    [Fact]
    public void A_table_in_its_result_phase_without_its_result_or_betting_without_its_hash_is_refused()
    {
        Assert.Throws<ArgumentException>(() => TamHoaFrames.Snapshot(Table(TamHoaPhase.Result)));
        Assert.Throws<ArgumentException>(() => TamHoaFrames.Snapshot(Table(TamHoaPhase.Betting) with { Md5 = null }));
    }

    [Fact]
    public void The_payment_tells_the_result_every_gates_odds_stake_and_players_the_reels_the_pool_after_and_what_the_player_got_apart()
    {
        AssertBothCodecs(
            $$"""
            [5,{"cmd":11006,"sid":1234,"tFP":28000,"rs":{"e":[2],"rs":2,"t":"{{Text}}","b":[{"eid":1,"od":0,"v":1000,"pc":1},{"eid":2,"od":2.94,"v":30000,"pc":2},{"eid":3,"od":0,"v":14000,"pc":1}]},"p":{"wm":29400,"jpV":0},"jpR":[2,1,3,4],"JNV":5000400,"md5":"{{Md5}}"}]
            """,
            TamHoaFrames.End(End(Result())));
        // A pop on gate 3: its four coins, the share apart from the round's 2.94, the pool back at its seed.
        AssertBothCodecs(
            $$"""
            [5,{"cmd":11006,"sid":1234,"tFP":28000,"rs":{"e":[3],"rs":3,"t":"{{Text}}","b":[{"eid":1,"od":0,"v":1000,"pc":1},{"eid":2,"od":0,"v":30000,"pc":2},{"eid":3,"od":2.94,"v":14000,"pc":1}]},"p":{"wm":41160,"jpV":1250150},"jpR":[3,3,3,3],"JNV":5000000,"md5":"{{Md5}}"}]
            """,
            TamHoaFrames.End(End(Result() with { Result = 3, Reels = [3, 3, 3, 3], PoolAfter = 5_000_000, Returned = 41_160, JackpotShare = 1_250_150 })));
        // A zone that did not bet: 0 and 0.
        Assert.Equal(
            """{"wm":0,"jpV":0}""",
            TamHoaFrames.End(End(Result() with { Returned = 0, JackpotShare = 0 }))[1]!["p"]!.ToJsonString());
    }

    [Fact]
    public void The_moments_of_a_round_and_the_answers_spell_their_names()
    {
        AssertBothCodecs($$"""[5,{"cmd":11005,"sid":1234,"md5":"{{Md5}}"}]""", TamHoaFrames.Start(1234, Md5));
        AssertBothCodecs("""[5,{"cmd":11007,"tbU":3,"tbM":15000}]""", TamHoaFrames.UpdateBetting(3, 15_000));
        AssertBothCodecs("""[5,{"cmd":11002,"bs":[{"eid":1,"b":0},{"eid":2,"b":10000},{"eid":3,"b":5000}]}]""", TamHoaFrames.OwnBets(Own));
        AssertBothCodecs(
            """[5,{"cmd":11016,"tC":30,"ps":[{"dn":"fakeshow","m":1250000,"a":"Avatar6"}]}]""",
            TamHoaFrames.Players(30, [new TamHoaPlayer("fakeshow", 1_250_000, 7)]));
        AssertBothCodecs(
            """[5,{"cmd":11011,"jpl":[{"sid":1233,"T":1700000000000,"tJpV":5000600,"rs":[1,1,1,1],"us":[{"u":"fakeshow","jpV":3750450,"tB":3000}]}]}]""",
            TamHoaFrames.JackpotHistory([new TamHoaJackpotShown(1233, 1_700_000_000_000, 5_000_600, [1, 1, 1, 1], [new TamHoaJackpotWinner("fakeshow", 3_750_450, 3_000)])]));
        AssertBothCodecs("""[5,{"cmd":11011,"jpl":[]}]""", TamHoaFrames.JackpotHistory([]));
        AssertBothCodecs("""[5,{"cmd":11008,"uid":"44","fu":"othershow","mgs":"xin chao"}]""", TamHoaFrames.Chat(new TamHoaChatShown(44, "othershow", "xin chao")));
    }

    [Fact]
    public void Reels_off_the_slot_and_amounts_not_one_a_gate_are_refused()
    {
        Assert.Throws<ArgumentException>(() => TamHoaFrames.End(End(Result() with { Reels = [1, 2, 3] })));
        Assert.Throws<ArgumentException>(() => TamHoaFrames.End(End(Result() with { Reels = [1, 2, 3, 5] })));
        Assert.Throws<ArgumentException>(() => TamHoaFrames.End(End(Result() with { Reels = [0, 2, 3, 4] })));
        Assert.Throws<ArgumentException>(() => TamHoaFrames.OwnBets([1, 2]));
        Assert.Throws<ArgumentException>(() => TamHoaFrames.End(End(Result()) with { Stakes = [1, 2, 3, 4] }));
        Assert.Throws<ArgumentException>(() => TamHoaFrames.End(End(Result()) with { PlayersOn = [1, 2] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => TamHoaFrames.End(End(Result() with { Result = 4 })));
    }

    [Theory]
    [InlineData(1, "Avatar0")]
    [InlineData(7, "Avatar6")]
    [InlineData(60, "Avatar59")]
    [InlineData(0, "Avatar0")]
    [InlineData(61, "Avatar0")]
    public void An_avatar_id_is_its_frame_in_the_clients_atlas(int avatarId, string frame) => Assert.Equal(frame, TamHoaFrames.Avatar(avatarId));

    // By gate 1..3.
    private static readonly long[] Own = [0, 10_000, 5_000];

    private static TamHoaResult Result() => new(2, Text, [2, 1, 3, 4], 5_000_400, Players: 3, Staked: 45_000, Returned: 29_400, JackpotShare: 0);

    private static TamHoaEnd End(TamHoaResult result) => new(1234, Md5, 294, [1_000, 30_000, 14_000], [1, 2, 1], result);

    private static TamHoaSnapshot Table(TamHoaPhase phase) => new(
        1234,
        phase,
        9_500,
        Md5,
        Own,
        5_000_000,
        [new TamHoaPast(1233, 2)],
        Result: null,
        [new TamHoaChatShown(44, "othershow", "hi")]);

    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        json = json.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
