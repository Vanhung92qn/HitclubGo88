using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.Jackpot;
using Platform.Protocol.Qilin;

namespace Platform.GameHost.Tests;

/// <summary>
/// Kỳ Lân's golden frames (docs/HOP-DONG-QILIN.md §5–§11): every name the client reads, character for character in JSON and
/// through MessagePack, the short frames byte for byte — the expected bytes written out from the MessagePack spec, not produced
/// by the encoder under test. Every frame carries gid 508, last.
/// </summary>
public sealed class QilinFramesTests
{
    private const string Ets =
        "\"ets\":[{\"eid\":0,\"ert\":2,\"v\":15000,\"uC\":2},{\"eid\":1,\"ert\":2,\"v\":0,\"uC\":0},{\"eid\":2,\"ert\":10,\"v\":1000,\"uC\":1},"
        + "{\"eid\":3,\"ert\":10,\"v\":0,\"uC\":0},{\"eid\":4,\"ert\":5,\"v\":0,\"uC\":0},{\"eid\":5,\"ert\":3,\"v\":0,\"uC\":0},"
        + "{\"eid\":6,\"ert\":3,\"v\":0,\"uC\":0}]";

    private const string Coins = "\"coins\":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000,100000000]";

    private static readonly QilinGateTotal[] Totals =
        [new(15_000, 2), new(0, 0), new(1_000, 1), new(0, 0), new(0, 0), new(0, 0), new(0, 0)];

    /// <summary>From tile 7, 4-4-4 walks 12 tiles to tile 19 (Đỏ, odd); the gems Vàng, Lam, Đỏ.</summary>
    private static readonly QilinRoundShown TripleFours = new(4, 4, 4, 19, 2, 6, 4);

    [Fact]
    public void The_short_frames_have_their_exact_messagepack_bytes()
    {
        // [5, {"cmd": 904, "sid": 12, "gid": 508}]: 904 = 0x0388 and 508 = 0x01FC as uint16, 12 a positive fixint.
        Assert.Equal("92-05-83-A3-63-6D-64-CD-03-88-A3-73-69-64-0C-A3-67-69-64-CD-01-FC", Hex(QilinFrames.StartGame(12)));
        // [5, {"cmd": 1950, "gid": 508}]: 1950 = 0x079E.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-07-9E-A3-67-69-64-CD-01-FC", Hex(QilinFrames.Subscribed()));
        // [5, {"cmd": 1, "mgs": "x", "gid": 508}]
        Assert.Equal("92-05-83-A3-63-6D-64-01-A3-6D-67-73-A1-78-A3-67-69-64-CD-01-FC", Hex(QilinFrames.Error("x")));
        // [5, {"cmd": 369, "gid": 508}]: 369 = 0x0171.
        Assert.Equal("92-05-82-A3-63-6D-64-CD-01-71-A3-67-69-64-CD-01-FC", Hex(QilinFrames.Maintenance()));
    }

    [Fact]
    public void User_info_carries_the_uid_name_avatar_and_gold_the_client_knows_itself_by() =>
        AssertBothCodecs(
            """[5,{"cmd":100,"uid":"42","id":42,"dn":"fakeshow","a":"avatar_05.png","As":{"gold":1250000,"safe":7000},"gid":508}]""",
            QilinFrames.UserInfo(42, "fakeshow", "avatar_05.png", 1_250_000, 7_000));

    [Fact]
    public void A_table_while_betting_spells_every_name_the_client_reads_and_shows_the_last_round_only()
    {
        var frame = QilinFrames.GameDetail(new QilinTable(
            QilinTablePhase.Betting,
            RemainingMilliseconds: 21_500,
            RoundNumber: 77,
            Position: 19,
            Shown: TripleFours,
            Results: [new QilinResultShown(6, 0, false), new QilinResultShown(4, 1, true)],
            GateTotals: Totals,
            Players:
            [
                new QilinPlayer(42, "fakeshow", 1_250_000, "avatar_05.png", [new QilinStake(0, 10_000), new QilinStake(2, 1_000)]),
                new QilinPlayer(44, "othershow", 9_000_000, "avatar_02.png", [new QilinStake(0, 5_000)]),
            ],
            Jackpot: 50_000_000,
            Triple: false));

        AssertBothCodecs(
            """[5,{"cmd":202,"sid":77,"gS":5,"rmT":21500,""" + Ets + ""","ps":["""
            + """{"uid":"42","dn":"fakeshow","a":"avatar_05.png","m":1250000,"b":[{"eid":0,"v":10000},{"eid":2,"v":1000}]},"""
            + """{"uid":"44","dn":"othershow","a":"avatar_02.png","m":9000000,"b":[{"eid":0,"v":5000}]}],""" + Coins
            + ""","cpos":19,"resultDice":{"d1":4,"d2":4,"d3":4},"dice":{"d1":2,"d2":6,"d3":4},"gr":["6,0,0","4,1,1"],"isB":false,"lrB":false,"J":50000000,"gid":508}]""",
            frame);
    }

    /// <summary>The client reads rmT at or below 28 as SECONDS: less than a second left goes out as 0, never as "28 s".</summary>
    [Theory]
    [InlineData(999L, 0L)]
    [InlineData(28L, 0L)]
    [InlineData(1_000L, 1_000L)]
    public void Less_than_a_second_of_betting_is_sent_as_none(long remaining, long sent)
    {
        var frame = QilinFrames.GameDetail(new QilinTable(QilinTablePhase.Betting, remaining, 1, 1, null, [], Totals, [], null, false));
        Assert.Equal(sent, frame[1]!["rmT"]!.GetValue<long>());
    }

    [Fact]
    public void A_table_before_any_round_still_sends_dice_objects_and_no_meter_without_a_jackpot()
    {
        var frame = QilinFrames.GameDetail(new QilinTable(QilinTablePhase.Paying, 5_000, 1, 1, null, [], Totals, [], null, false));
        var json = Json(frame);
        Assert.Contains("\"gS\":7,\"rmT\":0", json, StringComparison.Ordinal);
        Assert.Contains("\"resultDice\":{\"d1\":1,\"d2\":1,\"d3\":1},\"dice\":{\"d1\":0,\"d2\":1,\"d3\":2}", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"J\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void The_end_of_betting_tells_the_dice_the_steps_the_stop_the_gems_and_the_triple() =>
        AssertBothCodecs(
            """[5,{"cmd":907,"resultDice":{"d1":4,"d2":4,"d3":4},"qM":12,"qP":19,"dice":{"d1":2,"d2":6,"d3":4},"isB":true,"gid":508}]""",
            QilinFrames.EndGame(TripleFours));

    [Fact]
    public void Bets_answer_the_bettor_alone_and_tell_the_others_the_totals_and_new_chips()
    {
        AssertBothCodecs("""[5,{"cmd":900,"eid":2,"b":1000,"m":1249000,"teb":1000,"gid":508}]""", QilinFrames.SelfBet(2, 1_000, 1_249_000, 1_000));
        AssertBothCodecs(
            """[5,{"cmd":901,""" + Ets + ""","ps":[{"uid":"44","dn":"othershow","m":8995000,"b":[{"eid":0,"v":5000}]}],"gid":508}]""",
            QilinFrames.OthersBet(Totals, [new QilinPlayerBets(44, "othershow", 8_995_000, [new QilinStake(0, 5_000)])]));
    }

    /// <summary>A rebet answers the player's totals and NO ps/ets: with them, the client clears its bets when it is not listed.</summary>
    [Fact]
    public void A_rebet_answers_the_totals_without_players_or_gates()
    {
        var frame = QilinFrames.BetMulti(1_200_000, [new QilinStake(0, 20_000), new QilinStake(6, 2_000)]);
        AssertBothCodecs("""[5,{"cmd":1953,"m":1200000,"bs":[{"eid":0,"b":20000},{"eid":6,"b":2000}],"gid":508}]""", frame);
        Assert.False(frame[1]!.AsObject().ContainsKey("ps"));
        Assert.False(frame[1]!.AsObject().ContainsKey("ets"));
    }

    [Fact]
    public void The_payout_names_both_winning_gates_and_each_payee_with_gold_and_return() =>
        AssertBothCodecs(
            """[5,{"cmd":908,"ew":[{"eid":1,"wns":["42"]},{"eid":4,"wns":[]}],"ps":[{"uid":"42","dn":"fakeshow","m":1280000,"wm":30000}],"dice":{"d1":2,"d2":6,"d3":4},"isD":0,"gid":508}]""",
            QilinFrames.Payout(TripleFours, [1, 4], [[42], []], [new QilinPayee(42, "fakeshow", 1_280_000, 30_000)]));

    [Fact]
    public void The_bet_history_sends_milliseconds_two_part_results_and_a_signed_net() =>
        AssertBothCodecs(
            """[5,{"cmd":1954,"items":[{"sid":76,"et":1793000000000,"st":1793000000000,"ew":"4,1","rs":"4,1","wm":-11000,"bs":[{"eid":0,"v":10000},{"eid":2,"v":1000}]}],"count":1,"gid":508}]""",
            QilinFrames.BetHistory([new QilinHistoryItem(76, 1_793_000_000_000, [new QilinStake(0, 10_000), new QilinStake(2, 1_000)], -11_000, 4, 1)]));

    [Fact]
    public void The_jackpot_frames_use_the_long_names_of_the_history_and_the_shared_meter_and_pop()
    {
        AssertBothCodecs(
            """[5,{"cmd":1963,"items":[{"timestamp":1793000000000,"jackpotAmount":51000000,"results":[4,4,4],"winners":[{"displayName":"fakeshow","betAmount":10000,"jackpotWin":51000000}]}],"count":1,"gid":508}]""",
            QilinFrames.JackpotHistory([new QilinJackpotPopShown(DateTimeOffset.FromUnixTimeMilliseconds(1_793_000_000_000), 51_000_000, [4, 4, 4], [new QilinJackpotWinnerShown("fakeshow", 51_000_000, 10_000)])]));
        AssertBothCodecs("""[5,{"cmd":207,"ba":50000000,"gid":508}]""", QilinFrames.JackpotMeter(50_000_000));
        AssertBothCodecs(
            """[5,{"cmd":206,"ba":50000000,"wns":[{"uid":"42","mX":51000000}],"gid":508}]""",
            QilinFrames.JackpotPopped(50_000_000, [new JackpotWinnerShown(42, 51_000_000)]));
    }

    [Fact]
    public void The_room_frames_chat_ranking_and_money_spell_what_the_client_reads()
    {
        AssertBothCodecs("""[5,{"cmd":200,"t":1,"p":{"uid":"44","dn":"othershow","a":"avatar_02.png","m":9000000},"gid":508}]""", QilinFrames.PlayerJoined(new QilinPlayer(44, "othershow", 9_000_000, "avatar_02.png", [])));
        AssertBothCodecs("""[5,{"cmd":200,"t":2,"p":{"uid":"44"},"gid":508}]""", QilinFrames.PlayerLeft(44));
        AssertBothCodecs("""[5,{"cmd":1105,"ruc":3,"gid":508}]""", QilinFrames.HiddenCount(3));
        AssertBothCodecs("""[5,{"cmd":1106,"ps":[{"uid":"44","dn":"othershow","a":"avatar_02.png","m":9000000}],"gid":508}]""", QilinFrames.HiddenPage([new QilinPlayer(44, "othershow", 9_000_000, "avatar_02.png", [])]));
        AssertBothCodecs("""[5,{"cmd":102,"uid":"42","dn":"fakeshow","mgs":"vao Lam","gid":508}]""", QilinFrames.Chat(42, "fakeshow", "vao Lam"));
        AssertBothCodecs("""[5,{"cmd":1969,"d":[{"dn":"fakeshow","mgs":"chao"}],"gid":508}]""", QilinFrames.ChatHistory([new QilinChatLine("fakeshow", "chao")]));
        AssertBothCodecs("""[5,{"cmd":1960,"d":[{"r":1,"dN":"fakeshow","m":51000000}],"gid":508}]""", QilinFrames.Top([new QilinRank(1, "fakeshow", 51_000_000)]));
        AssertBothCodecs("""[5,{"cmd":310,"m":1000,"As":{"gold":1000,"safe":0},"gid":508}]""", QilinFrames.RefreshMoney(1_000, 0));
    }

    [Fact]
    public void Shapes_the_client_breaks_on_are_never_written()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => QilinFrames.EndGame(new QilinRoundShown(7, 1, 1, 1, 0, 1, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => QilinFrames.EndGame(new QilinRoundShown(1, 1, 1, 33, 0, 1, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => QilinFrames.SelfBet(2, 0, 1_000, 0));
        Assert.Throws<ArgumentException>(() => QilinFrames.OthersBet([new QilinGateTotal(0, 0)], []));
        Assert.Throws<ArgumentException>(() => QilinFrames.Payout(TripleFours, [1], [[]], []));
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
