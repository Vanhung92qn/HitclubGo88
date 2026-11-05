using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.SunRong;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sun Rồng's golden frames (docs/HOP-DONG-SUN-RONG.md §5): every name the client reads, character for character, in JSON and
/// through MessagePack. The client itself only speaks JSON (SDBNetworkHandler.ts:144, 166). Every frame carries gid 501, last.
/// </summary>
public sealed class SunRongFramesTests
{
    private static readonly DateTimeOffset Earlier = DateTimeOffset.FromUnixTimeMilliseconds(1_762_394_400_000);

    private static readonly DateTimeOffset Later = DateTimeOffset.FromUnixTimeMilliseconds(1_762_394_460_500);

    private static readonly SunRongOdds[] Odds =
        [new(1, 36), new(2, 36), new(3, 18), new(4, 12), new(5, 9), new(6, 4), new(7, 2)];

    private static readonly SunRongTable Betting = new(
        RoundNumber: 1234,
        Status: SunRongTableStatus.Betting,
        CountdownSeconds: 21,
        Odds: Odds,
        Gates: [new(1, 0, 0), new(7, 150_000, 3)],
        Own: [new(7, 50_000)],
        Results: [new(1232, 7, Earlier), new(1233, 3, Later)],
        JackpotAmount: 50_000_000,
        Wheel: new SunRongWheelAt(9, 5),
        SpinSecondsLeft: null,
        Gems: new SunRongGems(3, 7, 6));

    [Fact]
    public void A_table_while_betting_spells_every_name_the_client_reads()
    {
        Assert.Equal(
            """[5,{"cmd":1950,"sessionId":1234,"status":"BETTING","timeBetCountdown":21,"odds":[{"name":"YELLOW","rate":36},{"name":"PINK","rate":36},{"name":"RED","rate":18},{"name":"PURPLE","rate":12},{"name":"BLUE","rate":9},{"name":"GREEN","rate":4},{"name":"WHITE","rate":2}],"bs":[{"eid":"YELLOW","uC":0,"v":0},{"eid":"WHITE","uC":3,"v":150000}],"b":[{"eid":"WHITE","v":50000}],"htr":[{"result":"WHITE","sessionId":1232,"st":1762394400000},{"result":"RED","sessionId":1233,"st":1762394460500}],"anim":5,"jackpotAmount":50000000,"lastResultIndex":9,"lastJackpotResultRaw":"RED,WHITE,GREEN","coins":[1000,5000,10000,100000,500000,1000000,5000000,10000000,50000000],"version":{"version":"1.0.2"},"gid":501}]""",
            Json(SunRongFrames.Table(Betting)));
    }

    [Fact]
    public void A_turning_table_tells_where_the_wheel_goes_but_not_the_gems()
    {
        var frame = Json(SunRongFrames.Table(Betting with
        {
            Status = SunRongTableStatus.Resulting,
            CountdownSeconds = 0,
            Wheel = new SunRongWheelAt(19, 16),
            SpinSecondsLeft = 12.25,
            Gems = null,
        }));

        Assert.Contains("\"status\":\"RESULTING\",\"timeBetCountdown\":0,", frame, StringComparison.Ordinal);
        Assert.Contains("\"anim\":16,\"jackpotAmount\":50000000,\"resultIndex\":19,\"second\":12.25,\"jackpotResultRaw\":\"\",", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("lastResultIndex", frame, StringComparison.Ordinal);
        Assert.DoesNotContain("lastJackpotResultRaw", frame, StringComparison.Ordinal);
    }

    [Fact]
    public void A_turning_table_never_carries_its_gems()
    {
        Assert.Throws<ArgumentException>(() => SunRongFrames.Table(Betting with
        {
            Status = SunRongTableStatus.Resulting,
            CountdownSeconds = 0,
            SpinSecondsLeft = 3,
        }));
    }

    [Fact]
    public void An_ended_table_shows_the_round_and_its_gems()
    {
        var frame = Json(SunRongFrames.Table(Betting with { Status = SunRongTableStatus.Ended, Wheel = new SunRongWheelAt(0, 1), Gems = new SunRongGems(1, 1, 1) }));

        Assert.Contains("\"status\":\"ENDED\",\"timeBetCountdown\":0,", frame, StringComparison.Ordinal);
        Assert.Contains("\"resultIndex\":0,\"jackpotResultRaw\":\"YELLOW,YELLOW,YELLOW\",", frame, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => SunRongFrames.Table(Betting with { Status = SunRongTableStatus.Ended, Gems = null }));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(12, 12)]
    [InlineData(107, 107)]
    [InlineData(108, 107)]
    [InlineData(109, 109)]
    [InlineData(250, 109)]
    public void The_results_are_the_last_109_and_never_exactly_108(int settled, int sent)
    {
        var results = Enumerable.Range(1, settled).Select(round => new SunRongResult(round, 7, Earlier)).ToList();

        var htr = SunRongFrames.Table(Betting with { Results = results })[1]!["htr"]!.AsArray();

        Assert.Equal(sent, htr.Count);
        if (sent > 0)
        {
            // The newest is always kept: the client pushes the next result after it.
            Assert.Equal(settled, htr[^1]!["sessionId"]!.GetValue<long>());
        }
    }

    [Fact]
    public void The_round_frames_are_exact()
    {
        Assert.Equal(
            """[5,{"cmd":1955,"sessionId":1235,"timeBetCountdown":25,"jackpotAmount":50841750,"gid":501}]""",
            Json(SunRongFrames.StartGame(1235, 25, 50_841_750)));
        Assert.Equal(
            """[5,{"cmd":1955,"sessionId":1235,"timeBetCountdown":25,"gid":501}]""",
            Json(SunRongFrames.StartGame(1235, 25, null)));
        Assert.Equal(
            """[5,{"cmd":1957,"bs":[{"eid":"RED","v":20000},{"eid":"WHITE","v":150000}],"uC":4,"gid":501}]""",
            Json(SunRongFrames.BetInfo([new(3, 20_000, 1), new(7, 150_000, 3)], 4)));
        Assert.Equal(
            """[5,{"cmd":1962,"resultIndex":31,"anim":12,"gid":501}]""",
            Json(SunRongFrames.SpinStarted(new SunRongWheelAt(31, 12))));
        Assert.Equal("""[5,{"cmd":1967,"uC":12,"gid":501}]""", Json(SunRongFrames.UserCount(12)));
        Same("""[5,{"cmd":1,"mgs":"Ngưng đặt cược","gid":501}]""", SunRongFrames.Error("Ngưng đặt cược"));
    }

    [Fact]
    public void The_result_frame_carries_the_readers_own_line_only()
    {
        Assert.Equal(
            """[5,{"cmd":1956,"wns":[{"uid":"19009","wm":180000,"m":1180000,"jW":0}],"result":"RED","sessionId":1234,"startTime":1762394400000,"jackpotResultRaw":"RED,WHITE,GREEN","jackpotAmount":50000000,"jackpot":false,"gid":501}]""",
            Json(SunRongFrames.Finish(1234, Earlier, 3, new SunRongGems(3, 7, 6), false, 50_000_000, new SunRongFinishLine(19009, 180_000, 1_180_000, 0))));
        Assert.Equal(
            """[5,{"cmd":1956,"wns":[],"result":"PINK","sessionId":1234,"startTime":1762394400000,"jackpotResultRaw":"PINK,PINK,PINK","jackpotAmount":50000000,"jackpot":true,"gid":501}]""",
            Json(SunRongFrames.Finish(1234, Earlier, 2, new SunRongGems(2, 2, 2), true, 50_000_000, null)));
    }

    [Fact]
    public void The_money_frames_are_exact()
    {
        Assert.Equal(
            """[5,{"cmd":1952,"bs":[{"eid":"WHITE","b":60000},{"eid":"YELLOW","b":2000}],"m":938000,"gid":501}]""",
            Json(SunRongFrames.BetTaken([new(7, 60_000), new(1, 2_000)], 938_000)));
        Same(
            """[5,{"cmd":1964,"msg":"Phiên bị huỷ, đã hoàn cược","m":1000000,"gid":501}]""",
            SunRongFrames.SessionInfo("Phiên bị huỷ, đã hoàn cược", 1_000_000));
        // A bet found taken whose balance could not be read: the client keeps its label.
        Assert.Equal(
            """[5,{"cmd":1952,"bs":[{"eid":"RED","b":10000}],"m":-1,"gid":501}]""",
            Json(SunRongFrames.BetTaken([new(3, 10_000)], null)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SunRongFrames.BetTaken([], -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SunRongFrames.BetTaken([], 9_007_199_254_740_992));
    }

    [Fact]
    public void The_pages_are_exact()
    {
        Assert.Equal(
            """[5,{"cmd":1954,"items":[{"sid":1233,"rs":"RED","et":1762394460500,"wm":-5000,"bs":[{"eid":"WHITE","b":5000}]},{"sid":1200,"rs":"","et":1762394400000,"wm":0,"bs":[{"eid":"GREEN","b":1000}]}],"count":13,"gid":501}]""",
            Json(SunRongFrames.History(13, [new(1233, 3, Later, -5_000, [new(7, 5_000)]), new(1200, null, Earlier, 0, [new(6, 1_000)])])));
        Assert.Equal(
            """[5,{"cmd":1960,"t":"BET","d":[{"r":1,"dn":"An","m":360000}],"gid":501}]""",
            Json(SunRongFrames.Top([new(1, "An", 360_000)])));
        Assert.Equal(
            """[5,{"cmd":1963,"items":[{"jackpotValue":61250000,"T":1762394460500,"jackpotResult":"BLUE,BLUE,BLUE","sid":1233,"wns":[{"wm":61250000,"dn":"An","bA":10000}]}],"count":1,"gid":501}]""",
            Json(SunRongFrames.Jackpots([new SunRongJackpotPopShown(Later, 1233, 61_250_000, 5, [new("An", 10_000, 61_250_000)])], 1)));
        Assert.Equal(
            """[5,{"cmd":1968,"ps":[{"dn":"An","uid":"19009","m":1000000,"a":"/rs/static/avatar/avatar_10.png","tB":0}],"gid":501}]""",
            Json(SunRongFrames.Players([new("An", "19009", 1_000_000, "/rs/static/avatar/avatar_10.png", 0)])));
        Same(
            """[5,{"cmd":1959,"d":[{"dn":"An","mgs":"lam đi"}],"gid":501}]""",
            SunRongFrames.ChatHistory([new("An", "lam đi")]));
        Assert.Equal("""[5,{"cmd":1958,"dn":"An","mgs":"hi","gid":501}]""", Json(SunRongFrames.Chat(new("An", "hi"))));
    }

    [Theory]
    [InlineData("YELLOW", 1)]
    [InlineData("PINK", 2)]
    [InlineData("RED", 3)]
    [InlineData("PURPLE", 4)]
    [InlineData("BLUE", 5)]
    [InlineData("GREEN", 6)]
    [InlineData("WHITE", 7)]
    public void A_colour_is_read_by_the_name_the_client_sends(string name, int code)
    {
        Assert.True(SunRongWire.TryReadGem(name, out var read));
        Assert.Equal(code, read);
        Assert.Equal(name, SunRongWire.GemName(code));
    }

    [Theory]
    [InlineData("red")]
    [InlineData("Lục")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("RED ")]
    public void A_name_the_client_never_sends_is_no_colour(string? name)
    {
        Assert.False(SunRongWire.TryReadGem(name, out _));
    }

    [Fact]
    public void Every_frame_says_the_same_through_messagepack()
    {
        JsonArray[] frames =
        [
            SunRongFrames.Table(Betting),
            SunRongFrames.Table(Betting with { Status = SunRongTableStatus.Resulting, CountdownSeconds = 0, SpinSecondsLeft = 12.25, Gems = null }),
            SunRongFrames.StartGame(1235, 25, 50_841_750),
            SunRongFrames.BetInfo([new(3, 20_000, 1)], 1),
            SunRongFrames.SpinStarted(new SunRongWheelAt(31, 12)),
            SunRongFrames.Finish(1234, Earlier, 3, new SunRongGems(3, 7, 6), false, 50_000_000, new SunRongFinishLine(19009, 180_000, 1_180_000, 0)),
            SunRongFrames.BetTaken([new(7, 60_000)], 938_000),
            SunRongFrames.History(1, [new(1233, 3, Later, -5_000, [new(7, 5_000)])]),
            SunRongFrames.Jackpots([new SunRongJackpotPopShown(Later, 1233, 61_250_000, 5, [new("An", 10_000, 61_250_000)])], 1),
        ];

        foreach (var frame in frames)
        {
            // Outgoing frames are not held to the incoming frames' limit of values.
            var decoded = WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), int.MaxValue);
            Assert.True(JsonNode.DeepEquals(WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue), decoded), Json(frame));
        }
    }

    private static string Json(JsonNode frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));

    /// <summary>Text outside ASCII leaves the JSON writer escaped (the client's JSON.parse reads it back): compare what is read.</summary>
    private static void Same(string expected, JsonNode frame)
    {
        var read = WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), read), Json(frame));
    }
}
