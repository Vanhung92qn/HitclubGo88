using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.Classic;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.Infrastructure.Games.Aviator;
using Platform.Protocol;
using Platform.Protocol.Aviator.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator Classic's frames on the generation-B wire (docs/cong/go88/HOP-DONG-AVIATOR.md §5): every name its client reads, character for
/// character, as JSON — the minigame socket speaks nothing else (§2). And the rate a 100009 carries against the client's own clock (§6).
/// </summary>
public sealed class AviatorClassicFramesTests
{
    [Fact]
    public void A_snapshot_in_flight_spells_every_name_the_client_reads_and_says_how_long_the_bird_has_flown()
    {
        var snapshot = new AviatorClassicSnapshot(
            Sid: 77,
            AviatorClassicPhase.Flying,
            RemainingMs: 0,
            BettingMs: 8_000,
            Bets: [new AviatorClassicBetLine("9", 1, "An", 5_000)],
            CashedOut: [new AviatorClassicCashLine("12", 2, "Binh", 1_000, 150, 1_500)],
            Staked: 6_000,
            Won: 1_500,
            Results: [100, 235, 119_727],
            Chat: [new AviatorClassicChatLine("An", "hi")],
            Own: [new AviatorClassicOwnBet(5_000, 1, 0, 235)],
            FlownMs: 12_500,
            JackpotLit: false,
            Jackpot: 50_000_000);
        Assert.Equal(
            """[5,{"cmd":100000,"sid":77,"gS":3,"rmT":0,"tFB":8000,"op":[{"uid":"9","eid":1,"dn":"An","b":5000},{"eid":2,"uid":"12","dn":"Binh","b":1000,"odd":1.5,"wm":1500}],"b":6000,"htr":[{"odd":1},{"odd":2.35},{"odd":1197.27}],"cH":[{"fu":"An","mgs":"hi"}],"tWA":1500,"iJp":false,"pP":[{"b":5000,"eid":1,"wm":0,"aOdd":2.35}],"cCUCO":12500,"eI":{"jp":50000000,"mOdd":1000}}]""",
            Json(AviatorClassicFrames.Snapshot(snapshot)));
    }

    [Fact]
    public void A_snapshot_after_the_crash_has_no_own_bets_and_one_without_the_jackpot_has_no_eI()
    {
        var snapshot = new AviatorClassicSnapshot(78, AviatorClassicPhase.Crashed, 0, 8_000, [], [], 0, 0, [130], [], [new AviatorClassicOwnBet(1_000, 1, 0, null)], null, false, null);
        Assert.Equal(
            """[5,{"cmd":100000,"sid":78,"gS":4,"rmT":0,"tFB":8000,"op":[],"b":0,"htr":[{"odd":1.3}],"cH":[],"tWA":0,"iJp":false}]""",
            Json(AviatorClassicFrames.Snapshot(snapshot)));

        // Betting: pP always — the client resets both panels on an empty one (AC:232-234); an own bet with no automatic rate says 0.
        Assert.Equal(
            """[5,{"cmd":100000,"sid":79,"gS":2,"rmT":4321,"tFB":8000,"op":[],"b":0,"htr":[],"cH":[],"tWA":0,"iJp":false,"pP":[{"b":1000,"eid":1,"wm":0,"aOdd":0}]}]""",
            Json(AviatorClassicFrames.Snapshot(snapshot with { Sid = 79, Phase = AviatorClassicPhase.Betting, RemainingMs = 4_321, Results = [] })));
    }

    [Fact]
    public void The_rounds_beat_spells_what_the_client_reads()
    {
        Assert.Equal("""[5,{"cmd":100005,"sid":77}]""", Json(AviatorClassicFrames.StartBetting(77)));
        Assert.Equal("""[5,{"cmd":100006}]""", Json(AviatorClassicFrames.StartCashOut(null)));
        Assert.Equal("""[5,{"cmd":100006,"eI":{"jp":50325000}}]""", Json(AviatorClassicFrames.StartCashOut(50_325_000)));
        Assert.Equal(
            """[5,{"cmd":100008,"ps":[{"uid":"9","eid":2,"dn":"An","b":5000}],"tB":12000}]""",
            Json(AviatorClassicFrames.UpdateBetting([new AviatorClassicBetLine("9", 2, "An", 5_000)], 12_000)));

        // ps always, empty or not: AC:444 reads its length unguarded.
        Assert.Equal("""[5,{"cmd":100009,"odd":1.05,"tWA":0,"ps":[]}]""", Json(AviatorClassicFrames.UpdateCashOut(105, 0, [])));
        Assert.Equal(
            """[5,{"cmd":100009,"odd":2.4,"tWA":7500,"ps":[{"eid":1,"uid":"9","dn":"An","b":5000,"odd":1.5,"wm":7500}]}]""",
            Json(AviatorClassicFrames.UpdateCashOut(240, 7_500, [new AviatorClassicCashLine("9", 1, "An", 5_000, 150, 7_500)])));

        // odd always at the crash and the end (AC:494); never iJp at the crash.
        Assert.Equal("""[5,{"cmd":100007,"odd":1.3,"tWA":7500}]""", Json(AviatorClassicFrames.EndGame(130, 7_500)));
        Assert.Equal("""[5,{"cmd":100016,"odd":1.3,"tWA":7500}]""", Json(AviatorClassicFrames.EndGameReal(130, 7_500)));
        Assert.Equal(
            """[5,{"cmd":100016,"odd":1197.27,"tWA":0,"iJp":true,"eI":{"jp":50000000}}]""",
            Json(AviatorClassicFrames.EndGameReal(119_727, 0, popped: true, jackpot: 50_000_000)));
        Assert.Equal(
            """[5,{"cmd":100016,"odd":1197.27,"tWA":0,"iJp":true,"etW":{"bM":3250000},"eI":{"jp":50000000}}]""",
            Json(AviatorClassicFrames.EndGameReal(119_727, 0, popped: true, jackpot: 50_000_000, share: 3_250_000)));
    }

    [Fact]
    public void A_players_own_frames_spell_what_the_client_reads()
    {
        Assert.Equal("""[5,{"cmd":100002,"eid":2,"b":10000}]""", Json(AviatorClassicFrames.BetTaken(2, 10_000)));
        Assert.Equal(
            """[5,{"cmd":100003,"eid":1,"uid":"9","dn":"An","b":10000,"odd":1.17,"wm":11700}]""",
            Json(AviatorClassicFrames.CashedOut(new AviatorClassicCashLine("9", 1, "An", 10_000, 117, 11_700))));
        Assert.Equal("""[5,{"cmd":100010,"c":0,"fu":"An","mgs":"hi"}]""", Json(AviatorClassicFrames.Chat(new AviatorClassicChatLine("An", "hi"))));

        // jpl always an array (AC:323).
        Assert.Equal("""[5,{"cmd":100014,"jpl":[]}]""", Json(AviatorClassicFrames.JackpotHistory([])));
        Assert.Equal(
            """[5,{"cmd":100014,"jpl":[{"sid":77,"jpa":50000000,"tfeg":"16/12/2026 10:54:20","ps":[{"dn":"An","jpa":30000000},{"dn":"Binh","jpa":20000000}]}]}]""",
            Json(AviatorClassicFrames.JackpotHistory(
                [new AviatorClassicJackpotPopShown(77, 50_000_000, "16/12/2026 10:54:20", [new("An", 30_000_000), new("Binh", 20_000_000)])])));

        // The error frame: never a c (HOP-DONG-TREN-DUOI.md §3.6).
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""[5,{"cmd":1,"mgs":"Máy bay đã nổ"}]"""),
            JsonNode.Parse(Json(AviatorClassicFrames.Error(AviatorClassicMessages.Crashed)))));
    }

    [Fact]
    public void Two_decimals_go_out_as_the_number_they_are()
    {
        // Through decimal: 105 is 1.05, never 1.0500000000000000444.
        foreach (var (hundredths, text) in new[] { (100, "1"), (101, "1.01"), (105, "1.05"), (110, "1.1"), (999, "9.99"), (119_727, "1197.27"), (200_000, "2000") })
        {
            Assert.Equal(text, AviatorClassicFrames.RateOf(hundredths).ToString(CultureInfo.InvariantCulture));
        }

        Assert.Equal("123", AviatorClassicFrames.Uid(123));
    }

    /// <summary>
    /// 🔴 The client sets its flight's clock from each 100009 (AC:286-291, 437-438): <c>calTimeFly(odd) = round(ln(odd) / 6e-5)</c>
    /// (AC:648-650). For EVERY millisecond of a flight up to the cap, the odd told at that moment puts the client's clock at most 166 ms
    /// behind it, never ahead: it never shows a rate the bird has not reached (§6).
    /// </summary>
    [Fact]
    public void Every_moments_odd_puts_the_clients_clock_behind_the_flight_never_ahead()
    {
        var curve = ClassicRules.Curve;
        var full = curve.MsOf(curve.Cap);
        Assert.InRange(full, 126_000, 127_000);
        long worst = 0;
        for (var ms = 0L; ms <= full; ms++)
        {
            var odd = AviatorClassicFrames.RateOf(curve.AtMs(ms));
            var client = ClientTimeFly(odd);
            Assert.True(client <= ms && client >= ms - 166, $"At {ms} ms the odd {odd} puts the client at {client} ms.");
            worst = Math.Max(worst, ms - client);
        }

        // It looked at the curve: the rounding is felt at ×1.00.
        Assert.InRange(worst, 100, 166);
    }

    [Fact]
    public void A_snapshot_shows_the_phase_the_round_is_in()
    {
        var opens = new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);
        var round = new AviatorRoundView(
            1, 7, AviatorRoundStatus.Open, opens, opens.AddSeconds(8), opens.AddSeconds(9), 1_000, 3_000, 0, null, null, null, null, null, opens.AddSeconds(3));
        Assert.Equal((AviatorClassicPhase.Betting, 5_000L, (long?)null), AviatorClassicNarrator.PhaseOf(round, round.Clock, alive: null));
        Assert.Equal((AviatorClassicPhase.Betting, 0L, (long?)null), AviatorClassicNarrator.PhaseOf(round, opens.AddSeconds(9), alive: null));

        // Closed on the ground: no more bets, the bird not up.
        var closed = round with { Status = AviatorRoundStatus.Closed };
        Assert.Equal((AviatorClassicPhase.Betting, 0L, (long?)null), AviatorClassicNarrator.PhaseOf(closed, opens.AddSeconds(8.5), alive: null));

        // In the air: the flight up to the last look that saw the bird alive, the clock past it not counted; no look yet, the take-off.
        var flying = closed with { FlyingAt = opens.AddSeconds(9) };
        Assert.Equal((AviatorClassicPhase.Flying, 0L, (long?)12_345), AviatorClassicNarrator.PhaseOf(flying, opens.AddSeconds(9).AddMilliseconds(12_400), opens.AddSeconds(9).AddMilliseconds(12_345)));
        Assert.Equal((AviatorClassicPhase.Flying, 0L, (long?)0), AviatorClassicNarrator.PhaseOf(flying, opens.AddSeconds(9).AddMilliseconds(12_400), alive: null));

        var settled = flying with { Status = AviatorRoundStatus.Settled, CrashMs = 4_373, CrashRate = 130, SettledAt = opens.AddSeconds(14) };
        Assert.Equal((AviatorClassicPhase.Crashed, 0L, (long?)null), AviatorClassicNarrator.PhaseOf(settled, opens.AddSeconds(15), alive: null));

        Assert.Equal((AviatorClassicPhase.Betting, 0L, (long?)null), AviatorClassicNarrator.PhaseOf(flying with { Status = AviatorRoundStatus.Voided }, opens.AddSeconds(20), alive: null));
    }

    /// <summary>
    /// 🔴 An ordinary round crashes at ×900 at most; its driver settles it late, 1.76 s: the clock then is past ×1,000, where the client
    /// lights the jackpot (<c>iJp</c>, AC:231). A snapshot asked meanwhile shows the flight up to the last look that saw the bird alive.
    /// </summary>
    [Fact]
    public void A_snapshot_of_a_round_whose_settle_is_late_shows_no_flight_past_the_last_look_that_saw_it_alive()
    {
        var curve = ClassicRules.Curve;
        var crashMs = curve.MsOf(ClassicRules.OrdinaryCeiling);
        var flyingAt = new DateTimeOffset(2026, 12, 16, 3, 0, 0, TimeSpan.Zero);
        var late = flyingAt.AddMilliseconds(crashMs + 1_760);
        var alive = flyingAt.AddMilliseconds(crashMs - 30);
        var down = new AviatorRoundView(
            1, 7, AviatorRoundStatus.Closed, flyingAt.AddSeconds(-9), flyingAt.AddSeconds(-1), flyingAt, 1_000, 3_000, 0, flyingAt, null, null, null, null, late,
            Down: true);

        // What it guards: the clock of the late settle lights the jackpot.
        Assert.True(curve.AtMs(crashMs + 1_760) > AviatorClassicWire.JackpotLightRate * 100, $"{curve.AtMs(crashMs + 1_760)}");

        var (phase, _, flown) = AviatorClassicNarrator.PhaseOf(down, late.AddSeconds(1), alive);
        Assert.Equal((AviatorClassicPhase.Flying, (long?)(crashMs - 30)), (phase, flown));
        Assert.True(curve.AtMs(flown!.Value) < ClassicRules.OrdinaryCeiling);
    }

    /// <summary>The client's <c>calTimeFly</c> (AC:648-650), JavaScript's Math.round: halves go up.</summary>
    private static long ClientTimeFly(double odd) => (long)Math.Floor((Math.Log(odd) / 6e-5) + 0.5);

    private static string Json(JsonNode frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));
}
