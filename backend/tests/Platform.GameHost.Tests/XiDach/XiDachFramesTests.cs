using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;
using Platform.Protocol.XiDach;

namespace Platform.GameHost.Tests.XiDach;

/// <summary>
/// Xì Hoàng Gia's golden frames (docs/HOP-DONG-XI-HOANG-GIA.md §4–6): every name as the client reads it, character for character — cc30
/// speaks JSON alone. Client sources are cited from <c>Client/assets/cc30-xi-hoang-gia-3966/_restored_scripts/r000/</c> (CFG = Config3966.ts,
/// EN = EventNetwork3966.ts, GS = GameState3966.ts, PUB / PRV = GameWriterPublicTable3966.ts / GameWriterPrivateTable3966.ts) and
/// <c>cc-common/_restored_scripts/r023/</c> (BGS = BTGameState.ts, BBS = BTBonusGameState.ts).
/// </summary>
public sealed class XiDachFramesTests
{
    /// <summary>CFG:50; BGS:665-666 and GS:615-621 (channels); EN:11-40 (events); CFG:394-403, 217-240, 54-60, 310-311.</summary>
    [Fact]
    public void The_names_of_the_game_are_the_clients()
    {
        Assert.Equal("3966", XiDachWire.ServiceId);
        Assert.Equal("ktrng_3966", XiDachWire.HistoryGameId);
        Assert.Equal("action/3966/getTopWinnersInfo", XiDachWire.TopWinnersPath);
        Assert.Equal("presence-3966-lobby", XiDachWire.LobbyChannel);
        Assert.Equal("/p-3966-lobby", Cc30Wire.NamespaceOf(XiDachWire.LobbyChannel));
        Assert.Equal("presence-3966000007", XiDachWire.TableChannel(XiDachWire.TableId(7)));

        Assert.Equal(
            ["client-join-table-with-id-request", "cqpr", "pag", "uwi", "join-private-table", "client-sidebetting-request", "private-betting",
             "private-sidebetting", "confirm-bet", "private-next-game", "client-draw-card-request", "private-draw-card",
             "client-stop-draw-card-request", "client-setting-auto-draw-card-request"],
            [XiDachWire.JoinTable, XiDachWire.QuickPlay, XiDachWire.PlayAgain, XiDachWire.WalletInfo, XiDachWire.JoinSolo, XiDachWire.SideBet,
             XiDachWire.SoloBet, XiDachWire.SoloSideBet, XiDachWire.ConfirmBet, XiDachWire.NextGame, XiDachWire.Draw, XiDachWire.SoloDraw,
             XiDachWire.Stand, XiDachWire.SetAutoDraw]);
        Assert.Equal(
            ["client-join-game-result", "state-updated", "jtr", "ltb", "lg", "lu", "mst", "ep", "qpr", "pbt", "psb", "cb", "pdc", "psd", "dph", "dpa", "ust", "ptu", "pdd", "png"],
            [XiDachWire.JoinGameResult, XiDachWire.StateUpdated, XiDachWire.JoinTableResult, XiDachWire.LeaveTableResult, XiDachWire.LeaveGameResult,
             XiDachWire.RoomUpdate, XiDachWire.MultiState, XiDachWire.Error, XiDachWire.QuickPlayResult, XiDachWire.SoloBetResult,
             XiDachWire.SoloSideBetResult, XiDachWire.ConfirmBetResult, XiDachWire.SoloDrawResult, XiDachWire.SoloStandResult, XiDachWire.SoloPair,
             XiDachWire.SoloPairAll, XiDachWire.SettingResult, XiDachWire.TurnUpdate, XiDachWire.DealerDraw, XiDachWire.NextGameResult]);
        Assert.Equal(
            ["bt", "sbt", "dc", "sdc", "ltb", "jpt", "cb", "png"],
            [XiDachWire.MayBet, XiDachWire.MaySideBet, XiDachWire.MayDraw, XiDachWire.MayStand, XiDachWire.MayLeave, XiDachWire.MayJoinSolo,
             XiDachWire.MayConfirmBet, XiDachWire.MayNextGame]);
        Assert.Equal(
            ["BLACKJACK", "DOUBLE_ACES", "FIVE_CARD", "BUSTED", "OVER_POINT", "LOWER_POINT", "POINT"],
            [XiDachWire.Blackjack, XiDachWire.DoubleAces, XiDachWire.FiveCards, XiDachWire.Busted, XiDachWire.OverPoint, XiDachWire.LowerPoint, XiDachWire.Point]);
        Assert.Equal(["2", "1", "0", "-1", "-2"], [XiDachWire.WinDouble, XiDachWire.Win, XiDachWire.Tie, XiDachWire.Lose, XiDachWire.LoseDouble]);
        Assert.Equal(
            ["fe0030", "0035", "0039", "DO_NOT_ENOUGH_MONEY_TO_LOSE_X2", "DO_NOT_REBET_CROSS_BET", "0012", "0031", "0027"],
            [XiDachWire.BettingOver, XiDachWire.NotEnoughToPlay, XiDachWire.AutoDrawn, XiDachWire.KeepForDoubleLoss, XiDachWire.CrossNeedsMain,
             XiDachWire.TableNotThere, XiDachWire.BetFailed, XiDachWire.SentAway]);
        Assert.Equal("1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000", XiDachWire.Chips);
        Assert.Equal("-1", XiDachWire.DealerId);
        Assert.Equal((0, 1), (XiDachWire.PublicTable, XiDachWire.SoloTable));
    }

    [Fact]
    public void A_table_id_is_the_service_id_and_six_digits_and_reads_back_only_as_written()
    {
        Assert.Equal("3966000001", XiDachWire.TableId(1));
        Assert.Equal("39661234567", XiDachWire.TableId(1_234_567));
        Assert.True(XiDachWire.TryParseTableId("3966000042", out var table));
        Assert.Equal(42, table);
        foreach (var wrong in new[] { null, "", "3966", "39660000", "3971000042", "3966-00042", "396600004x", "39660000042", "3966000000" })
        {
            Assert.False(XiDachWire.TryParseTableId(wrong, out _), wrong);
        }
    }

    /// <summary>PUB:216-236, 1278-1304: sixteen fields; the cards joined by ";"; the dealer's line with no bet (PUB:1107-1121).</summary>
    [Fact]
    public void A_line_is_sixteen_fields_and_never_part_of_a_hand()
    {
        var shown = new XiDachWireHand(3, ["AC", "5R", "KB"], IsStand: true, IsShowCards: true, "16", XiDachWire.Point, XiDachWire.Win, 5_000);
        Assert.Equal(
            "504:an b:avatar_03::9980000:1:0:5000:1:3:AC;5R;KB:1:16:POINT:1:5000",
            new XiDachLine("504", "an,b", "avatar_03", 9_980_000, IsReady: true, BetAmount: 5_000, shown).ToWire());

        var faceDown = new XiDachWireHand(2, [], false, false, "0", null, null, 0);
        Assert.Equal("-1::::0:0:0::0:2::0:0:::0", new XiDachLine(XiDachWire.DealerId, "", "", 0, false, null, faceDown).ToWire());

        var part = new XiDachWireHand(3, ["AC", "5R"], false, false, "0", null, null, 0);
        Assert.Throws<InvalidOperationException>(() => new XiDachLine("504", "an", "a", 0, false, 1_000, part).ToWire());
        Assert.Throws<InvalidOperationException>(() => new XiDachLine("5:04", "an", "a", 0, false, 1_000, faceDown).ToWire());
    }

    /// <summary>
    /// GS:201-226 and DIR:157-183: the room under the service id and its buttons again at the root (the root wins); the player as the
    /// table knows it (mdu, read unchecked: BTD:783); straight to the table when seated.
    /// </summary>
    [Fact]
    public void The_join_result_carries_the_room_twice_and_the_player_its_mdu()
    {
        var room = new XiDachRoom(
            [new XiDachListedTable("3966000001", 1_000, 2_000, 3, 5), new XiDachListedTable("3966000003", 100_000, 200_000, 0, 5)],
            Replay: null,
            QuickPlay: new XiDachLevel(100_000, 200_000),
            Solo: new XiDachLevel(1_000, 200_000_000),
            AutoDraw: XiDachFrames.AutoDraw(false, 16));

        Assert.Equal(
            """{"3966":{"tl":"3966000001:1000:2000:3:5,3966000003:100000:200000:0:5","rh":null,"qp":"1000:2000","pt":"1:200000","adc":"0:16"},"userInfo":{"mdu":{"dn":"an b","av":"avatar_03","eui":"504","mn":9980000}},"rh":null,"qp":"1000:2000","pt":"1:200000","adc":"0:16","cId":"c-1","commandId":"c-1"}""",
            XiDachFrames.JoinGameResult(room, "504", "an:b", "avatar_03", 9_980_000, null, "c-1").ToJsonString());

        var seated = XiDachFrames.JoinGameResult(room, "504", "an", "avatar_03", 1, ("3966000001", new JsonObject { ["pi"] = "x" }, new JsonObject { ["tId"] = "3966000001" }), null);
        Assert.Equal("3966000001", seated["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal("x", seated["504"]!["pi"]!.GetValue<string>());
        Assert.Equal("3966000001", seated["3966000001"]!["tId"]!.GetValue<string>());

        // lu: the room under data["3966"].data (BBS:78-83); qpr: the level alone (GS:1251).
        Assert.Equal("3966000001:1000:2000:3:5,3966000003:100000:200000:0:5", XiDachFrames.RoomUpdate(room)["3966"]!["data"]!["tl"]!.GetValue<string>());
        Assert.Equal("""{"qp":null,"cId":"u-1","commandId":"u-1"}""", XiDachFrames.QuickPlay(null, "u-1").ToJsonString());
    }

    /// <summary>GS:625-647: the table under groupId, the player under the user id; GS:742-811: pt a number, tbi[4] the main gate's most, mxa ids 1 and 2.</summary>
    [Fact]
    public void The_join_table_result_and_the_table_are_as_the_client_parses_them()
    {
        var table = XiDachFrames.Table(new XiDachTableInfo("3966000009", 9, Solo: true, 1, 1_000, 200_000_000, 20_000_000, 1), XiDachWire.PhaseBetting, 1_000, 16_000);
        Assert.Equal(
            """{"tableId":"3966000009","tId":"3966000009","pt":1,"tbi":"3966000009:9:1:1000:200000000:200000000","mxa":"1:20000000,2:20000000","cs":"4:1000:16000","cps":1,"rob":"1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000"}""",
            table.ToJsonString());

        var joined = XiDachFrames.JoinTableResult("504", "3966000009", new JsonObject { ["pi"] = "x" }, table, "j-1");
        Assert.Equal("3966000009", joined["groupId"]!.GetValue<string>());
        Assert.NotNull(joined["504"]);
        Assert.NotNull(joined["3966000009"]);
        Assert.Equal("j-1", joined["cId"]!.GetValue<string>());

        var again = XiDachFrames.Table(new XiDachTableInfo("3966000009", 9, Solo: true, 1, 1_000, 200_000_000, 20_000_000, 1), XiDachWire.PhaseBetting, 1_000, 16_000);
        var state = XiDachFrames.MultiState("504", new XiDachRoom([], null, null, new XiDachLevel(1_000, 200_000_000), "0:16"), ("3966000009", new JsonObject(), again), "g-1");
        Assert.Equal("3966000009", state["504"]!["tbId"]!.GetValue<string>());
    }

    /// <summary>DIR:185-256: the client reads the LAST element of an ep: its code, the command, and for 2021 the words.</summary>
    [Fact]
    public void An_error_is_an_array_whose_last_element_names_the_command()
    {
        Assert.Equal("""[{"code":"0031","commandId":"b-1","cId":"b-1"}]""", XiDachFrames.Error(XiDachWire.BetFailed, "b-1").ToJsonString());
        Assert.Equal("""[{"code":"2021","commandId":"","cId":"","metaData":{"msg":"Bàn đã đủ người"}}]""", XiDachFrames.Error(XiDachWire.Message, null, "Bàn đã đủ người").ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    /// <summary>
    /// PRV:136-225, 436-533, 710-739, 865-882, 983-1022: a solo state — hands in cr with "," between cards and the stake first, the dealer's
    /// in dcr without one, pmb, psb, ppb, cpl, ph, pac, bcs, wpi; ac an array.
    /// </summary>
    [Fact]
    public void A_solo_state_writes_every_field_as_the_private_writer_splits_it()
    {
        var me = new XiDachLine("504", "an", "avatar_03", 990_000, true, 10_000, XiDachWireHand.None);
        var middle = new XiDachWireHand(4, ["2C", "3R", "4B", "7H"], true, true, "16", XiDachWire.Point, XiDachWire.Tie, 0);
        var left = new XiDachWireHand(2, ["MB", "9R"], true, true, "19", XiDachWire.Point, XiDachWire.Lose, -10_000);
        var dealer = new XiDachWireHand(3, ["9H", "7C", "5C"], false, true, "21", XiDachWire.Point, null, 0);
        var state = new XiDachSoloState(
            7,
            "3966000009",
            123,
            XiDachWire.PhaseFinish,
            1_000,
            4_000,
            me,
            [XiDachWire.MayNextGame, XiDachWire.MayLeave],
            [new XiDachSoloHand(0, 10_000, middle), new XiDachSoloHand(1, 10_000, left)],
            dealer,
            [(0, 10_000), (1, 10_000)],
            [new XiDachSoloSide(0, 1, 1_000), new XiDachSoloSide(1, 2, 1_000)],
            [new XiDachSoloSideResult(0, 1, false, 1_000), new XiDachSoloSideResult(1, 2, true, 15_000)],
            null,
            [0],
            [],
            null,
            [(0, 10_000)],
            "1:16",
            false,
            new JsonObject { ["dl"] = "504" });

        Assert.Equal(
            """{"v":7,"tableId":"3966000009","tbId":"3966000009","pt":1,"gn":"#123","cs":"10:1000:4000","pi":"504:an:avatar_03::990000:1:0:10000:0:0::0:0:::0","ac":["png","ltb"],"adc":"1:16","rob":"1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000","cr":"0|10000:1:4:2C,3R,4B,7H:1:16:POINT:0:0;1|10000:1:2:MB,9R:1:19:POINT:-1:-10000","dcr":"0:3:9H,7C,5C:1:21:POINT::0","pmb":"0:10000,1:10000","psb":"0|1:1000;1|2:1000","ppb":"0|1:l:1000;1|2:w:15000","ph":"0","pac":"","wpi":"0:10000","le":{"dl":"504"},"cId":"n-1","commandId":"n-1"}""",
            XiDachFrames.SoloState(state, "n-1").ToJsonString());

        var betting = state with { Phase = XiDachWire.PhaseBetting, Hands = [], Dealer = null, Mains = [(0, 10_000)], Sides = [], SideResults = [], Checked = [], Winnings = null, Events = null, Turn = (1, 5, 20), Bettable = [(0, [1, 2]), (1, [])], BettingClock = (1_000, 16_000) };
        var json = XiDachFrames.SoloState(betting, null);
        Assert.Equal("1:5:20", json["cpl"]!.GetValue<string>());
        Assert.Equal("0|1,2;1|", json["pac"]!.GetValue<string>());
        Assert.Equal("1000:16000", json["bcs"]!.GetValue<string>());
        Assert.Null(json["cr"]);
        Assert.Equal("0:10000", json["pmb"]!.GetValue<string>());
        Assert.Null(json["le"]);
    }
}
