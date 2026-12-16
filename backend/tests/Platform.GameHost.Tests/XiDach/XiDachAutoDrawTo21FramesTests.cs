using System.Text.Json.Nodes;
using Platform.Protocol.XiDach.AutoDrawTo21;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>Xì Dách AutoDrawTo21's frames as the Ktek client 7994 reads them (docs/cong/go88/HOP-DONG-XI-DACH.md §3).</summary>
public sealed class XiDachAutoDrawTo21FramesTests
{
    private static readonly XiDachAutoDrawTo21Line Mine = new(
        "504", "an:b,c", "Avatar3", 990_000, IsReady: true, IsHost: false, 5_000,
        new XiDachAutoDrawTo21WireHand(2, ["9C", "7R"], false, false, "16", "POINT", null, 0));

    /// <summary>🔴 A line before its result stops at 14 fields: an empty winLose reads as a tie (PVM:375-404, W10); after it, 16.</summary>
    [Fact]
    public void A_line_has_14_fields_before_its_result_and_16_after()
    {
        Assert.Equal("504:an b c:Avatar3::990000:1:0:5000:0:2:9C;7R:0:16:POINT", Mine.ToWire());
        var settled = Mine with { Hand = Mine.Hand with { IsShowCards = true, WinLose = XiDachAutoDrawTo21Wire.Lose, WonAmount = -5_000 } };
        Assert.Equal("504:an b c:Avatar3::990000:1:0:5000:0:2:9C;7R:1:16:POINT:-1:-5000", settled.ToWire());
    }

    /// <summary>A hand shows none of its codes or all of them — the client writes a code onto a face-down card (PLY:209-216).</summary>
    [Fact]
    public void A_hand_shows_none_or_all_of_its_codes_and_no_amount_before_its_result()
    {
        Assert.Throws<InvalidOperationException>(() => (Mine with { Hand = Mine.Hand with { Codes = ["9C"] } }).ToWire());
        Assert.Throws<InvalidOperationException>(() => (Mine with { Hand = Mine.Hand with { WonAmount = 1 } }).ToWire());
        Assert.Throws<InvalidOperationException>(() => (Mine with { Hand = Mine.Hand with { Score = "1:6" } }).ToWire());
        Assert.Throws<InvalidOperationException>(() => (Mine with { ExternalId = "5:04" }).ToWire());
        Assert.Equal(14, (Mine with { Hand = XiDachAutoDrawTo21WireHand.None }).ToWire().Split(':').Length);
    }

    [Fact]
    public void A_table_id_is_the_service_a_T_and_six_digits_and_only_those_parse()
    {
        Assert.Equal("7994T000012", XiDachAutoDrawTo21Wire.TableId(12));
        Assert.True(XiDachAutoDrawTo21Wire.TryParseTableId("7994T000012", out var table));
        Assert.Equal(12, table);
        Assert.True(XiDachAutoDrawTo21Wire.TryParseTableId("7994T1234567", out table));
        Assert.Equal(1_234_567, table);
        foreach (var wrong in new[] { null, "", "12", "7994T12", "7994T0000012", "7994T00001a", "7994T000000", "3966T000012", "7994t000012", "7994T-00012" })
        {
            Assert.False(XiDachAutoDrawTo21Wire.TryParseTableId(wrong, out _), wrong);
        }
    }

    /// <summary>"Chống non" (CUR:484-498): "1:score" on, "0" off — never empty, which the client skips.</summary>
    [Fact]
    public void The_auto_draw_setting_is_one_and_its_score_or_zero()
    {
        Assert.Equal("1:21", XiDachAutoDrawTo21Frames.AutoDraw(true, 21));
        Assert.Equal("0", XiDachAutoDrawTo21Frames.AutoDraw(false, 18));
    }

    /// <summary>The lobby's list (KI:673-689): seven fields a table, the last empty.</summary>
    [Fact]
    public void The_lobbys_list_has_seven_fields_a_table()
    {
        var list = XiDachAutoDrawTo21Frames.TableList(
            [new("7994T000001", 1_000, 2_000, 1, 5), new("7994T000002", 100_000, 200_000, 5, 5)]);
        Assert.Equal("7994T000001:1000:2000:1:5:0:,7994T000002:100000:200000:5:5:0:", list);
        Assert.All(list.Split(','), table => Assert.Equal(7, table.Split(':').Length));
    }

    /// <summary>
    /// A player frame: <c>ac</c> always — without it or <c>le</c> the client throws (GAME:173-180, L4) —, its lists only when they hold
    /// something, <c>pbds</c> with no ";" at its end (TBL:151-165).
    /// </summary>
    [Fact]
    public void A_player_frame_always_has_its_actions_and_its_lists_only_when_they_hold_something()
    {
        var state = new XiDachAutoDrawTo21PlayerState(
            "7994T000001", 0, null, XiDachAutoDrawTo21Wire.PhaseStart, 1, 2, Mine, [Mine], [], [], [], [], [], [], [], [], [], [], null, [], "0", null);
        var bare = XiDachAutoDrawTo21Frames.Player(state, 3);
        Assert.Empty(bare["ac"]!.AsObject());
        Assert.Equal(
            ["stateType", "tableId", "version", "cs", "pi", "ps", "ac", "adc"],
            bare.Select(field => field.Key));
        Assert.Equal("0:1:2", (string?)bare["cs"]);

        var full = XiDachAutoDrawTo21Frames.Player(
            state with
            {
                GameNumber = 7,
                PlaySession = "21",
                Actions = [XiDachAutoDrawTo21Wire.MayBet, XiDachAutoDrawTo21Wire.MaySideBet],
                MySides = [new(1, 1_000), new(2, 2_000)],
                Winners = [("504", 9_000)],
                Playing = ["504"],
                Events = new JsonObject { ["bad"] = 1 },
            },
            4);
        Assert.Equal("bt,sbt", (string?)full["ac"]!["cmds"]);
        Assert.Equal(("#7", "21", "1|1000;2|2000", "504:9000", "504:1"), ((string?)full["gn"], (string?)full["psId"], (string?)full["pbds"], (string?)full["ws"], (string?)full["pp"]));
        Assert.Equal(1, (int)full["le"]!["bad"]!);
    }

    /// <summary>An error is an array whose last element the client reads (KNS:402-413): its code, without the "7994" prefix, and its command.</summary>
    [Fact]
    public void An_error_is_an_array_of_its_code_and_its_command()
    {
        Assert.Equal("""[{"code":"0015","commandId":"c1"}]""", XiDachAutoDrawTo21Frames.Error(XiDachAutoDrawTo21Wire.StillPlaying, "c1").ToJsonString());
        Assert.Equal("""[{"code":"0033","commandId":""}]""", XiDachAutoDrawTo21Frames.Error(XiDachAutoDrawTo21Wire.LoginGone, null).ToJsonString());
    }
}
