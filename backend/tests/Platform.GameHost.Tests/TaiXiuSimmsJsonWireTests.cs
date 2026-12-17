using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.Protocol.TaiXiu.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu's frames on the generation-B wire (docs/cong/go88/HOP-DONG-TAI-XIU.md section 3; Pha 3 step 4a): every name the client
/// reads, character for character, beside Sunwin's — which the Sunwin wire keeps byte for byte, whatever the snapshot carries.
/// </summary>
public sealed class TaiXiuSimmsJsonWireTests
{
    private static readonly TaiXiuClassicSimmsJsonWire GenerationB = TaiXiuClassicSimmsJsonWire.Instance;
    private static readonly TaiXiuClassicSunwinWire Sunwin = TaiXiuClassicSunwinWire.Instance;

    private static readonly TaiXiuPastResult[] History = [new(1199, 3, 4, 5), new(1200, 1, 2, 6)];

    [Fact]
    public void A_snapshot_while_betting_is_sunwins_with_the_jackpot_label()
    {
        var snapshot = Betting(jackpot: 1_234_567_890);

        Assert.Equal(
            """[5,{"cmd":1005,"sid":1201,"gS":2,"rmT":37000,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6}],"gi":"""
            + """[{"aid":1,"B":{"tB":1940000,"tU":16},"S":{"tB":2500000,"tU":18},"b":{"eid":1,"v":50000}}],"cH":"""
            + """[{"fu":"player01","mgs":"tai"}],"tJpV":1234567890}]""",
            Json(GenerationB.Snapshot(snapshot)));
        // TXC:672-707: no dice at the root while betting — the client would take them for a result.
        Assert.Null(GenerationB.Snapshot(snapshot)[1]!["d1"]);
    }

    [Fact]
    public void A_snapshot_in_the_result_phase_carries_the_dice_at_its_root_and_what_the_round_returned_as_GX()
    {
        // The last of htr is this round (TaiXiuSnapshot.History): TXC:672-707 redraws the history and the totals only with d1..d3.
        var snapshot = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Result, 12_000, 50_000, 15_000, [.. History, new TaiXiuPastResult(1201, 6, 5, 4)],
            new TaiXiuSideTotals(30_000, 1), new TaiXiuSideTotals(20_000, 1), new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 20_000, Returned: 49_600), [],
            JackpotShown: 1_000_000_000);

        Assert.Equal(
            """[5,{"cmd":1005,"sid":1201,"gS":3,"rmT":12000,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6},{"sid":1201,"d1":6,"d2":5,"d3":4}],"gi":"""
            + """[{"aid":1,"B":{"tB":30000,"tU":1},"S":{"tB":20000,"tU":1},"b":{"eid":1,"v":20000,"GX":49600}}],"cH":[],"tJpV":1000000000,"d1":6,"d2":5,"d3":4}]""",
            Json(GenerationB.Snapshot(snapshot)));

        // Sunwin's client reads none of them: its frame is TaiXiuClassicFrames' alone.
        Assert.Equal(Json(TaiXiuClassicFrames.Snapshot(snapshot)), Json(Sunwin.Snapshot(snapshot)));
        Assert.DoesNotContain("tJpV", Json(Sunwin.Snapshot(snapshot)), StringComparison.Ordinal);
        Assert.DoesNotContain("GX", Json(Sunwin.Snapshot(snapshot)), StringComparison.Ordinal);
    }

    [Fact]
    public void A_result_phase_snapshot_whose_history_does_not_end_on_its_round_carries_no_dice()
    {
        var snapshot = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Result, 12_000, 50_000, 15_000, History, default, default, null, [], JackpotShown: 1_000_000_000);

        var body = GenerationB.Snapshot(snapshot)[1]!;
        Assert.Null(body["d1"]);
        Assert.Equal(1_000_000_000, body["tJpV"]!.GetValue<long>());
    }

    [Fact]
    public void Every_result_carries_the_jackpot_label_and_whether_the_round_popped_and_sunwins_carries_none()
    {
        // TXC:729 sets the label from every 1003; TXC:1193-1196 runs it there at the reveal. TXC:730-731: iJp the dragon once the dice
        // show (TXC:1197-1199, 1214-1227), jpV kept and never shown.
        Assert.Equal(
            """[5,{"cmd":1003,"d1":2,"d2":5,"d3":6,"tJpV":1000123456,"iJp":false,"jpV":0}]""",
            Json(GenerationB.Result(2, 5, 6, 1_000_123_456, null)));
        Assert.Equal(
            """[5,{"cmd":1003,"d1":6,"d2":6,"d3":6,"tJpV":1000000000,"iJp":true,"jpV":2000200}]""",
            Json(GenerationB.Result(6, 6, 6, 1_000_000_000, 2_000_200)));
        Assert.Equal("""[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""", Json(Sunwin.Result(2, 5, 6, null, null)));
        Assert.Equal(Hex(TaiXiuClassicFrames.Result(6, 6, 6)), Hex(Sunwin.Result(6, 6, 6, 1_000_000_000, 2_000_200)));
    }

    [Fact]
    public void A_frame_that_shows_the_jackpot_refuses_to_be_built_without_one()
    {
        Assert.True(GenerationB.ShowsJackpot);
        Assert.False(Sunwin.ShowsJackpot);
        Assert.Throws<InvalidOperationException>(() => GenerationB.Result(2, 5, 6, null, null));
        Assert.Throws<InvalidOperationException>(() => GenerationB.Snapshot(Betting(jackpot: null)));
        // A pop of nothing is no pop: never "iJp":true with a jpV of 0.
        Assert.Throws<ArgumentOutOfRangeException>(() => GenerationB.Result(6, 6, 6, 1_000_000_000, 0));
    }

    [Fact]
    public void A_jackpot_history_lists_each_pop_as_the_popup_reads_it_on_the_business_clock()
    {
        var page = new TaiXiuJackpotPage(
            [
                new TaiXiuJackpotPopLine(1201, TaiXiuClassicWire.Tai, 2_001_400, new DateTimeOffset(2026, 12, 14, 17, 5, 9, TimeSpan.Zero), 70_000,
                    [new("crowdname801", 30_000, 857_743), new("genbtxshow1", 30_000, 857_743), new("bot01", 10_000, 285_914)]),
                new TaiXiuJackpotPopLine(1190, TaiXiuClassicWire.Xiu, 1_000_200, new DateTimeOffset(2026, 12, 13, 23, 59, 59, TimeSpan.Zero), 10_000,
                    [new("genbtxshow2", 10_000, 1_000_200)]),
            ],
            TaiPops: 3,
            XiuPops: 1);

        // LSH:40-46, ILSH:18-89 (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.8): eid a word, tB every name's match, T the business clock's text —
        // 17:05:09 UTC is 00:05:09 of the next day in Asia/Ho_Chi_Minh; pBig, pSl the sides' shares in whole percents (3 and 1: 75, 25).
        Assert.Equal(
            """[5,{"cmd":1013,"jpL":[{"sid":1201,"eid":"Tài","tB":70000,"tJpV":2001400,"us":["""
            + """{"u":"crowdname801","jpV":857743,"tB":30000},{"u":"genbtxshow1","jpV":857743,"tB":30000},{"u":"bot01","jpV":285914,"tB":10000}],"T":"15/12/2026"""
            + """ 00:05:09"},{"sid":1190,"eid":"Xỉu","tB":10000,"tJpV":1000200,"us":[{"u":"genbtxshow2","jpV":1000200,"tB":10000}],"T":"14/12/2026"""
            + """ 06:59:59"}],"pBig":75,"pSl":25}]""",
            Unescaped(GenerationB.JackpotHistory(page, Calendar)));
        // The item compares eid, lower-cased, with "tài" (ILSH:26): the word itself, never an escape the client would not read back.
        Assert.Equal("tài", JsonNode.Parse(Json(GenerationB.JackpotHistory(page, Calendar)))![1]!["jpL"]![0]!["eid"]!.GetValue<string>().ToLowerInvariant());
    }

    [Theory]
    [InlineData(1, 2, 33, 67)]
    [InlineData(2, 1, 67, 33)]
    [InlineData(1, 0, 100, 0)]
    [InlineData(0, 1, 0, 100)]
    [InlineData(3, 1, 75, 25)]
    [InlineData(1, 1, 50, 50)]
    [InlineData(1, 5, 17, 83)]
    [InlineData(2, 1_000, 0, 100)]
    // Each exactly half a point over: the side with fewer pops takes the point, whichever it is.
    [InlineData(1, 7, 13, 87)]
    [InlineData(7, 1, 87, 13)]
    [InlineData(1, 199, 1, 99)]
    [InlineData(199, 1, 99, 1)]
    public void A_jackpot_history_tells_each_sides_share_of_the_pops_in_whole_percents_that_add_up_to_100(long tai, long xiu, long taiPercent, long xiuPercent)
    {
        Assert.Equal((taiPercent, xiuPercent), TaiXiuClassicSimmsJsonWire.PopPercents(tai, xiu));
    }

    [Fact]
    public void Every_count_of_pops_prints_two_whole_percents_adding_up_to_100_each_within_a_point_of_its_share()
    {
        var checkedPairs = 0;
        for (var tai = 0L; tai <= 120; tai++)
        {
            for (var xiu = 0L; xiu <= 120; xiu++)
            {
                if (tai + xiu == 0)
                {
                    continue;
                }

                var (taiPercent, xiuPercent) = TaiXiuClassicSimmsJsonWire.PopPercents(tai, xiu);
                Assert.Equal(100, taiPercent + xiuPercent);
                // |percent − 100·pops/total| < 1, in whole numbers.
                Assert.True(Math.Abs((taiPercent * (tai + xiu)) - (100 * tai)) < tai + xiu, $"{tai}/{xiu} ⇒ {taiPercent}");
                Assert.Equal((xiuPercent, taiPercent), TaiXiuClassicSimmsJsonWire.PopPercents(xiu, tai));
                // LSH:42-44: what the popup prints, 100·pBig/(pBig+pSl) and 100 less it, is the whole number itself.
                var shown = 100.0 * taiPercent / (taiPercent + xiuPercent);
                Assert.Equal(taiPercent, shown);
                Assert.Equal(xiuPercent, 100 - shown);
                checkedPairs++;
            }
        }

        Assert.Equal((121 * 121) - 1, checkedPairs);
    }

    [Fact]
    public void A_jackpot_history_that_lists_pops_and_counts_none_or_less_than_none_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => TaiXiuClassicSimmsJsonWire.PopPercents(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicSimmsJsonWire.PopPercents(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => TaiXiuClassicSimmsJsonWire.PopPercents(2, -1));
        var pop = new TaiXiuJackpotPopLine(1, TaiXiuClassicWire.Tai, 1, DateTimeOffset.UnixEpoch, 1, []);
        Assert.Throws<InvalidOperationException>(() => GenerationB.JackpotHistory(new TaiXiuJackpotPage([pop], 0, 0), Calendar));
    }

    [Fact]
    public void A_jackpot_history_with_no_pop_carries_nothing_else_and_sunwin_has_none()
    {
        // TXC:815-817: jpL empty ⇒ "Chưa có lịch sử nổ hũ", the loading overlay down, nothing else read.
        Assert.Equal("""[5,{"cmd":1013,"jpL":[]}]""", Json(GenerationB.JackpotHistory(null, Calendar)));
        Assert.Equal("""[5,{"cmd":1013,"jpL":[]}]""", Json(GenerationB.JackpotHistory(new TaiXiuJackpotPage([], 4, 2), Calendar)));
        Assert.Throws<InvalidOperationException>(() => GenerationB.JackpotHistory(
            new TaiXiuJackpotPage([new TaiXiuJackpotPopLine(1, 3, 1, DateTimeOffset.UnixEpoch, 1, [])], 0, 0), Calendar));
        Assert.Throws<NotSupportedException>(() => Sunwin.JackpotHistory(null, Calendar));
    }

    [Theory]
    [InlineData("""{"aid":"1","L":1,"S":0}""", 0, 1)]
    [InlineData("""{"aid":"1","L":1,"S":7}""", 7, 1)]
    [InlineData("""{"aid":1,"L":3,"S":2}""", 6, 3)]
    [InlineData("""{"aid":"1"}""", 0, 100)]
    public void The_jackpot_historys_page_is_read_as_the_client_writes_it(string body, int skip, int take)
    {
        // TRH:62-74: {cmd:"1013",aid:"1",L,S} — S the page less one, L a page's pops; the short form without them means the first 100.
        Assert.True(TaiXiuClassicJackpotHistoryCommand.TryReadPage(GenerationB, JsonNode.Parse(body)!.AsObject(), out var skipped, out var taken));
        Assert.Equal((skip, take), (skipped, taken));
    }

    [Theory]
    [InlineData("""{"aid":"2","L":1,"S":0}""")]
    [InlineData("""{"L":1,"S":0}""")]
    [InlineData("""{"aid":"1","L":0,"S":0}""")]
    [InlineData("""{"aid":"1","L":101,"S":0}""")]
    [InlineData("""{"aid":"1","L":1,"S":-1}""")]
    [InlineData("""{"aid":"1","L":"x","S":0}""")]
    [InlineData("""{"aid":"1","L":100,"S":30000000}""")]
    public void A_jackpot_history_page_the_client_could_not_have_sent_is_none(string body)
    {
        Assert.False(TaiXiuClassicJackpotHistoryCommand.TryReadPage(GenerationB, JsonNode.Parse(body)!.AsObject(), out _, out _));
    }

    [Fact]
    public void An_error_says_where_it_is_shown_a_refused_bet_1001_anything_else_1005()
    {
        // MGN:943-968: c 1001 unlocks the bet button (TXC:213-214); c 1005 is the window's toast.
        Assert.Equal("""[5,{"cmd":1,"mgs":"x","c":1001}]""", Json(GenerationB.BetRefused("x")));
        Assert.Equal("""[5,{"cmd":1,"mgs":"x","c":1005}]""", Json(GenerationB.Error("x")));
        Assert.Equal(Hex(TaiXiuClassicFrames.Error("x")), Hex(Sunwin.BetRefused("x")));
        Assert.Equal(Hex(TaiXiuClassicFrames.Error("x")), Hex(Sunwin.Error("x")));
    }

    [Fact]
    public void A_session_not_ended_names_its_session_and_an_empty_bet_list()
    {
        // TXC:800-814: "Phiên chưa kết thúc" for a sid at or past the one shown; bs read whatever it is told.
        Assert.Equal("""[5,{"cmd":1007,"ended":false,"sid":1201,"bs":[]}]""", Json(GenerationB.SessionNotEnded(1201)));
        Assert.Equal(Hex(TaiXiuClassicFrames.SessionNotEnded()), Hex(Sunwin.SessionNotEnded(1201)));
    }

    [Fact]
    public void A_chat_line_told_live_is_a_players_line()
    {
        // TXC:772-799: c === 0 is a player's line; anything else a red system line.
        Assert.Equal("""[5,{"cmd":1011,"fu":"player01","mgs":"tai","c":0}]""", Json(GenerationB.Chat("player01", "tai")));
        Assert.Equal(Hex(TaiXiuClassicFrames.Chat("player01", "tai")), Hex(Sunwin.Chat("player01", "tai")));
    }

    [Fact]
    public void The_frames_the_generation_b_client_reads_as_sunwins_are_sunwins_byte_for_byte()
    {
        TaiXiuSessionBet[] bets = [new(TaiXiuClassicWire.Tai, "player01", 50_000, 0, 1_791_000_001_000)];
        foreach (var wire in new ITaiXiuWire[] { GenerationB, Sunwin })
        {
            Assert.Equal(Hex(TaiXiuClassicFrames.NewRound(1201)), Hex(wire.NewRound(1201)));
            Assert.Equal(Hex(TaiXiuClassicFrames.SettlementForBettor(120_780, 0, 61_000, 1_951_000)), Hex(wire.SettlementForBettor(120_780, 0, 61_000, 1_951_000)));
            Assert.Equal(Hex(TaiXiuClassicFrames.SettlementForWatcher(1_951_000)), Hex(wire.SettlementForWatcher(1_951_000)));
            Assert.Equal(
                Hex(TaiXiuClassicFrames.Totals(new TaiXiuSideTotals(1, 2), new TaiXiuSideTotals(3, 4))),
                Hex(wire.Totals(new TaiXiuSideTotals(1, 2), new TaiXiuSideTotals(3, 4))));
            Assert.Equal(Hex(TaiXiuClassicFrames.BetAccepted(TaiXiuClassicWire.Xiu, 61_000, 1_951_000, 16)), Hex(wire.BetAccepted(TaiXiuClassicWire.Xiu, 61_000, 1_951_000, 16)));
            Assert.Equal(
                Hex(TaiXiuClassicFrames.SessionDetail(1201, 2, 5, 6, 1_791_000_000_000, bets)),
                Hex(wire.SessionDetail(1201, 2, 5, 6, 1_791_000_000_000, bets)));
            Assert.Equal(Hex(TaiXiuClassicFrames.BetHistory([])), Hex(wire.BetHistory([])));
        }

        // Sunwin's snapshot, even one carrying a jackpot, is TaiXiuClassicFrames' own.
        Assert.Equal(Hex(TaiXiuClassicFrames.Snapshot(Betting(jackpot: 5))), Hex(Sunwin.Snapshot(Betting(jackpot: 5))));
    }

    [Fact]
    public void The_lobby_icons_frames_are_read_as_its_node_reads_them_with_dice_in_the_result_phase_alone()
    {
        Assert.True(GenerationB.ShowsLobby);
        // TXN:221-229 (T095/TXMinigameNode.ts): gS, rmT, tFP — no money, and no die before the result phase (CLAUDE.md rule 17).
        Assert.Equal("""[5,{"cmd":1016,"gS":2,"rmT":37000,"tFP":15000}]""", Json(GenerationB.LobbySnapshot(Betting(jackpot: 1))));
        var result = new TaiXiuSnapshot(
            1201, TaiXiuPhase.Result, 12_000, 50_000, 15_000, [.. History, new TaiXiuPastResult(1201, 6, 5, 4)], default, default, null, []);
        Assert.Equal("""[5,{"cmd":1016,"gS":3,"rmT":12000,"tFP":15000,"d1":6,"d2":5,"d3":4}]""", Json(GenerationB.LobbySnapshot(result)));
        // A result phase whose history does not end on its round, a round refunded: no dice.
        Assert.Equal("""[5,{"cmd":1016,"gS":3,"rmT":12000,"tFP":15000}]""", Json(GenerationB.LobbySnapshot(result with { History = History })));
        Assert.Equal(
            """[5,{"cmd":1016,"gS":1,"rmT":0,"tFP":15000}]""",
            Json(GenerationB.LobbySnapshot(result with { Phase = TaiXiuPhase.Waiting, RemainingMilliseconds = 0 })));

        // TXN:242-260: 1015's d, by its cmd.
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1002}}]""", Json(GenerationB.LobbyNewRound()));
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1008,"bTB":30000,"sTB":20000}}]""", Json(GenerationB.LobbyTotals(30_000, 20_000)));
        Assert.Equal("""[5,{"cmd":1015,"d":{"cmd":1004,"d1":2,"d2":5,"d3":6,"gBB":20000}}]""", Json(GenerationB.LobbyClose(2, 5, 6, 20_000)));
    }

    [Fact]
    public void Sunwins_wire_tells_its_lobby_nothing()
    {
        Assert.False(Sunwin.ShowsLobby);
        Assert.Throws<NotSupportedException>(() => Sunwin.LobbySnapshot(Betting(jackpot: null)));
        Assert.Throws<NotSupportedException>(() => Sunwin.LobbyNewRound());
        Assert.Throws<NotSupportedException>(() => Sunwin.LobbyTotals(1, 2));
        Assert.Throws<NotSupportedException>(() => Sunwin.LobbyClose(1, 2, 3, 4));
    }

    [Fact]
    public void A_number_is_read_as_the_client_writes_it_strings_of_digits_on_generation_b_only()
    {
        // TRH:54-61: the 1007 request's sid and aid are strings.
        Assert.True(GenerationB.TryReadNumber(JsonValue.Create("1201"), out var sid));
        Assert.Equal(1201, sid);
        Assert.True(GenerationB.TryReadNumber(JsonNode.Parse("1201"), out sid));
        Assert.Equal(1201, sid);
        Assert.False(Sunwin.TryReadNumber(JsonValue.Create("1201"), out _));
        Assert.True(Sunwin.TryReadNumber(JsonNode.Parse("1201"), out sid));
        Assert.Equal(1201, sid);
    }

    private static TaiXiuSnapshot Betting(long? jackpot) => new(
        Sid: 1201,
        Phase: TaiXiuPhase.Betting,
        RemainingMilliseconds: 37_000,
        BettingMilliseconds: 50_000,
        PayingMilliseconds: 15_000,
        History: History,
        Tai: new TaiXiuSideTotals(1_940_000, 16),
        Xiu: new TaiXiuSideTotals(2_500_000, 18),
        Own: new TaiXiuOwnBet(TaiXiuClassicWire.Tai, 50_000),
        Chat: [new TaiXiuChatLine("player01", "tai")],
        JackpotShown: jackpot);

    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    /// <summary>The frame's JSON as the wire writes it, read back and written with its letters as they are (no \u escapes).</summary>
    private static string Unescaped(JsonArray frame) =>
        JsonNode.Parse(Json(frame))!.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
