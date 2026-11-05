using System.Text.Json.Nodes;
using Platform.Protocol.Xeng;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xèng's golden frames and REST bodies (docs/HOP-DONG-XENG.md §5–8): every name as the client reads it, character for character, every
/// amount in the unit its field goes in — hundredths where the client multiplies by 100, whole coins where it does not — and 🔴 the
/// result (<c>r</c>, <c>p</c>, <c>gwr</c>) in no frame before phase 3. Client sources from
/// <c>Client/assets/cc30-xeng-3985/_restored_scripts/</c>: GS, GW = r000/GameState3985.ts, GameWriter3985.ts; GD = r009/GameDirector3985.ts.
/// </summary>
public sealed class XengFramesTests
{
    private const long Starts = 1_761_000_000_000;

    private const long Ends = 1_761_000_008_000;

    /// <summary>The ring, cell 1 first (HOP-DONG-XENG §10): Dưa hấu, Cam x3, Chuông, BAR x25, BAR x50, BAR x100, Xoài, Ngôi sao, Cam, Táo x3, LUCKY…</summary>
    private static readonly int[] RingKinds = [3, 8, 9, 13, 12, 11, 1, 14, 7, 6, 19, 3, 5, 4, 14, 17, 16, 1, 10, 7, 15, 5, 18, 2];

    private static readonly XengSeat An = new(504, "an", "avatar_03", 9_980_000);

    private static readonly XengSeat Binh = new(77, "binh", "avatar_07", 58_100_950);

    private static readonly XengTableFacts Facts = new(
        [200_000_000, 200_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000, 50_000_000],
        [2, 2, 15, 20, 10, 20, 30, 100, 5, 40],
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000],
        RingKinds,
        [new(XengWire.BigCode, 9), new(XengWire.SmallCode, 19), new(XengWire.TieCode, 18)]);

    /// <summary>A 9 (Tài) and the light on Chuông, cell 3: Tài and Chuông win. The light stood on cell 17 as it started.</summary>
    private static readonly XengShown NineOnBell = new(9, [3], [1, 7], false, 17);

    /// <summary>
    /// Binh, seated: Chuông 2,000 returns 60,000, Xoài 5,000 loses. An (the recipient): Tài 3,000 returns 6,000, Xỉu 1,000 loses. Chi
    /// and Dung, standing: Chuông 1,000 (30,000) and Tài 2,000 (4,000), so "a" holds both.
    /// </summary>
    private static readonly XengRoundWins Wins = new(
        [77, 504],
        new Dictionary<long, XengPlayerWins>
        {
            [77] = new(77, "binh", [new(7, 2_000, 60_000), new(3, 5_000, 0)]),
            [504] = new(504, "an", [new(1, 3_000, 6_000), new(2, 1_000, 0)]),
            [900] = new(900, "chi", [new(7, 1_000, 30_000)]),
            [901] = new(901, "dung", [new(1, 2_000, 4_000)]),
        });

    private static XengTableState State(int phase, IReadOnlyDictionary<int, long>? totals = null) =>
        new(XengWire.TableId, 12, 1234, 42, [Binh, An], phase, Starts, Ends, totals ?? new Dictionary<int, long>());

    private static XengPlayerState Me(IReadOnlyDictionary<int, long>? stakes = null) =>
        new(7, 1234, XengWire.TableId, An, stakes ?? new Dictionary<int, long>());

    [Fact]
    public void The_names_of_the_wire_are_the_clients()
    {
        Assert.Equal("3985", XengWire.ServiceId);
        Assert.Equal("ktrng_3985", XengWire.HistoryGameId);
        Assert.Equal("3985000001", XengWire.TableId);
        Assert.Equal("presence-3985", XengWire.RoomChannel);
        Assert.Equal("presence-3985000001", XengWire.TableChannel);
        Assert.Equal("action/3985/getTopWinnersInfo", XengWire.TopWinnersPath);
        Assert.Equal("action/3985/getTablePlayers", XengWire.TablePlayersPath);
        Assert.Equal("1:10", XengWire.JackpotRate);
        Assert.Equal((20, 21, 22), (XengWire.SmallCode, XengWire.TieCode, XengWire.BigCode));
        int[] scores = [1, 6, 7, 8, 13];
        Assert.Equal([20, 20, 21, 22, 22], scores.Select(XengWire.SideCodeOf));
        Assert.Equal("#001234", XengFrames.GameNumber(1234));
        Assert.Equal("#1234567", XengFrames.GameNumber(1_234_567));
    }

    [Fact]
    public void Money_goes_in_hundredths_where_the_client_multiplies_and_whole_where_it_does_not()
    {
        // tbd, pbd, lbd: hundredths (BW:43), ascending gates, nothing for a gate at 0.
        Assert.Equal("1:20,8:10", XengFrames.GateAmounts(new Dictionary<int, long> { [8] = 1_000, [1] = 2_000, [5] = 0 }));
        // A seat's money: any balance, in hundredths with a point when it has one.
        Assert.Equal("77:binh:avatar_07:581009.5:,504:an:avatar_03:99800:", XengFrames.Seats([Binh, An]));
        Assert.Equal("504:an:avatar_03:99800:0:", XengFrames.PlayerInfo(An));
        // mxa and rob: whole coins (GS:374-389; GW:124).
        Assert.Equal(
            "1:200000000,2:200000000,3:50000000,4:50000000,5:50000000,6:50000000,7:50000000,8:50000000,9:50000000,10:50000000",
            XengFrames.GateLimits(Facts.GateLimits));
        // A stake-derived amount that is no whole number of hundredths is a bug upstream: refused, never rounded.
        Assert.Throws<ArgumentException>(() => XengFrames.Hundredths(150));
        Assert.Equal("1059.4", XengFrames.Balance(105_940));
    }

    [Fact]
    public void The_rules_ring_and_history_are_the_clients_grammar()
    {
        Assert.Equal("1|1:2,2|1:2,3|1:15,4|1:20,5|1:10,6|1:20,7|1:30,8|1:100,9|1:5,10|1:40", XengFrames.BoxRates(Facts.BoxReturns));
        Assert.Equal(
            "1:3,2:8,3:9,4:13,5:12,6:11,7:1,8:14,9:7,10:6,11:19,12:3,13:5,14:4,15:14,16:17,17:16,18:1,19:10,20:7,21:15,22:5,23:18,24:2",
            XengFrames.Ring(RingKinds));
        Assert.Equal("22:9,20:19,21:18", XengFrames.Road(Facts.Road));
        // All ten gates or none: a gate the client has no limit for cannot be bet (bt-betting-gate-manager.ts:51-52).
        Assert.Throws<ArgumentException>(() => XengFrames.GateLimits([1_000]));
        Assert.Throws<ArgumentException>(() => XengFrames.Ring([.. RingKinds.Take(23)]));
    }

    [Theory]
    [InlineData(9, new[] { 3 }, "9|22:3")]
    [InlineData(7, new[] { 23 }, "7|21:23")]
    [InlineData(4, new[] { 11, 6, 9 }, "4|20:11,6,9")]
    [InlineData(13, new[] { 11, 6, 5, 4 }, "13|22:11,6,5,4")]
    public void A_result_is_the_score_its_side_then_the_cells_the_light_stops_on(int score, int[] cells, string r)
    {
        var shown = new XengShown(score, cells, [1], false, 1);

        Assert.Equal(r, XengFrames.Result(shown));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void No_table_before_phase_3_carries_a_result(int phase)
    {
        var table = XengFrames.TableUpdate(State(phase), null);

        Assert.False(table.ContainsKey("r"));
        Assert.False(table.ContainsKey("p"));
        Assert.False(table.ContainsKey("gwr"));
        // 🔴 Nor can it be given one: the light's stop leaves the server with phase 3.
        Assert.Throws<ArgumentException>(() => XengFrames.TableUpdate(State(phase), NineOnBell));
        Assert.Throws<ArgumentException>(() => XengFrames.Table(State(phase), Facts, NineOnBell));
    }

    [Fact]
    public void Phase_3_carries_the_result_and_where_the_light_stands_and_phase_4_the_winning_gates()
    {
        var three = XengFrames.TableUpdate(State(3), NineOnBell);
        var four = XengFrames.TableUpdate(State(4), NineOnBell);

        Assert.Equal(
            $$"""{"tId":"3985000001","v":12,"gn":"#001234","cp":42,"ps":"77:binh:avatar_07:581009.5:,504:an:avatar_03:99800:","cs":"3:{{Starts}}:{{Ends}}","tbd":"","r":"9|22:3","p":17}""",
            three.ToJsonString());
        Assert.Equal("9|22:3", (string?)four["r"]);
        Assert.Equal("1,7", (string?)four["gwr"]);
        Assert.False(four.ContainsKey("p"));
        // A table of phase 3 or 4 without its result draws no light, and its finish throws: refused.
        Assert.Throws<ArgumentException>(() => XengFrames.TableUpdate(State(3), null));
        Assert.Throws<ArgumentException>(() => XengFrames.TableUpdate(State(4), null));
    }

    [Fact]
    public void A_join_gives_the_table_its_rules_ring_chips_and_jackpot_rate()
    {
        var table = XengFrames.Table(State(1, new Dictionary<int, long> { [7] = 3_000 }), Facts, null);

        Assert.Equal(
            $$$"""{"tId":"3985000001","v":12,"gn":"#001234","cp":42,"ps":"77:binh:avatar_07:581009.5:,504:an:avatar_03:99800:","cs":"1:{{{Starts}}}:{{{Ends}}}","tbd":"7:30","mxa":"1:200000000,2:200000000,3:50000000,4:50000000,5:50000000,6:50000000,7:50000000,8:50000000,9:50000000,10:50000000","rh":"22:9,20:19,21:18","rob":"1000,5000,10000,50000,100000,500000,1000000,5000000","gr":"1|1:2,2|1:2,3|1:15,4|1:20,5|1:10,6|1:20,7|1:30,8|1:100,9|1:5,10|1:40","s":"1:3,2:8,3:9,4:13,5:12,6:11,7:1,8:14,9:7,10:6,11:19,12:3,13:5,14:4,15:14,16:17,17:16,18:1,19:10,20:7,21:15,22:5,23:18,24:2","j":"1:10"}""",
            table.ToJsonString());

        var row = XengFrames.Player(Me());
        var join = XengFrames.JoinResult("u-504", Me(), row, table, "join-1");
        Assert.Equal("""{"tableId":"3985000001","mdu":{"dn":"an","mn":9980000,"av":"avatar_03","eui":"504","env":0}}""", join["userInfo"]!.ToJsonString());
        Assert.Same(row, join["u-504"]);
        Assert.Same(table, join["3985000001"]);
        Assert.Equal(("3985", "3985", "presence-3985", "join-1"), ((string?)join["groupId"], (string?)join["serviceId"], (string?)join["gc"], (string?)join["cId"]));
    }

    [Fact]
    public void A_new_round_rebuilds_the_gates_and_the_history()
    {
        var phase0 = XengFrames.NewRound(State(0), Facts);

        Assert.NotNull(phase0["mxa"]);
        Assert.Equal("22:9,20:19,21:18", (string?)phase0["rh"]);
        Assert.False(phase0.ContainsKey("r"));
        Assert.Throws<ArgumentException>(() => XengFrames.NewRound(State(1), Facts));
    }

    [Fact]
    public void The_players_row_has_no_request_numbers_and_its_stakes_once_it_holds_some()
    {
        Assert.Equal("""{"v":7,"gn":"#001234","tId":"3985000001","pi":"504:an:avatar_03:99800:0:","mn":9980000}""", XengFrames.Player(Me()).ToJsonString());
        Assert.Equal(
            """{"v":7,"gn":"#001234","tId":"3985000001","pi":"504:an:avatar_03:99800:0:","mn":9980000,"pbd":"1:30,2:10","ttb":4000}""",
            XengFrames.Player(Me(new Dictionary<int, long> { [2] = 1_000, [1] = 3_000 })).ToJsonString());
    }

    [Fact]
    public void A_bet_result_names_one_command_id_the_client_matches_whole()
    {
        var cbr = XengFrames.BetResult(Me(new Dictionary<int, long> { [1] = 3_000 }), "0f9c2a1e5b7d4c3e8a6b2d1f0e9c8b7a");

        Assert.Equal("0f9c2a1e5b7d4c3e8a6b2d1f0e9c8b7a", (string?)cbr["cId"]);
        Assert.Equal("1:30", (string?)cbr["pbd"]);
        // 🔴 Two ids joined match none of the client's pending commands (GS:173-175).
        Assert.Throws<ArgumentException>(() => XengFrames.BetResult(Me(), "a;b"));
    }

    [Fact]
    public void The_tables_betting_frame_tells_new_bets_by_seat_and_the_rest_as_a()
    {
        var tbr = XengFrames.TableBetting(
            XengWire.TableId,
            3,
            1234,
            new Dictionary<int, long> { [7] = 3_000, [1] = 2_000 },
            new XengNewBets([new XengPlayerBets(77, new Dictionary<int, long> { [7] = 2_000 })], new Dictionary<int, long> { [7] = 1_000, [1] = 2_000 }),
            [Binh, An]);

        Assert.Equal(
            """{"lbd":[{"77":"7:20"},{"a":"1:20,7:10"}],"tId":"3985000001","v":3,"gn":"#001234","tbd":"1:20,7:30","psm":"77:581009.5,504:99800"}""",
            tbr.ToJsonString());
    }

    [Fact]
    public void The_finish_tells_each_player_the_rounds_payouts_in_the_clients_grammar()
    {
        var pfe = XengFrames.Finish(13, 1234, XengWire.TableId, Starts, Ends, NineOnBell, Wins, 504);

        // gwr: Tài and Chuông. brs: An's own winning box, net. pwr: Binh's gross, the standing players' under "a", An's own last.
        // tbr: each winning gate's net over the table. prd: gross back to each seat, to "a", to An last. wam: An's gross; tam 0.
        Assert.Equal(
            $$"""{"cs":"4:{{Starts}}:{{Ends}}","v":13,"gn":"#001234","tId":"3985000001","gwr":"1,7","brs":"1:30:w","pwr":"77:600,a:340,504:60","tbr":"1:50,7:870","prd":"77:7|600,a:1|40;7|300,504:1|60","wam":6000,"tam":0,"ttb":4000}""",
            pfe.ToJsonString());
    }

    [Fact]
    public void A_jackpot_finish_names_its_winners_and_says_js_so_no_box_is_lit()
    {
        var jackpot = new XengShown(8, [23], [1, 2, 3, 4, 5, 6, 7, 8, 9, 10], true, 5);
        var wins = new XengRoundWins(
            [77, 504],
            new Dictionary<long, XengPlayerWins>
            {
                // Tài 1,000 on an 8 with JACKPOT: 10 + 2 = 12,000; Chuông 2,000: 20,000.
                [504] = new(504, "an", [new(1, 1_000, 12_000)]),
                [77] = new(77, "binh", [new(7, 2_000, 20_000)]),
            });

        var pfe = XengFrames.Finish(13, 1234, XengWire.TableId, Starts, Ends, jackpot, wins, 504);

        Assert.Equal("1,2,3,4,5,6,7,8,9,10", (string?)pfe["gwr"]);
        Assert.Equal("77:binh:200,504:an:120|2", (string?)pfe["jpn"]);
        Assert.Equal(1, (int?)pfe["js"]);
        Assert.Equal(12_000, (long?)pfe["wam"]);
        // JACKPOT wins every gate: a result that says otherwise is refused.
        Assert.Throws<ArgumentException>(() => XengFrames.Finish(13, 1234, XengWire.TableId, Starts, Ends, jackpot with { WinningGates = [1] }, wins, 504));
    }

    [Fact]
    public void A_phase_4_row_for_a_join_or_catch_up_replays_the_finish()
    {
        var row = XengFrames.PlayerInFinish(Me(new Dictionary<int, long> { [1] = 3_000, [2] = 1_000 }), Starts, Ends, NineOnBell, Wins);

        Assert.Equal($"4:{Starts}:{Ends}", (string?)row["cs"]);
        Assert.Equal("1:30:w", (string?)row["brs"]);
        Assert.Equal(6_000, (long?)row["wam"]);
        Assert.False(row.ContainsKey("js"));
    }

    [Fact]
    public void The_history_popup_gets_one_round_a_page_with_the_lit_kinds_and_the_score()
    {
        var body = XengRestBodies.UserHistory(
            [new XengHistoryRound(1234, Starts, 9, [19, 11, 7], [new(8, 1_000, 100_000), new(6, 3_000, 60_000), new(2, 2_000, 0)])],
            1,
            5);

        Assert.Equal(
            $$$"""{"data":{"resultList":[{"gameNum":"#001234","timeMilli":{{{Starts}}},"gain":154000,"items":[{"code":2,"value":2000,"gain":-2000},{"code":6,"value":3000,"gain":57000},{"code":8,"value":1000,"gain":99000}],"result":[{"commonSIds":[19,11,7],"scoreSId":22,"score":9}]}],"curPage":1,"totalPage":5}}""",
            body.ToJsonString());
        Assert.Throws<ArgumentException>(() => XengRestBodies.UserHistory([new XengHistoryRound(1, Starts, 9, [19, 11, 7, 5, 3], [])], 1, 1));
    }

    [Fact]
    public void The_top_winners_and_the_table_players_are_the_popups_shapes()
    {
        Assert.Equal(
            """{"data":{"winners":[{"rank":1,"displayName":"binh","winAmount":600000,"avt":"avatar_07"},{"rank":2,"displayName":"an","winAmount":6000,"avt":"avatar_03"}]}}""",
            XengRestBodies.TopWinners([new XengWinner("binh", 600_000, "avatar_07"), new XengWinner("an", 6_000, "avatar_03")]).ToJsonString());
        Assert.Equal(
            """{"data":{"currPage":1,"totalPage":1,"players":"77:binh:avatar_07:581009.5:"}}""",
            XengRestBodies.TablePlayers(1, 1, [Binh]).ToJsonString());
    }
}
