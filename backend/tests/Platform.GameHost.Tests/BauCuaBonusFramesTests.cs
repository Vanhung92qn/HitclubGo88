using System.Text;
using System.Text.Json.Nodes;
using Games.BauCua;
using Games.BauCua.Bonus;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.Protocol;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.Bonus;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Bonus's golden frames (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §3.1, §6, §7): every name the generation-B client reads,
/// character for character in JSON and through MessagePack, the short frames byte for byte — the expected bytes written out from the
/// MessagePack spec, not produced by the encoder under test. Every eid written here is read off the contract's table (§3.1), not
/// computed with the map under test.
/// </summary>
public sealed class BauCuaBonusFramesTests
{
    /// <summary>§3.1: eid 0 Bầu, 1 Cua, 2 Tôm, 3 Cá, 4 Gà, 5 Nai — each the family's animal, and back.</summary>
    public static TheoryData<int, Animal> EidsOfTheClient => new()
    {
        { 0, Animal.Gourd },
        { 1, Animal.Crab },
        { 2, Animal.Shrimp },
        { 3, Animal.Fish },
        { 4, Animal.Rooster },
        { 5, Animal.Deer },
    };

    [Theory]
    [MemberData(nameof(EidsOfTheClient))]
    public void Each_eid_is_its_animal_both_ways(int eid, Animal animal)
    {
        Assert.True(BauCuaBonusWire.TryGateOf(eid, out var gate));
        Assert.Equal((int)animal, gate);
        Assert.Equal(eid, BauCuaBonusWire.EidOf((int)animal));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    [InlineData(long.MaxValue)]
    public void No_number_outside_the_six_eids_is_a_gate(long eid) => Assert.False(BauCuaBonusWire.TryGateOf(eid, out _));

    [Fact]
    public void No_number_outside_the_six_gates_has_an_eid()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaBonusWire.EidOf(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaBonusWire.EidOf(6));
    }

    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 1, "mgs": "x"}]: no "c" — one would silence the client (§6.8).
        Assert.Equal("92-05-82-A3-63-6D-64-01-A3-6D-67-73-A1-78", Hex(BauCuaBonusFrames.Error("x")));
        // [5, {"cmd": 23005, "sid": 1234}]: 23005 = 0x59DD, 1234 = 0x04D2, both uint16.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-59-DD-A3-73-69-64-CD-04-D2", Hex(BauCuaBonusFrames.Start(1234)));
        // [5, {"cmd": 23022}]
        Assert.Equal("92-05-81-A3-63-6D-64-CD-59-EE", Hex(BauCuaBonusFrames.Waiting()));
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_subscribe_reads_and_no_cell_and_no_die_of_its_round()
    {
        var frame = BauCuaBonusFrames.Snapshot(Table(BauCuaBonusPhase.Betting, cells: null));

        AssertBothCodecs(
            """[5,{"cmd":23000,"sid":1234,"gS":2,"tFB":15000,"tFD":3000,"rmT":9500,"bs":[{"eid":0,"b":10000,"v":10000},{"eid":1,"b":0,"v":400},"""
            + """{"eid":2,"b":5000,"v":5000},{"eid":3,"b":0,"v":300},{"eid":4,"b":0,"v":200},{"eid":5,"b":0,"v":100}],"ps":[{"uid":"42","b":[{"eid":0,"v":10000},"""
            + """{"eid":2,"v":5000}]}],"tPs":[{"uid":"42","dn":"fakeshow","m":1250000,"a":"Avatar6"}],"tTU":1,"cH":[{"uid":"44","fu":"othershow","mgs":"hi"}],"htr":["""
            + """{"sid":1233,"d":[5,5,3],"bse":[{"eid":3,"mc":2,"pm":9}]}]}]""",
            frame);
        var body = frame[1]!.AsObject();
        Assert.Null(body["bse"]);
        Assert.Null(body["rs"]);
        Assert.Null(body["eW"]);
        Assert.Null(body["p"]);
    }

    [Fact]
    public void A_table_after_the_close_shows_the_cells_without_a_countdown_and_still_no_die()
    {
        var frame = BauCuaBonusFrames.Snapshot(Table(BauCuaBonusPhase.Betting, cells: [new(1, 1, 5), new(4, 3, 99)]));

        AssertBothCodecs(
            """[5,{"cmd":23000,"sid":1234,"gS":2,"tFB":15000,"tFD":3000,"bse":[{"eid":0,"mc":1,"pm":5},{"eid":1,"mc":3,"pm":99}],"bs":[{"eid":0,"b":10000,"v":10000},"""
            + """{"eid":1,"b":0,"v":400},{"eid":2,"b":5000,"v":5000},{"eid":3,"b":0,"v":300},{"eid":4,"b":0,"v":200},{"eid":5,"b":0,"v":100}],"ps":[{"uid":"42","b":["""
            + """{"eid":0,"v":10000},{"eid":2,"v":5000}]}],"tPs":[{"uid":"42","dn":"fakeshow","m":1250000,"a":"Avatar6"}],"tTU":1,"cH":["""
            + """{"uid":"44","fu":"othershow","mgs":"hi"}],"htr":[{"sid":1233,"d":[5,5,3],"bse":[{"eid":3,"mc":2,"pm":9}]}]}]""",
            frame);
        Assert.Null(frame[1]!["rs"]);
    }

    [Fact]
    public void A_table_of_a_paid_round_shows_its_dice_cells_winners_and_the_players_own_return()
    {
        BauCuaBonusCellShown[] cells = [new(1, 2, 7)];
        var table = Table(BauCuaBonusPhase.Result, cells) with
        {
            RemainingMilliseconds = 0,
            SeatBets = null,
            Result = new BauCuaBonusResult(1234, new BauCuaDice(1, 1, 4), cells, [1, 1, 4]),
            OwnResult = new BauCuaBonusOwnResult(80_000, [new BauCuaStake(1, 80_000), new BauCuaStake(5, 0)]),
        };

        AssertBothCodecs(
            """[5,{"cmd":23000,"sid":1234,"gS":3,"tFB":15000,"tFD":3000,"bse":[{"eid":0,"mc":2,"pm":7}],"bs":[{"eid":0,"b":10000,"v":10000},{"eid":1,"b":0,"v":400},"""
            + """{"eid":2,"b":5000,"v":5000},{"eid":3,"b":0,"v":300},{"eid":4,"b":0,"v":200},{"eid":5,"b":0,"v":100}],"tPs":["""
            + """{"uid":"42","dn":"fakeshow","m":1250000,"a":"Avatar6"}],"tTU":1,"cH":[{"uid":"44","fu":"othershow","mgs":"hi"}],"htr":[{"sid":1233,"d":[5,5,3],"bse":["""
            + """{"eid":3,"mc":2,"pm":9}]}],"rs":{"d":[0,0,1],"bse":[{"eid":0,"mc":2,"pm":7}]},"eW":[{"eid":0},{"eid":1}],"p":{"wm":80000,"ews":["""
            + """{"eid":0,"wm":80000}]}}]""",
            BauCuaBonusFrames.Snapshot(table));
    }

    [Fact]
    public void A_table_between_rounds_has_no_countdown_no_cell_no_chip_and_no_die()
    {
        var body = BauCuaBonusFrames.Snapshot(Table(BauCuaBonusPhase.Waiting, cells: null) with { RemainingMilliseconds = 0, SeatBets = null })[1]!.AsObject();

        Assert.Equal(1, body["gS"]!.GetValue<long>());
        foreach (var name in new[] { "rmT", "bse", "ps", "rs", "eW", "p" })
        {
            Assert.Null(body[name]);
        }
    }

    [Fact]
    public void A_table_in_its_result_phase_without_its_result_is_refused()
    {
        Assert.Throws<ArgumentException>(() => BauCuaBonusFrames.Snapshot(Table(BauCuaBonusPhase.Result, cells: [new(1, 2, 7)])));
    }

    [Fact]
    public void The_payment_tells_the_dice_the_cells_the_winners_and_each_seat_paid()
    {
        BauCuaBonusCellShown[] cells = [new(1, 2, 7)];

        AssertBothCodecs(
            """[5,{"cmd":23006,"sid":1234,"rs":{"d":[0,0,1],"bse":[{"eid":0,"mc":2,"pm":7}]},"eW":[{"eid":0},{"eid":1}],"p":{"wm":80000,"ews":["""
            + """{"eid":0,"wm":80000}]},"ps":[{"uid":"42","m":1330000,"wm":80000}]}]""",
            BauCuaBonusFrames.End(
                new BauCuaBonusResult(1234, new BauCuaDice(1, 1, 4), cells, [1, 1, 4]),
                new BauCuaBonusOwnResult(80_000, [new BauCuaStake(1, 80_000)]),
                [new BauCuaBonusPaid(42, 1_330_000, 80_000)]));
        // A zone that did not bet: nothing of its own.
        Assert.Equal(
            """{"wm":0,"ews":[]}""",
            BauCuaBonusFrames.End(new BauCuaBonusResult(1234, new BauCuaDice(1, 1, 4), cells, [1, 1, 4]), BauCuaBonusOwnResult.Nothing, [])[1]!["p"]!.ToJsonString());
    }

    [Fact]
    public void The_moments_of_a_round_spell_their_names()
    {
        AssertBothCodecs(
            """[5,{"cmd":23026,"sid":1234,"bse":[{"eid":5,"mc":1,"pm":4},{"eid":2,"mc":3,"pm":150}]}]""",
            BauCuaBonusFrames.BonusInfo(1234, [new(0, 1, 4), new(5, 3, 150)]));
        AssertBothCodecs(
            """[5,{"cmd":23007,"bs":[{"eid":0,"v":10000},{"eid":1,"v":400},{"eid":2,"v":5000},{"eid":3,"v":300},{"eid":4,"v":200},{"eid":5,"v":100}],"ps":["""
            + """{"uid":"42","b":[{"eid":0,"v":10000}]}],"tTU":3}]""",
            BauCuaBonusFrames.UpdateBetting(Totals, [new BauCuaBonusSeatBets(42, [new BauCuaStake(1, 10_000)])], atTable: 3));
        AssertBothCodecs(
            """[5,{"cmd":23020,"tPs":[{"uid":"42","dn":"fakeshow","m":1250000,"a":"Avatar6"}],"tTU":2}]""",
            BauCuaBonusFrames.Seats([Seat], atTable: 2));
        AssertBothCodecs(
            """[5,{"cmd":23016,"ps":[{"uid":"42","dn":"fakeshow","m":1250000,"a":"Avatar6"}]}]""",
            BauCuaBonusFrames.Players([Seat]));
        AssertBothCodecs(
            """[5,{"cmd":23008,"uid":"44","fu":"othershow","mgs":"xin chao"}]""",
            BauCuaBonusFrames.Chat(new BauCuaBonusChatShown(44, "othershow", "xin chao")));
        AssertBothCodecs(
            """[5,{"cmd":23010,"bs":[{"eid":0,"b":10000,"v":10000},{"eid":1,"b":0,"v":400},{"eid":2,"b":5000,"v":5000},{"eid":3,"b":0,"v":300},{"eid":4,"b":0,"v":200},{"eid":5,"b":0,"v":100}]}]""",
            BauCuaBonusFrames.OwnBets(BauCuaBonusWire.Rebet, Own, Totals));
    }

    [Fact]
    public void Only_a_bet_or_a_rebet_is_answered_with_the_own_bets()
    {
        Assert.Equal(23002, BauCuaBonusFrames.OwnBets(BauCuaBonusWire.Bet, Own, Totals)[1]!["cmd"]!.GetValue<long>());
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaBonusFrames.OwnBets(BauCuaBonusWire.Subscribe, Own, Totals));
        Assert.Throws<ArgumentException>(() => BauCuaBonusFrames.OwnBets(BauCuaBonusWire.Bet, [1, 2, 3], Totals));
    }

    [Theory]
    [InlineData(1, "Avatar0")]
    [InlineData(7, "Avatar6")]
    [InlineData(60, "Avatar59")]
    [InlineData(0, "Avatar0")]
    [InlineData(61, "Avatar0")]
    public void An_avatar_id_is_its_frame_in_the_clients_atlas(int avatarId, string frame) => Assert.Equal(frame, BauCuaBonusFrames.Avatar(avatarId));

    [Fact]
    public void A_players_return_is_the_settlements_rule_a_cell_paying_only_on_its_exact_dice()
    {
        // Gourd shown twice, Crab once; Gourd's cell asks two dice (pays 7 + the stake), Fish's asks one and Fish is not shown.
        var dice = new Dice(Animal.Gourd, Animal.Gourd, Animal.Crab);
        BonusCell[] cells = [new(Animal.Gourd, 2, 7), new(Animal.Fish, 1, 20)];
        var stakes = new Dictionary<int, long> { [(int)Animal.Gourd] = 10_000, [(int)Animal.Crab] = 5_000, [(int)Animal.Fish] = 3_000 };

        var own = BauCuaBonusNarrator.OwnResult(stakes, dice, cells);

        Assert.Equal(80_000 + 10_000, own.Returned);
        Assert.Equal([new BauCuaStake((int)Animal.Gourd, 80_000), new BauCuaStake((int)Animal.Fish, 0), new BauCuaStake((int)Animal.Crab, 10_000)], own.ReturnedByGate);
        Assert.Same(BauCuaBonusOwnResult.Nothing, BauCuaBonusNarrator.OwnResult(null, dice, cells));
    }

    // By the family's gate: Deer, Gourd, Rooster, Fish, Crab, Shrimp.
    private static readonly long[] Own = [0, 10_000, 0, 0, 0, 5_000];

    private static readonly long[] Totals = [100, 10_000, 200, 300, 400, 5_000];

    private static readonly BauCuaBonusSeat Seat = new(42, "fakeshow", 1_250_000, 7);

    private static BauCuaBonusSnapshot Table(BauCuaBonusPhase phase, IReadOnlyList<BauCuaBonusCellShown>? cells) => new(
        1234,
        phase,
        9_500,
        cells,
        Own,
        Totals,
        [new BauCuaBonusSeatBets(42, [new BauCuaStake(1, 10_000), new BauCuaStake(5, 5_000)])],
        [Seat],
        1,
        [new BauCuaBonusChatShown(44, "othershow", "hi")],
        [new BauCuaBonusPast(1233, new BauCuaDice(0, 0, 3), [new BauCuaBonusCellShown(3, 2, 9)])]);

    private static void AssertBothCodecs(string json, JsonArray frame)
    {
        Assert.Equal(json, Json(frame));
        Assert.Equal(json, Encoding.UTF8.GetString(WireCodec.EncodeJson(WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), maxNodes: 4_096)!)));
    }

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
