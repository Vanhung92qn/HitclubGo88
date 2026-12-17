using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.Protocol.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5's frames on the generation-B wire (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3; step M3a): every name the client reads,
/// character for character, in BOTH codecs — the frame as JSON text and as MessagePack, each read back as the client reads it.
/// </summary>
public sealed class TaiXiuMd5SimmsJsonWireTests
{
    private static readonly TaiXiuMd5SimmsJsonWire Md5Wire = TaiXiuMd5SimmsJsonWire.Instance;

    private static readonly TaiXiuPastResult[] History = [new(1199, 3, 4, 5), new(1200, 1, 2, 6)];

    private const string Md5 = "0123456789abcdef0123456789abcdef";

    private const string Rs = "#1201{6-5-4}aZ09aZ09aZ09aZ09aZ09aZ09aZ09aZ09";

    private static readonly JsonSerializerOptions Letters = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Fact]
    public void A_snapshot_while_betting_carries_the_md5_both_sides_with_the_players_own_bet_and_no_result()
    {
        var snapshot = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Betting, 37_000, 50_000, 15_000, History, new TaiXiuSideTotals(1_940_000, 16), new TaiXiuSideTotals(2_500_000, 18),
            new TaiXiuOwnBet(TaiXiuMd5Wire.Xiu, 50_000), [new TaiXiuChatLine("player01", "tài")], Md5: Md5);

        // TXM:711-765, 886-911, 989-1023: htr, bs with bc and b, md5 (read when no rs, TXM:750), cH an array, tJpV.
        AssertFrame(
            """[5,{"cmd":2000,"sid":1201,"gS":2,"rmT":37000,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6}],"bs":"""
            + """[{"eid":1,"v":1940000,"bc":16,"b":0},{"eid":2,"v":2500000,"bc":18,"b":50000}],"cH":"""
            + """[{"fu":"player01","mgs":"tài"}],"tJpV":0,"md5":"0123456789abcdef0123456789abcdef"}]""",
            Md5Wire.Snapshot(snapshot));
    }

    [Fact]
    public void A_snapshot_in_the_result_phase_carries_the_dice_the_result_string_and_what_the_round_returns_the_player_and_no_md5()
    {
        var snapshot = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Result, 12_000, 50_000, 15_000, [.. History, new TaiXiuPastResult(1201, 6, 5, 4)],
            new TaiXiuSideTotals(30_000, 1), new TaiXiuSideTotals(20_000, 1), new TaiXiuOwnBet(TaiXiuMd5Wire.Tai, 30_000, Returned: 59_400), [],
            Md5: Md5, ResultString: Rs);

        // TXM:900-902 shows d1..d3 at once; rs replaces the md5 (TXM:750); wm the player's return (TXM:759).
        AssertFrame(
            """[5,{"cmd":2000,"sid":1201,"gS":3,"rmT":12000,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6},{"sid":1201,"d1":6,"d2":5,"d3":4}],"bs":"""
            + """[{"eid":1,"v":30000,"bc":1,"b":30000},{"eid":2,"v":20000,"bc":1,"b":0}],"cH":[],"tJpV":0,"d1":6,"d2":5,"d3":4,"rs":"#1201"""
            + """{6-5-4}aZ09aZ09aZ09aZ09aZ09aZ09aZ09aZ09","wm":59400}]""",
            Md5Wire.Snapshot(snapshot));
    }

    /// <summary>
    /// The lead's condition 3 (2026-12-14): never a gS 3 snapshot without d1..d3 — the client would pop the last of htr and show the round
    /// before as this one's (TXM:889, 903-908). Without this round's dice, or without its rs, the snapshot says gS 1: nothing drawn until
    /// the next 2005 (TXM:889-890).
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void A_result_phase_snapshot_without_its_rounds_dice_or_rs_is_sent_as_waiting_never_as_a_result(bool withDice, bool withRs)
    {
        var snapshot = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Result, 12_000, 50_000, 15_000, withDice ? [.. History, new TaiXiuPastResult(1201, 6, 5, 4)] : History,
            default, default, new TaiXiuOwnBet(TaiXiuMd5Wire.Tai, 30_000, Returned: 59_400), [], Md5: Md5, ResultString: withRs ? Rs : null);

        var body = Md5Wire.Snapshot(snapshot)[1]!;
        Assert.Equal(1, body["gS"]!.GetValue<long>());
        foreach (var name in new[] { "d1", "d2", "d3", "rs", "wm", "md5" })
        {
            Assert.Null(body[name]);
        }
    }

    [Fact]
    public void A_waiting_snapshot_carries_neither_md5_nor_result()
    {
        var snapshot = new TaiXiuSnapshot(1202, TaiXiuPhase.Waiting, 0, 50_000, 15_000, History, default, default, null, [], Md5: Md5);

        AssertFrame(
            """[5,{"cmd":2000,"sid":1202,"gS":1,"rmT":0,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6}],"bs":"""
            + """[{"eid":1,"v":0,"bc":0,"b":0},{"eid":2,"v":0,"bc":0,"b":0}],"cH":[],"tJpV":0}]""",
            Md5Wire.Snapshot(snapshot));
    }

    [Fact]
    public void A_round_opens_with_its_sid_and_md5_alone()
    {
        // TXM:766-779: startNewGame, then this.md5.
        AssertFrame("""[5,{"cmd":2005,"sid":1201,"md5":"0123456789abcdef0123456789abcdef"}]""", Md5Wire.Committed(1201, Md5));

        // What V581 writes and nothing else: 32 lower-case hex digits.
        Assert.Throws<ArgumentException>(() => Md5Wire.Committed(1201, Md5.ToUpperInvariant()));
        Assert.Throws<ArgumentException>(() => Md5Wire.Committed(1201, Md5[..31]));
    }

    [Fact]
    public void The_close_is_one_frame_with_the_dice_rs_what_the_zones_player_gets_back_no_jackpot_and_each_sides_players()
    {
        var result = new TaiXiuMd5Result(6, 5, 4, Rs, 3, 2);

        // TXM:780-804: tJpV set unconditionally, iJp false, jpV kept, tUB and tUS together; never gBB (TXM:793-794).
        AssertFrame(
            """[5,{"cmd":2006,"d1":6,"d2":5,"d3":4,"rs":"#1201{6-5-4}aZ09aZ09aZ09aZ09aZ09aZ09aZ09aZ09","wm":59400,"tJpV":"""
            + """0,"iJp":false,"jpV":0,"tUB":3,"tUS":2}]""",
            Md5Wire.Revealed(result, 59_400));
        Assert.Null(Md5Wire.Revealed(result, 0)[1]!["gBB"]);
        Assert.Equal(0, Md5Wire.Revealed(result, 0)[1]!["wm"]!.GetValue<long>());
        Assert.Throws<ArgumentOutOfRangeException>(() => Md5Wire.Revealed(result, -1));
        Assert.Throws<ArgumentException>(() => Md5Wire.Revealed(result with { ResultString = "" }, 0));
    }

    /// <summary>
    /// The lead's Q2 (2026-12-14): a refunded round's 2006 says ended:false and nothing it would show — no dice, no rs, no errMsg (the
    /// refund's words go to its bettors alone, as the error frame).
    /// </summary>
    [Fact]
    public void A_refunded_rounds_end_carries_no_dice_no_rs_and_no_words()
    {
        AssertFrame("""[5,{"cmd":2006,"ended":false,"wm":0,"tJpV":0,"iJp":false,"jpV":0}]""", Md5Wire.RoundVoided());
    }

    /// <summary>
    /// The lead's condition 1 (2026-12-14): MGN:943-949 reads the words from <c>mgs</c> — not <c>msg</c> — and routes <c>c</c> 2001 to the
    /// MD5 window's popup (TXM:286). Pinned in both codecs: a renamed field is a popup that never shows.
    /// </summary>
    [Fact]
    public void Every_refusal_and_notice_is_the_error_frame_with_c_2001_and_its_words_in_mgs()
    {
        const string Words = "Phiên #1201 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại.";
        const string Expected = """[5,{"cmd":1,"c":2001,"mgs":"Phiên #1201 đã bị huỷ do sự cố máy chủ. Tiền cược đã được hoàn lại."}]""";

        AssertFrame(Expected, Md5Wire.Error(Words));
        AssertFrame(Expected, Md5Wire.BetRefused(Words));
        Assert.Equal(TaiXiuMd5Wire.Unsubscribe, TaiXiuMd5Wire.ErrorCode);
        // An empty mgs shows nothing (MGN:946): no frame is built for one.
        Assert.Throws<ArgumentException>(() => Md5Wire.Error(""));
    }

    [Fact]
    public void A_bet_taken_says_the_players_own_total_on_its_side()
    {
        // TXM:1464-1486: the label set to b; "Đặt cược thành công!" for any b above 0.
        AssertFrame("""[5,{"cmd":2002,"bs":[{"eid":2,"b":150000}]}]""", Md5Wire.BetAccepted(TaiXiuMd5Wire.Xiu, 150_000, 900_000, 7));
        Assert.Throws<ArgumentOutOfRangeException>(() => Md5Wire.BetAccepted(3, 1_000, 1_000, 1));
    }

    [Fact]
    public void The_totals_chat_and_jackpot_history_are_spelled_as_the_client_reads_them()
    {
        AssertFrame(
            """[5,{"cmd":2007,"bs":[{"eid":1,"v":1940000,"bc":16},{"eid":2,"v":2500000,"bc":18}]}]""",
            Md5Wire.Totals(new TaiXiuSideTotals(1_940_000, 16), new TaiXiuSideTotals(2_500_000, 18)));
        // TXM:821-845: c 0 a player's line, fu its writer.
        AssertFrame("""[5,{"cmd":2008,"c":0,"fu":"player01","mgs":"xỉu đi"}]""", Md5Wire.Chat("player01", "xỉu đi"));
        Assert.Throws<ArgumentException>(() => Md5Wire.Chat("", "xỉu đi"));
        // LSH5:35-41: pBig and pSl both 0 print NaN% — never sent.
        AssertFrame("""[5,{"cmd":2010,"jpL":[]}]""", Md5Wire.JackpotHistory(null, BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId)));
    }

    [Fact]
    public void The_md5_wire_shows_a_commitment_on_its_own_plugin_and_builds_none_of_the_family_frames_its_client_never_reads()
    {
        Assert.Equal(("taixiuKCBPlugin", true, false, true), (Md5Wire.Plugin, Md5Wire.ShowsCommitment, Md5Wire.ShowsJackpot, Md5Wire.ShowsLobby));
        Assert.Throws<NotSupportedException>(() => Md5Wire.NewRound(1));
        Assert.Throws<NotSupportedException>(() => Md5Wire.Result(1, 2, 3, null, null));
        Assert.Throws<NotSupportedException>(() => Md5Wire.SettlementForBettor(1, 0, 1, 0));
        Assert.Throws<NotSupportedException>(() => Md5Wire.SettlementForWatcher(0));
        Assert.Throws<NotSupportedException>(() => Md5Wire.SessionDetail(1, 1, 2, 3, 0, []));
        // The 2009 request writes sid and aid as strings (TXR:61-67).
        Assert.True(Md5Wire.TryReadNumber(JsonValue.Create("1200"), out var sid));
        Assert.Equal(1200, sid);
    }

    /// <summary>
    /// 2009 (TXM:846-861 ⇒ TKP5:127-243; contract §3.7; step M3b): a settled session with its dice, <c>rs</c>, md5 and when it opened, each
    /// player's bets under one entry where their first bet is; one refunded whole with its md5 and bets, <c>ended</c> false, neither dice
    /// nor <c>rs</c>; one that has not ended, <c>{sid, ended:false, bs:[]}</c> alone.
    /// </summary>
    [Fact]
    public void A_session_detail_groups_each_players_bets_shows_the_dice_and_rs_of_a_settled_session_alone_and_nothing_of_one_not_ended()
    {
        var opened = DateTimeOffset.FromUnixTimeMilliseconds(1_765_700_000_000);
        Md5SessionBet[] bets =
        [
            new(7, "player07", Side.Tai, 10_000, opened.AddSeconds(3)),
            new(8, "player08", Side.Xiu, 5_000, opened.AddSeconds(4)),
            new(7, "player07", Side.Tai, 2_000, opened.AddSeconds(5)),
        ];

        AssertFrame(
            """[5,{"cmd":2009,"sid":1201,"ended":true,"st":1765700000000,"md5":"0123456789abcdef0123456789abcdef","bs":"""
            + """[{"dn":"player07","bs":[{"eid":1,"b":10000,"crt":1765700003000},{"eid":1,"b":2000,"crt":1765700005000}]},"""
            + """{"dn":"player08","bs":[{"eid":2,"b":5000,"crt":1765700004000}]}],"d1":6,"d2":5,"d3":4,"rs":"#1201{6-5-4}"""
            + """aZ09aZ09aZ09aZ09aZ09aZ09aZ09aZ09"}]""",
            TaiXiuMd5SimmsJsonWire.SessionDetail(new Md5Session(1201, opened, Md5, new Dice(6, 5, 4), Rs, bets)));
        // TKP5:128: ended false shows "Phiên lỗi - Hoàn tiền" in place of the dice; st still prints the time (TKP5:145-146).
        AssertFrame(
            """[5,{"cmd":2009,"sid":1202,"ended":false,"st":1765700000000,"md5":"0123456789abcdef0123456789abcdef","bs":"""
            + """[{"dn":"player08","bs":[{"eid":2,"b":5000,"crt":1765700004000}]}]}]""",
            TaiXiuMd5SimmsJsonWire.SessionDetail(new Md5Session(1202, opened, Md5, null, null, [bets[1]])));
        // TXM:847-850: a sid at or past the one shown says "Phiên chưa kết thúc" and reads nothing else.
        AssertFrame("""[5,{"cmd":2009,"sid":1203,"ended":false,"bs":[]}]""", Md5Wire.SessionNotEnded(1203));
    }

    /// <summary>
    /// The two refusals only Tài Xỉu MD5 has, in the words the lead approved on 2026-12-14 (M3b), the caps named with the round's own in
    /// vi-VN — at the default caps, the approved strings to the character —, in the MD5 window's error frame. The third, the fund's
    /// ("Phiên này đã đạt hạn mức nhận cược…"), is gone with the fund (the owner, 2026-12-17): the house pays out of its capital.
    /// </summary>
    [Fact]
    public void The_md5_refusals_read_as_the_lead_approved_them_with_the_rounds_caps()
    {
        var caps = new Md5Limits(500_000_000, 1_000_000_000);
        // FundExhausted (8) is gone, and its number is never reused: an old frame's 8 cannot come to mean another refusal.
        Assert.DoesNotContain("FundExhausted", Enum.GetNames<BetRefusal>());
        Assert.False(Enum.IsDefined((BetRefusal)8));
        Assert.Equal("Mức cược tối đa mỗi lần đặt là 500.000.000.", TaiXiuMessages.For(BetRefusal.AboveBetCap, 1_000, caps));
        Assert.Equal("Tổng cược mỗi phiên tối đa là 1.000.000.000.", TaiXiuMessages.For(BetRefusal.AboveRoundCap, 1_000, caps));
        Assert.Equal("Mức cược tối đa mỗi lần đặt là 2.000.", TaiXiuMessages.For(BetRefusal.AboveBetCap, 1_000, new Md5Limits(2_000, 3_000)));
        Assert.Equal("Tổng cược mỗi phiên tối đa là 3.000.", TaiXiuMessages.For(BetRefusal.AboveRoundCap, 1_000, new Md5Limits(2_000, 3_000)));
        // The family's words for the rest.
        Assert.Equal(TaiXiuMessages.BelowMinimum(1_000), TaiXiuMessages.For(BetRefusal.BelowMinimum, 1_000, caps));
        Assert.Equal(TaiXiuMessages.OtherSide, TaiXiuMessages.For(BetRefusal.OtherSide, 1_000, caps));
        AssertFrame(
            """[5,{"cmd":1,"c":2001,"mgs":"Mức cược tối đa mỗi lần đặt là 500.000.000."}]""",
            Md5Wire.BetRefused(TaiXiuMessages.For(BetRefusal.AboveBetCap, 1_000, caps)));
    }

    /// <summary><c>a</c> of 2002 (TXM:618-622): absent or false, not all-in; true, all-in; anything else a bet the client could not have sent.</summary>
    [Fact]
    public void The_all_in_flag_is_read_as_a_boolean_or_its_absence_and_nothing_else()
    {
        Assert.Equal((true, false), Read("""{"b":1000}"""));
        Assert.Equal((true, false), Read("""{"b":1000,"a":false}"""));
        Assert.Equal((true, true), Read("""{"b":1000,"a":true}"""));
        Assert.Equal((true, false), Read("""{"b":1000,"a":null}"""));
        Assert.False(Read("""{"b":1000,"a":"true"}""").Valid);
        Assert.False(Read("""{"b":1000,"a":1}""").Valid);

        static (bool Valid, bool AllIn) Read(string body) =>
            (TaiXiuMd5Bets.TryReadAllIn(JsonNode.Parse(body)!.AsObject(), out var allIn), allIn);
    }

    /// <summary>
    /// 2011, the lobby icon's snapshot (TXN5:254-283 = T103/TXMd5MinigameNode.ts; contract §3.10; step M3e): gS, rmT, tFB, tFP and each
    /// side's money <c>bs</c> — without it the bubble zeroes both totals (TXN5:263-281) — at every phase; the dice in the result phase alone
    /// with the round's own dice and rs, as the window's 2000. Never the md5, rs, wm or a player's own stake: the bubble reads none.
    /// </summary>
    [Fact]
    public void The_lobby_icons_snapshot_tells_the_clock_and_both_sides_money_and_the_dice_only_of_a_round_shown_with_its_own()
    {
        var betting = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Betting, 37_000, 50_000, 15_000, History, new TaiXiuSideTotals(1_940_000, 16), new TaiXiuSideTotals(2_500_000, 18),
            new TaiXiuOwnBet(TaiXiuMd5Wire.Xiu, 50_000), [], Md5: Md5);
        AssertFrame(
            """[5,{"cmd":2011,"gS":2,"rmT":37000,"tFB":50000,"tFP":15000,"bs":[{"eid":1,"v":1940000},{"eid":2,"v":2500000}]}]""",
            Md5Wire.LobbySnapshot(betting));

        var result = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Result, 12_000, 50_000, 15_000, [.. History, new TaiXiuPastResult(1201, 6, 5, 4)],
            new TaiXiuSideTotals(30_000, 1), new TaiXiuSideTotals(20_000, 1), new TaiXiuOwnBet(TaiXiuMd5Wire.Tai, 30_000, Returned: 59_400), [],
            Md5: Md5, ResultString: Rs);
        AssertFrame(
            """[5,{"cmd":2011,"gS":3,"rmT":12000,"tFB":50000,"tFP":15000,"bs":[{"eid":1,"v":30000},{"eid":2,"v":20000}],"d1":6,"d2":5,"d3":4}]""",
            Md5Wire.LobbySnapshot(result));

        // The window's rule (A_result_phase_snapshot_without_its_rounds_dice_or_rs_is_sent_as_waiting_never_as_a_result): without the round's
        // own dice, or its rs, gS 1 and no dice — never the round before shown as this one's.
        foreach (var partial in new[] { result with { History = History }, result with { ResultString = null } })
        {
            var body = Md5Wire.LobbySnapshot(partial)[1]!;
            Assert.Equal(1, body["gS"]!.GetValue<long>());
            Assert.Null(body["d1"]);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => Md5Wire.LobbySnapshot(betting with { RemainingMilliseconds = -1 }));
    }

    /// <summary>
    /// Tài Xỉu's 1015 to the MD5 bubble (TXN5:185-213; step M3e): a new round 2005 with nothing else — it counts from the tFB of its 2011 —,
    /// each side's money 2007 (no gBB, as the window's), the close 2006 with the dice alone — no rs, no money.
    /// </summary>
    [Fact]
    public void The_lobby_icons_updates_wrap_a_new_round_the_totals_and_the_close_dice_in_1015()
    {
        AssertFrame("""[5,{"cmd":1015,"d":{"cmd":2005}}]""", Md5Wire.LobbyNewRound());
        AssertFrame("""[5,{"cmd":1015,"d":{"cmd":2007,"bs":[{"eid":1,"v":1940000},{"eid":2,"v":2500000}]}}]""", Md5Wire.LobbyTotals(1_940_000, 2_500_000));
        AssertFrame("""[5,{"cmd":1015,"d":{"cmd":2006,"d1":6,"d2":5,"d3":4}}]""", Md5Wire.LobbyClose(6, 5, 4, matched: 20_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => Md5Wire.LobbyClose(0, 5, 4, 0));
    }

    [Fact]
    public void The_classic_wires_show_no_commitment_on_tai_xiu_100s_plugin()
    {
        foreach (ITaiXiuWire classic in new ITaiXiuWire[] { TaiXiuClassicSunwinWire.Instance, TaiXiuClassicSimmsJsonWire.Instance })
        {
            Assert.Equal((TaiXiuClassicWire.Plugin, false), (classic.Plugin, classic.ShowsCommitment));
            Assert.Throws<NotSupportedException>(() => classic.Committed(1, Md5));
            Assert.Throws<NotSupportedException>(() => classic.Revealed(new TaiXiuMd5Result(1, 2, 3, Rs, 0, 0), 0));
            Assert.Throws<NotSupportedException>(() => classic.RoundVoided());
        }
    }

    /// <summary>The frame as the client reads it in each codec — JSON text, and MessagePack converted to JSON — is <paramref name="expected"/>.</summary>
    private static void AssertFrame(string expected, JsonArray frame)
    {
        var json = JsonNode.Parse(WireCodec.EncodeJson(frame))!.ToJsonString(Letters);
        var messagePack = JsonNode.Parse(MessagePack.MessagePackSerializer.ConvertToJson(WireCodec.EncodeMessagePack(frame)))!.ToJsonString(Letters);
        Assert.Equal(expected, json);
        Assert.Equal(expected, messagePack);
    }
}
