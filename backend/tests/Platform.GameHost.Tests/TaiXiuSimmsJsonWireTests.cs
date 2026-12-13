using System.Text;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.TaiXiu;
using Platform.Protocol;
using Platform.Protocol.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu's frames on the generation-B wire (docs/cong/go88/HOP-DONG-TAI-XIU.md section 3; Pha 3 step 4a): every name the client
/// reads, character for character, beside Sunwin's — which the Sunwin wire keeps byte for byte, whatever the snapshot carries.
/// </summary>
public sealed class TaiXiuSimmsJsonWireTests
{
    private static readonly TaiXiuSimmsJsonWire GenerationB = TaiXiuSimmsJsonWire.Instance;
    private static readonly TaiXiuSunwinWire Sunwin = TaiXiuSunwinWire.Instance;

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
            new TaiXiuSideTotals(30_000, 1), new TaiXiuSideTotals(20_000, 1), new TaiXiuOwnBet(TaiXiuWire.Tai, 20_000, Returned: 49_600), [],
            JackpotShown: 1_000_000_000);

        Assert.Equal(
            """[5,{"cmd":1005,"sid":1201,"gS":3,"rmT":12000,"tFB":50000,"tFP":15000,"htr":"""
            + """[{"sid":1199,"d1":3,"d2":4,"d3":5},{"sid":1200,"d1":1,"d2":2,"d3":6},{"sid":1201,"d1":6,"d2":5,"d3":4}],"gi":"""
            + """[{"aid":1,"B":{"tB":30000,"tU":1},"S":{"tB":20000,"tU":1},"b":{"eid":1,"v":20000,"GX":49600}}],"cH":[],"tJpV":1000000000,"d1":6,"d2":5,"d3":4}]""",
            Json(GenerationB.Snapshot(snapshot)));

        // Sunwin's client reads none of them: its frame is TaiXiuFrames' alone.
        Assert.Equal(Json(TaiXiuFrames.Snapshot(snapshot)), Json(Sunwin.Snapshot(snapshot)));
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
    public void Every_result_carries_the_jackpot_label_and_sunwins_carries_none()
    {
        // TXC:729 sets the label from every 1003; TXC:1193-1196 runs it there at the reveal.
        Assert.Equal("""[5,{"cmd":1003,"d1":2,"d2":5,"d3":6,"tJpV":1000123456}]""", Json(GenerationB.Result(2, 5, 6, 1_000_123_456)));
        Assert.Equal("""[5,{"cmd":1003,"d1":2,"d2":5,"d3":6}]""", Json(Sunwin.Result(2, 5, 6, null)));
        Assert.Equal(Hex(TaiXiuFrames.Result(2, 5, 6)), Hex(Sunwin.Result(2, 5, 6, 1_000_123_456)));
    }

    [Fact]
    public void A_frame_that_shows_the_jackpot_refuses_to_be_built_without_one()
    {
        Assert.True(GenerationB.ShowsJackpot);
        Assert.False(Sunwin.ShowsJackpot);
        Assert.Throws<InvalidOperationException>(() => GenerationB.Result(2, 5, 6, null));
        Assert.Throws<InvalidOperationException>(() => GenerationB.Snapshot(Betting(jackpot: null)));
    }

    [Fact]
    public void An_error_says_where_it_is_shown_a_refused_bet_1001_anything_else_1005()
    {
        // MGN:943-968: c 1001 unlocks the bet button (TXC:213-214); c 1005 is the window's toast.
        Assert.Equal("""[5,{"cmd":1,"mgs":"x","c":1001}]""", Json(GenerationB.BetRefused("x")));
        Assert.Equal("""[5,{"cmd":1,"mgs":"x","c":1005}]""", Json(GenerationB.Error("x")));
        Assert.Equal(Hex(TaiXiuFrames.Error("x")), Hex(Sunwin.BetRefused("x")));
        Assert.Equal(Hex(TaiXiuFrames.Error("x")), Hex(Sunwin.Error("x")));
    }

    [Fact]
    public void A_session_not_ended_names_its_session_and_an_empty_bet_list()
    {
        // TXC:800-814: "Phiên chưa kết thúc" for a sid at or past the one shown; bs read whatever it is told.
        Assert.Equal("""[5,{"cmd":1007,"ended":false,"sid":1201,"bs":[]}]""", Json(GenerationB.SessionNotEnded(1201)));
        Assert.Equal(Hex(TaiXiuFrames.SessionNotEnded()), Hex(Sunwin.SessionNotEnded(1201)));
    }

    [Fact]
    public void A_chat_line_told_live_is_a_players_line()
    {
        // TXC:772-799: c === 0 is a player's line; anything else a red system line.
        Assert.Equal("""[5,{"cmd":1011,"fu":"player01","mgs":"tai","c":0}]""", Json(GenerationB.Chat("player01", "tai")));
        Assert.Equal(Hex(TaiXiuFrames.Chat("player01", "tai")), Hex(Sunwin.Chat("player01", "tai")));
    }

    [Fact]
    public void The_frames_the_generation_b_client_reads_as_sunwins_are_sunwins_byte_for_byte()
    {
        TaiXiuSessionBet[] bets = [new(TaiXiuWire.Tai, "player01", 50_000, 0, 1_791_000_001_000)];
        foreach (var wire in new ITaiXiuWire[] { GenerationB, Sunwin })
        {
            Assert.Equal(Hex(TaiXiuFrames.NewRound(1201)), Hex(wire.NewRound(1201)));
            Assert.Equal(Hex(TaiXiuFrames.SettlementForBettor(120_780, 0, 61_000, 1_951_000)), Hex(wire.SettlementForBettor(120_780, 0, 61_000, 1_951_000)));
            Assert.Equal(Hex(TaiXiuFrames.SettlementForWatcher(1_951_000)), Hex(wire.SettlementForWatcher(1_951_000)));
            Assert.Equal(
                Hex(TaiXiuFrames.Totals(new TaiXiuSideTotals(1, 2), new TaiXiuSideTotals(3, 4))),
                Hex(wire.Totals(new TaiXiuSideTotals(1, 2), new TaiXiuSideTotals(3, 4))));
            Assert.Equal(Hex(TaiXiuFrames.BetAccepted(TaiXiuWire.Xiu, 61_000, 1_951_000, 16)), Hex(wire.BetAccepted(TaiXiuWire.Xiu, 61_000, 1_951_000, 16)));
            Assert.Equal(
                Hex(TaiXiuFrames.SessionDetail(1201, 2, 5, 6, 1_791_000_000_000, bets)),
                Hex(wire.SessionDetail(1201, 2, 5, 6, 1_791_000_000_000, bets)));
            Assert.Equal(Hex(TaiXiuFrames.BetHistory([])), Hex(wire.BetHistory([])));
        }

        // Sunwin's snapshot, even one carrying a jackpot, is TaiXiuFrames' own.
        Assert.Equal(Hex(TaiXiuFrames.Snapshot(Betting(jackpot: 5))), Hex(Sunwin.Snapshot(Betting(jackpot: 5))));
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
        Own: new TaiXiuOwnBet(TaiXiuWire.Tai, 50_000),
        Chat: [new TaiXiuChatLine("player01", "tai")],
        JackpotShown: jackpot);

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    private static string Hex(JsonArray frame) => BitConverter.ToString(WireCodec.EncodeMessagePack(frame));
}
