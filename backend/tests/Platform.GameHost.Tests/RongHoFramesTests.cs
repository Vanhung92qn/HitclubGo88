using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ's golden frames (docs/HOP-DONG-RONG-HO.md): every name the client reads, character for character in JSON and
/// through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec, not
/// produced by the encoder under test. Every frame carries gid 507, last.
/// </summary>
public sealed class RongHoFramesTests
{
    private const string Coins = "\"coins\":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000]";

    private static readonly RongHoShownCoup DragonOnABlackKing =
        new(new RongHoCards("ks", "9h"), 1, new RongHoSlotGems(1, 2, 3, 4, 5));

    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 904, "sid": 12, "gid": 507}]: 904 = 0x0388 and 507 = 0x01FB as uint16, 12 a positive fixint.
        Assert.Equal("92-05-83-A3-63-6D-64-CD-03-88-A3-73-69-64-0C-A3-67-69-64-CD-01-FB", Hex(RongHoFrames.StartGame(12)));
        // [5, {"cmd": 1950, "gid": 507}]: 1950 = 0x079E.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-07-9E-A3-67-69-64-CD-01-FB", Hex(RongHoFrames.Subscribed()));
        // [5, {"cmd": 1, "mgs": "x", "gid": 507}]
        Assert.Equal("92-05-83-A3-63-6D-64-01-A3-6D-67-73-A1-78-A3-67-69-64-CD-01-FB", Hex(RongHoFrames.Error("x")));
        // [5, {"cmd": 369, "gid": 507}]: 369 = 0x0171.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-01-71-A3-67-69-64-CD-01-FB", Hex(RongHoFrames.Maintenance()));
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_join_reads()
    {
        var frame = RongHoFrames.JoinTableInfo(new RongHoTable(
            RongHoTablePhase.Betting,
            RemainingMilliseconds: 14_250,
            RoundNumber: 77,
            LastCoup: DragonOnABlackKing,
            Results: [1, 3, 2],
            Players:
            [
                new RongHoPlayer(42, "fakeshow", 1_250_000, "avatar_5.png", [new RongHoStake(1, 10_000), new RongHoStake(7, 5_000)]),
                new RongHoPlayer(44, "othershow", 9_000_000, "avatar_2.png", []),
            ],
            HiddenPlayers: 0));

        // gS 5: the client counts at once, then lists the players (on a 4 it counts 1.5 s later, and that empties its list).
        AssertBothCodecs(
            """[5,{"cmd":202,"gS":5,"rmT":14250,"sid":77,"ps":["""
            + """{"uid":"42","dn":"fakeshow","m":1250000,"a":"avatar_5.png","b":[{"eid":1,"v":10000},{"eid":7,"v":5000}]},"""
            + """{"uid":"44","dn":"othershow","m":9000000,"a":"avatar_2.png","b":[]}],"ruc":0,"gr":[1,3,2],""" + Coins
            + ""","dice":{"d1":1,"d2":2,"d3":3,"d4":4,"d5":5},"dra":"ks","tig":"9h","gid":507}]""",
            frame);
    }

    [Fact]
    public void A_waiting_table_always_lays_out_the_last_rounds_cards_and_gems()
    {
        var frame = RongHoFrames.JoinTableInfo(new RongHoTable(RongHoTablePhase.Waiting, 0, 77, DragonOnABlackKing, [1], [], 0));

        Assert.Equal(
            """[5,{"cmd":202,"gS":1,"rmT":0,"sid":77,"ps":[],"ruc":0,"gr":[1],""" + Coins
            + ""","dice":{"d1":1,"d2":2,"d3":3,"d4":4,"d5":5},"dra":"ks","tig":"9h","gid":507}]""",
            Json(frame));
        // The client reads dice, dra and tig unchecked while waiting (RHViewController.ts:556-582): a waiting table without
        // them is never written.
        Assert.Throws<ArgumentException>(() => RongHoFrames.JoinTableInfo(new RongHoTable(RongHoTablePhase.Waiting, 0, 77, null, [], [], 0)));
    }

    [Fact]
    public void A_betting_table_before_any_reveal_carries_no_cards()
    {
        var frame = RongHoFrames.JoinTableInfo(new RongHoTable(RongHoTablePhase.Betting, 17_000, 1, null, [], [], 0));
        Assert.Equal("""[5,{"cmd":202,"gS":5,"rmT":17000,"sid":1,"ps":[],"ruc":0,"gr":[],""" + Coins + ""","gid":507}]""", Json(frame));
    }

    [Fact]
    public void Others_bet_tells_all_seven_totals_by_eid_and_the_chips_put_down_since()
    {
        var frame = RongHoFrames.OthersBet(
            [10_000, 0, 1_000, 0, 0, 25_000, 0],
            [new RongHoPlayerBets(44, "othershow", 8_975_000, [new RongHoStake(6, 25_000)])]);

        AssertBothCodecs(
            """[5,{"cmd":901,"ets":[{"eid":1,"v":10000},{"eid":2,"v":0},{"eid":3,"v":1000},{"eid":4,"v":0},{"eid":5,"v":0},{"eid":6,"v":25000},{"eid":7,"v":0}],"ps":["""
            + """{"uid":"44","dn":"othershow","m":8975000,"b":[{"eid":6,"v":25000}]}],"gid":507}]""",
            frame);
        // The client walks its seven areas reading ets[i].eid: six totals would break it.
        Assert.Throws<ArgumentException>(() => RongHoFrames.OthersBet([0, 0, 0, 0, 0, 0], []));
    }

    [Fact]
    public void Finish_game_names_the_cards_the_result_and_the_gems()
    {
        AssertBothCodecs(
            """[5,{"cmd":907,"rs":{"dra":"ks","tig":"9h"},"gr":1,"wS":0,"dice":{"d1":1,"d2":2,"d3":3,"d4":4,"d5":5},"gid":507}]""",
            RongHoFrames.FinishGame(DragonOnABlackKing));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(7)]
    public void A_result_other_than_one_two_or_three_is_never_written(int code)
    {
        // 4..7 would light the tie's bet area on FINISH_GAME (RHViewController.ts:1284-1290).
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RongHoFrames.FinishGame(new RongHoShownCoup(new RongHoCards("ks", "9h"), code, new RongHoSlotGems(1, 1, 1, 1, 1))));
    }

    [Theory]
    [InlineData("KS")]
    [InlineData("1s")]
    [InlineData("k")]
    [InlineData("ksx")]
    public void A_card_the_client_cannot_read_is_never_written(string card)
    {
        Assert.Throws<ArgumentException>(() =>
            RongHoFrames.FinishGame(new RongHoShownCoup(new RongHoCards(card, "9h"), 1, new RongHoSlotGems(1, 1, 1, 1, 1))));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void A_gem_outside_one_to_five_is_never_written(int gem)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RongHoFrames.FinishGame(new RongHoShownCoup(new RongHoCards("ks", "9h"), 1, new RongHoSlotGems(1, gem, 1, 1, 1))));
    }

    [Fact]
    public void Pay_money_names_payees_by_display_name_and_the_paid_gates_by_uid()
    {
        var frame = RongHoFrames.PayMoney(
            [new RongHoPayee("fakeshow", 1_270_000, 20_000), new RongHoPayee("othershow", 8_975_000, 0)],
            [new RongHoPaidGate(1, [42]), new RongHoPaidGate(4, [])]);

        AssertBothCodecs(
            """[5,{"cmd":908,"ps":[{"dn":"fakeshow","m":1270000,"wm":20000},{"dn":"othershow","m":8975000,"wm":0}],"ew":"""
            + """[{"eid":1,"wns":["42"]},{"eid":4,"wns":[]}],"gid":507}]""",
            frame);
    }

    [Fact]
    public void A_players_own_bets_are_told_with_their_gold_and_totals()
    {
        AssertBothCodecs("""[5,{"cmd":900,"eid":3,"b":5000,"m":995000,"teb":15000,"gid":507}]""", RongHoFrames.SelfBet(3, 5_000, 995_000, 15_000));
        AssertBothCodecs(
            """[5,{"cmd":1953,"m":980000,"bs":[{"eid":1,"b":10000},{"eid":5,"b":10000}],"gid":507}]""",
            RongHoFrames.BetMulti(980_000, [new RongHoStake(1, 10_000), new RongHoStake(5, 10_000)]));
    }

    [Fact]
    public void Joins_and_leaves_are_told()
    {
        AssertBothCodecs(
            """[5,{"cmd":200,"t":1,"p":{"uid":"42","dn":"fakeshow","m":1250000,"a":"avatar_5.png"},"gid":507}]""",
            RongHoFrames.PlayerJoined(42, "fakeshow", 1_250_000, "avatar_5.png"));
        AssertBothCodecs("""[5,{"cmd":200,"t":2,"p":{"uid":"42"},"gid":507}]""", RongHoFrames.PlayerLeft(42));
    }

    [Fact]
    public void The_history_tells_the_winning_gates_as_text_and_the_net_signed()
    {
        var frame = RongHoFrames.BetHistory(
            [
                new RongHoHistoryItem(77, 1_761_609_600_000, [new RongHoStake(1, 10_000)], 10_000, [1, 4]),
                new RongHoHistoryItem(76, 1_761_609_568_000, [new RongHoStake(2, 5_000), new RongHoStake(3, 1_000)], -6_000, [1, 6]),
            ],
            count: 40);

        AssertBothCodecs(
            """[5,{"cmd":1954,"items":["""
            + """{"sid":77,"et":1761609600000,"bs":[{"eid":1,"v":10000}],"wm":10000,"gS":1,"rs":"1,4","st":1},"""
            + """{"sid":76,"et":1761609568000,"bs":[{"eid":2,"v":5000},{"eid":3,"v":1000}],"wm":-6000,"gS":1,"rs":"1,6","st":1}],"count":40,"gid":507}]""",
            frame);
        Assert.Equal("""[5,{"cmd":1954,"items":[],"count":0,"gid":507}]""", Json(RongHoFrames.BetHistory([], 0)));
    }

    [Fact]
    public void The_top_spells_dN_with_a_capital_N()
    {
        AssertBothCodecs(
            """[5,{"cmd":1960,"d":[{"r":1,"dN":"fakeshow","m":5000000},{"r":2,"dN":"othershow","m":10000}],"gid":507}]""",
            RongHoFrames.Top([new RongHoRank(1, "fakeshow", 5_000_000), new RongHoRank(2, "othershow", 10_000)]));
    }

    [Fact]
    public void Chat_and_its_history_carry_the_writers_name_and_the_line()
    {
        // The JSON codec escapes non-ASCII text; the client's JSON.parse reads "r\u1ED3ng" back as "rồng".
        AssertBothCodecs("""[5,{"cmd":102,"uid":"42","dn":"fakeshow","mgs":"r\u1ED3ng \u0111i","gid":507}]""", RongHoFrames.Chat(42, "fakeshow", "rồng đi"));
        AssertBothCodecs(
            """[5,{"cmd":1969,"d":[{"dn":"fakeshow","mgs":"h\u1ED5"},{"dn":"othershow","mgs":"emo_3"}],"gid":507}]""",
            RongHoFrames.ChatHistory([new RongHoChatLine("fakeshow", "hổ"), new RongHoChatLine("othershow", "emo_3")]));
        Assert.Equal("""[5,{"cmd":1969,"d":[],"gid":507}]""", Json(RongHoFrames.ChatHistory([])));
    }

    [Fact]
    public void The_rest_spell_what_the_client_reads()
    {
        Assert.Equal("""[5,{"cmd":1963,"items":[],"count":0,"gid":507}]""", Json(RongHoFrames.NoJackpotHistory()));
        Assert.Equal("""[5,{"cmd":310,"As":{"gold":1000,"safe":0},"gid":507}]""", Json(RongHoFrames.RefreshMoney(1_000, 0)));
        Assert.Equal("""[5,{"cmd":1950,"gid":507}]""", Json(RongHoFrames.Subscribed()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    public void A_gate_outside_one_to_seven_is_never_written(int gate)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoFrames.SelfBet(gate, 1_000, 0, 1_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoFrames.PayMoney([], [new RongHoPaidGate(gate, [])]));
    }

    [Fact]
    public void A_chip_is_positive_and_a_total_or_a_return_never_negative()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoFrames.SelfBet(1, 0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoFrames.OthersBet([0, 0, 0, 0, 0, 0, -1], []));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoFrames.PayMoney([new RongHoPayee("x", 0, -1)], []));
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
