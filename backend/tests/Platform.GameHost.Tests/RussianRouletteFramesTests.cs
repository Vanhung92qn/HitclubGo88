using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Tests;

/// <summary>
/// Russian Roulette's golden frames (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §6): every name the generation-B client reads, character for
/// character in JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec,
/// not produced by the encoder under test. Every eid written here is read off the contract's table (§1: 10 green, 11 red, 1..6 the
/// chambers), not computed with the map under test, and every triple keeps the cylinder's invariant by hand.
/// </summary>
public sealed class RussianRouletteFramesTests
{
    private const string Md5 = "9b74c9897bac770ffc029102a200c5de9b74c9897bac770ffc029102a200c5de";

    private const string Key = "aZ09bY18cX27dW36eV45fU54gT63hS72";

    /// <summary>The round's string: green fired first and chamber 3 was live, so RED is left standing (an odd chamber is the other hand's).</summary>
    private const string Text = "#1234:___[RED - Viên đạn 3]___[" + Key + "]";

    /// <summary>The same as JSON spells it: System.Text.Json escapes what is not ASCII.</summary>
    private const string TextEscaped = @"#1234:___[RED - Vi\u00EAn \u0111\u1EA1n 3]___[" + Key + "]";

    [Theory]
    [InlineData(10, 0)]
    [InlineData(11, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(3, 4)]
    [InlineData(4, 5)]
    [InlineData(5, 6)]
    [InlineData(6, 7)]
    public void Each_eid_is_a_gate_at_its_own_place_in_the_wires_order(long eid, int at)
    {
        Assert.True(RussianRouletteWire.IsEid(eid));
        Assert.Equal(at, RussianRouletteWire.IndexOf(eid));
        Assert.Equal((int)eid, RussianRouletteWire.Eids[at]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(9)]
    [InlineData(12)]
    [InlineData(100)]
    [InlineData(long.MaxValue)]
    public void No_number_outside_the_eight_eids_is_a_gate(long eid)
    {
        Assert.False(RussianRouletteWire.IsEid(eid));
        Assert.Equal(-1, RussianRouletteWire.IndexOf(eid));
    }

    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 1, "mgs": "x"}]: no "c" — one would silence the client (§6.10).
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(RussianRouletteFrames.Error("x")));
        // [5, {"cmd": 8011, "jpl": []}]: 8011 = 0x1F4B, a uint16; the empty array a fixarray of 0.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-1F-4B-A3-6A-70-6C-90", Hex(RussianRouletteFrames.JackpotHistory([])));
        // [5, {"cmd": 8005, "sid": 1234, "md5": "…"}]: 8005 = 0x1F45, 1234 = 0x04D2, the hash a str8 of 64 (D9 40).
        Assert.StartsWith(
            "92-05-83-A3-63-6D-64-CD-1F-45-A3-73-69-64-CD-04-D2-A3-6D-64-35-D9-40-39-62-37-34",
            Hex(RussianRouletteFrames.Start(1234, Md5)),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_subscribe_reads_its_hash_and_nothing_of_its_outcome()
    {
        var frame = RussianRouletteFrames.Snapshot(Table(RussianRoulettePhase.Betting));

        AssertBothCodecs(
            $$"""
            [5,{"cmd":8000,"sid":1234,"gS":2,"rmT":9500,"tFB":20000,"tFD":3000,"tTU":30,"bs":[{"eid":10,"bc":1,"b":0,"v":20000},{"eid":11,"bc":2,"b":10000,"v":30000},{"eid":1,"bc":0,"b":0,"v":0},{"eid":2,"bc":1,"b":5000,"v":5000},{"eid":3,"bc":3,"b":0,"v":14000},{"eid":4,"bc":0,"b":0,"v":0},{"eid":5,"bc":0,"b":0,"v":0},{"eid":6,"bc":0,"b":0,"v":0}],"p":{"uid":"44","dn":"othershow","a":"Avatar6","m":1250000,"b":[{"eid":10,"v":0},{"eid":11,"v":10000},{"eid":1,"v":0},{"eid":2,"v":5000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0},{"eid":6,"v":0}],"wm":0,"jpV":0},"tJpV":50000000,"md5":"{{Md5}}","iJp":false,"htr":[{"sid":1233,"d":[11,11,2]}],"cH":[{"cmd":8008,"uid":"44","fu":"othershow","mgs":"hi","tst":1700000000000}]}]
            """,
            frame);
        var body = frame[1]!.AsObject();
        foreach (var name in new[] { "rs", "ljprs", "tFP", "tfjpA" })
        {
            Assert.Null(body[name]);
        }
    }

    [Fact]
    public void A_table_of_a_paid_round_shows_its_triple_its_string_its_reels_its_show_and_what_the_player_got()
    {
        var table = Table(RussianRoulettePhase.Payout) with { RemainingMilliseconds = 20_000, Pool = 50_000_400, Result = Result() };

        AssertBothCodecs(
            $$"""
            [5,{"cmd":8000,"sid":1234,"gS":3,"rmT":20000,"tFB":20000,"tFD":3000,"tTU":30,"bs":[{"eid":10,"bc":1,"b":0,"v":20000},{"eid":11,"bc":2,"b":10000,"v":30000},{"eid":1,"bc":0,"b":0,"v":0},{"eid":2,"bc":1,"b":5000,"v":5000},{"eid":3,"bc":3,"b":0,"v":14000},{"eid":4,"bc":0,"b":0,"v":0},{"eid":5,"bc":0,"b":0,"v":0},{"eid":6,"bc":0,"b":0,"v":0}],"p":{"uid":"44","dn":"othershow","a":"Avatar6","m":1250000,"b":[{"eid":10,"v":0},{"eid":11,"v":10000},{"eid":1,"v":0},{"eid":2,"v":5000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0},{"eid":6,"v":0}],"wm":20000,"jpV":0},"tJpV":50000400,"md5":"{{Md5}}","iJp":false,"rs":{"d":[10,11,3],"t":"{{TextEscaped}}"},"ljprs":[2,5,9],"tFP":36000,"tfjpA":0,"htr":[{"sid":1233,"d":[11,11,2]}],"cH":[{"cmd":8008,"uid":"44","fu":"othershow","mgs":"hi","tst":1700000000000}]}]
            """,
            RussianRouletteFrames.Snapshot(table));
    }

    [Fact]
    public void A_table_between_rounds_shows_nothing_of_an_outcome_and_before_any_paid_round_an_empty_road()
    {
        var body = RussianRouletteFrames
            .Snapshot(Table(RussianRoulettePhase.Waiting) with { RemainingMilliseconds = 0, History = [] })[1]!
            .AsObject();

        Assert.Equal(1, body["gS"]!.GetValue<long>());
        foreach (var name in new[] { "rs", "ljprs", "tFP", "tfjpA" })
        {
            Assert.Null(body[name]);
        }

        // 🔴 What the client reads unchecked, always — htr empty too (CTL:36-88).
        Assert.Equal("[]", body["htr"]!.ToJsonString());
        foreach (var name in new[] { "p", "bs", "tJpV", "cH", "tFB", "tFD", "tTU", "md5", "iJp" })
        {
            Assert.NotNull(body[name]);
        }
    }

    [Fact]
    public void A_table_in_its_payout_phase_without_its_outcome_or_one_without_its_hash_is_refused()
    {
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.Snapshot(Table(RussianRoulettePhase.Payout)));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.Snapshot(Table(RussianRoulettePhase.Betting) with { Md5 = "" }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RussianRouletteFrames.Snapshot(Table(RussianRoulettePhase.Betting) with { RemainingMilliseconds = -1 }));
    }

    [Fact]
    public void The_payment_tells_the_triple_the_string_the_reels_the_pool_after_and_what_the_player_got()
    {
        AssertBothCodecs(
            $$$"""
            [5,{"cmd":8006,"sid":1234,"rs":{"d":[10,11,3],"t":"{{{TextEscaped}}}"},"jpr":[2,5,9],"iJp":false,"tJpV":50000400,"p":{"wm":20000,"jpV":0}}]
            """,
            RussianRouletteFrames.End(new RussianRouletteEnd(1234, 50_000_400, Result())));
        // A pop on chamber 3 with red left standing: its own picture 6 + 3 = 9 three times, the show seven seconds longer, and the share
        // INSIDE wm as well as apart in jpV (contract §8.4), the pool back at its seed.
        AssertBothCodecs(
            $$$"""
            [5,{"cmd":8006,"sid":1234,"rs":{"d":[10,11,3],"t":"{{{TextEscaped}}}"},"jpr":[9,9,9],"iJp":true,"tJpV":50000000,"p":{"wm":50020000,"jpV":50000000}}]
            """,
            RussianRouletteFrames.End(new RussianRouletteEnd(
                1234,
                50_000_000,
                Result() with { Reels = [9, 9, 9], Jackpot = true, ShowMilliseconds = 43_000, Returned = 50_020_000, JackpotShare = 50_000_000 })));
        // A zone that did not bet: 0 and 0.
        Assert.Equal(
            """{"wm":0,"jpV":0}""",
            RussianRouletteFrames.End(new RussianRouletteEnd(1234, 50_000_400, Result() with { Returned = 0 }))[1]!["p"]!.ToJsonString());
    }

    /// <summary>
    /// 🔴 The round's string is what the player hashes against the <c>md5</c> of its 8005: it must cross both codecs unchanged, accents and
    /// all. JSON escapes what is not ASCII; MessagePack carries the UTF-8 bytes.
    /// </summary>
    [Fact]
    public void The_rounds_string_crosses_both_codecs_with_its_vietnamese_whole()
    {
        var frame = RussianRouletteFrames.End(new RussianRouletteEnd(1234, 50_000_400, Result()));

        var json = Json(frame);
        Assert.DoesNotContain("Viên", json, StringComparison.Ordinal);
        Assert.Contains(@"Vi\u00EAn \u0111\u1EA1n", json, StringComparison.Ordinal);
        Assert.Equal(Text, JsonNode.Parse(json)![1]!["rs"]!["t"]!.GetValue<string>());

        var pack = WireCodec.EncodeMessagePack(frame);
        // "Viên đạn": 56-69-C3-AA-6E-20-C4-91-E1-BA-A1-6E, written out from UTF-8, not from the encoder under test.
        Assert.Contains("56-69-C3-AA-6E-20-C4-91-E1-BA-A1-6E", BitConverter.ToString(pack), StringComparison.Ordinal);
        Assert.Equal(Text, WireCodec.DecodeMessagePack(pack, maxNodes: 4_096)![1]!["rs"]!["t"]!.GetValue<string>());
    }

    [Fact]
    public void The_moments_of_a_round_and_the_answers_spell_their_names()
    {
        AssertBothCodecs($$"""[5,{"cmd":8005,"sid":1234,"md5":"{{Md5}}"}]""", RussianRouletteFrames.Start(1234, Md5));
        AssertBothCodecs(
            """[5,{"cmd":8002,"bs":[{"eid":10,"b":0,"v":20000},{"eid":11,"b":10000,"v":30000},{"eid":1,"b":0,"v":0},{"eid":2,"b":5000,"v":5000},{"eid":3,"b":0,"v":14000},{"eid":4,"b":0,"v":0},{"eid":5,"b":0,"v":0},{"eid":6,"b":0,"v":0}]}]""",
            RussianRouletteFrames.OwnBets(Gates));
        AssertBothCodecs(
            """[5,{"cmd":8007,"sid":1234,"tTU":30,"tJpV":50000000,"bs":[{"eid":10,"v":20000,"bc":1},{"eid":11,"v":30000,"bc":2},{"eid":1,"v":0,"bc":0},{"eid":2,"v":5000,"bc":1},{"eid":3,"v":14000,"bc":3},{"eid":4,"v":0,"bc":0},{"eid":5,"v":0,"bc":0},{"eid":6,"v":0,"bc":0}]}]""",
            RussianRouletteFrames.UpdateBetting(1234, 30, 50_000_000, Gates));
        AssertBothCodecs(
            """[5,{"cmd":8016,"tC":30,"ps":[{"uid":"44","dn":"fakeshow","m":1250000,"a":"Avatar6"}]}]""",
            RussianRouletteFrames.Players(30, [new RussianRoulettePlayer(44, "fakeshow", 1_250_000, 7)]));
        AssertBothCodecs(
            """[5,{"cmd":8011,"jpl":[{"sid":1233,"T":1700000000000,"tJpV":50000400,"rs":[11,11,2],"us":[{"u":"fakeshow","b":30000,"jpV":37500300}]}]}]""",
            RussianRouletteFrames.JackpotHistory(
                [new RussianRouletteJackpotShown(1233, 1_700_000_000_000, 50_000_400, 11, 11, 2, [new RussianRouletteJackpotWinner("fakeshow", 30_000, 37_500_300)])]));
        AssertBothCodecs("""[5,{"cmd":8011,"jpl":[]}]""", RussianRouletteFrames.JackpotHistory([]));
        AssertBothCodecs(
            """[5,{"cmd":8008,"uid":"44","fu":"othershow","mgs":"xin chao","tst":1700000000000}]""",
            RussianRouletteFrames.Chat(new RussianRouletteChatShown(44, "othershow", "xin chao", 1_700_000_000_000)));
    }

    /// <summary>
    /// 🔴 Only the twelve triples of the cylinder go on the wire: the starter is left standing on an even chamber and the other on an odd
    /// one (contract §1). A frame that broke it would play a show the client cannot animate.
    /// </summary>
    [Fact]
    public void Only_a_triple_of_the_cylinder_goes_out_in_a_payment_or_a_road()
    {
        for (var chamber = 1; chamber <= 6; chamber++)
        {
            foreach (var starter in new[] { 10, 11 })
            {
                var standing = chamber % 2 == 0 ? starter : 21 - starter;
                Assert.NotNull(RussianRouletteFrames.End(new RussianRouletteEnd(
                    1234, 0, Result() with { Starter = starter, Winner = standing, Chamber = chamber })));
                Assert.Throws<ArgumentOutOfRangeException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(
                    1234, 0, Result() with { Starter = starter, Winner = 21 - standing, Chamber = chamber })));
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Chamber = 0 })));
        Assert.Throws<ArgumentOutOfRangeException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Chamber = 7 })));
        Assert.Throws<ArgumentOutOfRangeException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Starter = 9, Winner = 9 })));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => RussianRouletteFrames.Snapshot(Table(RussianRoulettePhase.Betting) with { History = [new RussianRoulettePast(1233, 11, 10, 2)] }));
    }

    [Fact]
    public void Reels_off_the_slot_and_gates_that_are_not_the_eight_are_refused()
    {
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Reels = [2, 5] })));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Reels = [2, 5, 9, 1] })));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Reels = [0, 5, 9] })));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.End(new RussianRouletteEnd(1234, 0, Result() with { Reels = [2, 5, 13] })));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.OwnBets([.. Gates.Take(7)]));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.UpdateBetting(1234, 0, 0, []));
        Assert.Throws<ArgumentException>(() => RussianRouletteFrames.Snapshot(Table(RussianRoulettePhase.Betting) with { Gates = [.. Gates.Take(7)] }));
    }

    [Theory]
    [InlineData(1, "Avatar0")]
    [InlineData(7, "Avatar6")]
    [InlineData(60, "Avatar59")]
    [InlineData(0, "Avatar0")]
    [InlineData(61, "Avatar0")]
    public void An_avatar_id_is_its_frame_in_the_clients_atlas(int avatarId, string frame) =>
        Assert.Equal(frame, RussianRouletteFrames.Avatar(avatarId));

    /// <summary>The eight gates in the wire's order: green, red, then the chambers 1..6. (Bettors, own stake, table's stake).</summary>
    private static readonly RussianRouletteGateStake[] Gates =
    [
        new(1, 0, 20_000),
        new(2, 10_000, 30_000),
        new(0, 0, 0),
        new(1, 5_000, 5_000),
        new(3, 0, 14_000),
        new(0, 0, 0),
        new(0, 0, 0),
        new(0, 0, 0),
    ];

    /// <summary>Green fired first, chamber 3 was live, so red is left standing; the show is chamber 3's 36 s.</summary>
    private static RussianRouletteResult Result() =>
        new(10, 11, 3, Text, [2, 5, 9], Jackpot: false, ShowMilliseconds: 36_000, Returned: 20_000, JackpotShare: 0);

    private static RussianRouletteSnapshot Table(RussianRoulettePhase phase) => new(
        1234,
        phase,
        9_500,
        Md5,
        new RussianRoulettePlayer(44, "othershow", 1_250_000, 7),
        Gates,
        50_000_000,
        30,
        [new RussianRoulettePast(1233, 11, 11, 2)],
        Result: null,
        [new RussianRouletteChatShown(44, "othershow", "hi", 1_700_000_000_000)]);

    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        json = json.Replace("\r", "", StringComparison.Ordinal).Replace("\n", "", StringComparison.Ordinal);
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
