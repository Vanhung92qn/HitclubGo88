using System.Text;
using System.Text.Json.Nodes;
using Games.Aviator;
using Games.Aviator.SunPhung;
using Platform.GameHost.Games.Aviator;
using Platform.GameHost.Games.Aviator.SunPhung;
using Platform.Protocol;
using Platform.Protocol.Aviator.SunPhung;

namespace Platform.GameHost.Tests;

/// <summary>
/// Aviator's golden frames (docs/HOP-DONG-AVIATOR.md): every name the client reads, character for character, in JSON and
/// through MessagePack. The client itself only speaks JSON (AviatorNetWorkHandler.ts:166, 286). Every frame carries gid 506, last.
/// </summary>
public sealed class AviatorFramesTests
{
    private static readonly AviatorSunPhungPace Pace = new(SunPhungRules.Curve.Speed, (long)RoundSchedule.Default.Rest.TotalMilliseconds, (long)RoundSchedule.Default.Betting.TotalMilliseconds);

    private static readonly AviatorSunPhungTable InFlight = new(
        AviatorSunPhungTablePhase.Flying,
        RoundNumber: 77,
        RemainingMilliseconds: 0,
        FlownSeconds: 12.5,
        Rate: 205,
        Lane: 3,
        Feathers: 2,
        Results: [100, 235, 9_977],
        Bets: [new AviatorSunPhungBetLine("9", "An", 5_000, 2, 150, 7_500), new AviatorSunPhungBetLine("", "Binh", 1_000, 1, null, null)],
        Totals: new AviatorSunPhungTotals(6_000, 7_500, 2),
        InRoom: 41,
        OpenStakes: [new AviatorSunPhungOpenStake(1, 1_000)]);

    [Fact]
    public void A_table_in_flight_spells_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":202,"gS":6,"sid":77,"rmT":0,"rs":2.05,"cL":3,"cji":2,"gr":[1,2.35,99.77],"r":[{"uid":"9","dn":"An","b":5000,"eid":2,"mul":1.5,"wm":7500},{"uid":"","dn":"Binh","b":1000,"eid":1,"mul":-1,"wm":-1}],"tb":6000,"twm":7500,"uC":2,"ruc":41,"ps":[{"eid":1,"v":1000}],"gsr":0.058,"tFS":3000,"tfb":8000,"mz":5,"T":12.5,"gid":506}]""",
            Json(AviatorSunPhungFrames.Table(InFlight, Pace)));
    }

    /// <summary>
    /// 506's table tells its client the jackpot's time, Sunwin's own JACKPOT_TIME of 7 s (AviatorController.ts:95), written out here:
    /// <c>tfjp</c> 7000, read from Sun Phung's version. A version without a jackpot sends none.
    /// </summary>
    [Fact]
    public void Sun_phungs_table_says_the_clients_seven_seconds_of_jackpot_and_a_version_without_one_says_none()
    {
        Assert.Contains("\"tfjp\":7000,", Json(AviatorSunPhungFrames.Table(InFlight, AviatorSunPhungGame.PaceOf(AviatorSunPhungGame.Production))), StringComparison.Ordinal);

        var plain = AviatorSunPhungGame.Production with { Version = new AviatorVersion(SunPhungRules.Curve, RoundSchedule.Default, SunPhungRules.Curve.Cap, jackpot: null) };
        Assert.DoesNotContain("tfjp", Json(AviatorSunPhungFrames.Table(InFlight, AviatorSunPhungGame.PaceOf(plain))), StringComparison.Ordinal);
    }

    [Fact]
    public void A_table_on_the_ground_has_no_time_flown_and_says_the_time_to_the_flight()
    {
        var frame = Json(AviatorSunPhungFrames.Table(
            InFlight with { Phase = AviatorSunPhungTablePhase.Betting, FlownSeconds = null, RemainingMilliseconds = 9_250, Results = [], Bets = [], OpenStakes = [] },
            Pace));

        Assert.Contains("\"gS\":4", frame, StringComparison.Ordinal);
        Assert.Contains("\"rmT\":9250", frame, StringComparison.Ordinal);
        Assert.Contains("\"gr\":[]", frame, StringComparison.Ordinal);
        Assert.Contains("\"r\":[]", frame, StringComparison.Ordinal);
        Assert.Contains("\"ps\":[]", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("\"T\"", frame, StringComparison.Ordinal);
    }

    [Fact]
    public void The_round_frames_are_exact()
    {
        Assert.Equal("""[5,{"cmd":1950,"gid":506}]""", Json(AviatorSunPhungFrames.Subscribed()));
        Assert.Equal("""[5,{"cmd":1951,"gid":506}]""", Json(AviatorSunPhungFrames.Left()));
        Assert.Equal("""[5,{"cmd":904,"sid":7,"mz":1,"gid":506}]""", Json(AviatorSunPhungFrames.StartGame(7)));
        Assert.Equal("""[5,{"cmd":912,"isR":0,"gid":506}]""", Json(AviatorSunPhungFrames.TakeOff()));
        Assert.Equal("""[5,{"cmd":907,"gid":506}]""", Json(AviatorSunPhungFrames.EndGame()));
        Assert.Equal("""[5,{"cmd":369,"gid":506}]""", Json(AviatorSunPhungFrames.Maintenance()));
        Assert.Equal("""[5,{"cmd":1,"mgs":"x","gid":506}]""", Json(AviatorSunPhungFrames.Error("x")));
        Assert.Equal("""[5,{"cmd":1967,"ruc":12,"gid":506}]""", Json(AviatorSunPhungFrames.RoomCount(12)));
    }

    [Fact]
    public void A_moment_of_flight_is_exact()
    {
        Assert.Equal(
            """[5,{"cmd":914,"sid":7,"cL":2,"aL":3,"bId":1,"aM":1.07,"aId":1,"gid":506}]""",
            Json(AviatorSunPhungFrames.Flying(7, new AviatorSunPhungMoment(2, 3, (int)SunPhungFlightEventKind.Feather, 1), 107)));
        Assert.Equal(
            """[5,{"cmd":914,"sid":7,"cL":1,"aL":1,"bId":3,"aM":2.5,"aId":0,"gid":506}]""",
            Json(AviatorSunPhungFrames.Flying(7, new AviatorSunPhungMoment(1, 1, (int)SunPhungFlightEventKind.Crash, 0), 250)));
    }

    [Fact]
    public void The_money_frames_are_exact()
    {
        Assert.Equal("""[5,{"cmd":900,"eid":2,"b":5000,"m":95000,"gid":506}]""", Json(AviatorSunPhungFrames.BetTaken(2, 5_000, 95_000)));
        Assert.Equal(
            """[5,{"cmd":1952,"uid":"9","dn":"An","eid":1,"rs":1.5,"wm":7500,"m":102500,"gid":506}]""",
            Json(AviatorSunPhungFrames.CashedOut(9, "An", 1, 150, 7_500, 102_500)));
        Assert.Equal("""[5,{"cmd":1955,"rt":2.1,"wm":21000,"gid":506}]""", Json(AviatorSunPhungFrames.OtherCashedOut(210, 21_000)));
        Assert.Equal(
            """[5,{"cmd":902,"tb":6000,"twm":0,"uC":1,"r":[{"uid":"9","dn":"An","b":6000,"eid":1,"mul":-1,"wm":-1}],"gid":506}]""",
            Json(AviatorSunPhungFrames.TotalsAndBets(new AviatorSunPhungTotals(6_000, 0, 1), [new AviatorSunPhungBetLine("9", "An", 6_000, 1, null, null)])));
        Assert.Equal(
            """[5,{"cmd":100,"As":{"gold":5,"safe":6},"id":9,"dn":"An","uid":"9","a":"u/a.png","gid":506}]""",
            Json(AviatorSunPhungFrames.UserInfo(9, "An", 5, 6, "u/a.png")));
    }

    [Fact]
    public void The_pages_are_exact()
    {
        Assert.Equal(
            """[5,{"cmd":1954,"count":12,"items":[{"sid":5,"mul":2.5,"wm":-1000,"aM":0},{"sid":4,"mul":3,"wm":1500,"aM":1.5},{"sid":3,"mul":0,"wm":1000,"aM":1}],"gid":506}]""",
            Json(AviatorSunPhungFrames.History(12, [new AviatorSunPhungHistoryLine(5, 250, 0, -1_000), new AviatorSunPhungHistoryLine(4, 300, 150, 1_500), new AviatorSunPhungHistoryLine(3, null, 100, 1_000)])));
        Assert.Equal("""[5,{"cmd":1960,"d":[{"r":1,"dN":"An","m":900}],"gid":506}]""", Json(AviatorSunPhungFrames.Top([new AviatorSunPhungRankLine(1, "An", 900)])));
        Assert.Equal("""[5,{"cmd":1963,"count":0,"items":[],"gid":506}]""", Json(AviatorSunPhungFrames.NoJackpots()));
        Assert.Equal(
            """[5,{"cmd":1106,"ps":[{"dn":"An","uid":"9","m":5,"a":"u/a.png","r":0}],"gid":506}]""",
            Json(AviatorSunPhungFrames.Players([new AviatorSunPhungRoomLine("An", "9", 5, "u/a.png", 0)])));
        Assert.Equal("""[5,{"cmd":1969,"d":[{"dn":"An","mgs":"hi"}],"gid":506}]""", Json(AviatorSunPhungFrames.ChatHistory([new AviatorSunPhungChatLine("An", "hi")])));
        Assert.Equal("""[5,{"cmd":102,"dn":"An","mgs":"hi","gid":506}]""", Json(AviatorSunPhungFrames.Chat(new AviatorSunPhungChatLine("An", "hi"))));
    }

    [Theory]
    [InlineData(105, 1_620_000, "1.05 1620000")]
    [InlineData(100, 1_000, "1.00 1000")]
    [InlineData(9_977, 5, "99.77 5")]
    public void A_brag_is_the_line_the_client_draws_as_one(int rate, long won, string rest)
    {
        var line = AviatorSunPhungFrames.BragLine(rate, won);
        Assert.Equal('Ě', line[0]);
        Assert.Equal(' ', line[1]);
        Assert.Equal(rest, line[2..]);
    }

    [Theory]
    [InlineData("xin chao", true)]
    [InlineData("Ě 99 999999", false)]
    [InlineData("x Ř 999", false)]
    public void A_typed_line_may_not_pass_for_a_brag(string line, bool may) => Assert.Equal(may, AviatorSunPhungFrames.MayBeTyped(line));

    [Fact]
    public void Every_frame_says_the_same_through_messagepack()
    {
        JsonArray[] frames =
        [
            AviatorSunPhungFrames.Table(InFlight, Pace),
            AviatorSunPhungFrames.Flying(7, new AviatorSunPhungMoment(2, 3, (int)SunPhungFlightEventKind.Feather, 1), 107),
            AviatorSunPhungFrames.CashedOut(9, "An", 1, 150, 7_500, 102_500),
            AviatorSunPhungFrames.OtherCashedOut(210, 21_000),
            AviatorSunPhungFrames.History(12, [new AviatorSunPhungHistoryLine(5, 250, 0, -1_000)]),
        ];

        foreach (var frame in frames)
        {
            var decoded = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame));
            Assert.True(JsonNode.DeepEquals(WireCodec.DecodeJson(WireCodec.EncodeJson(frame)), decoded), Json(frame));
        }
    }

    private static string Json(JsonNode frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));
}
