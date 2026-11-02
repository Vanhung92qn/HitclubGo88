using System.Reflection;
using System.Text.Json.Nodes;
using Platform.Protocol.Roulette;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette 3D's golden frames and REST bodies (docs/HOP-DONG-ROULETTE.md §4–7): every name as the client reads it, character for character, and 🔴 every amount in the unit
/// that field goes in on THIS client: thousands, millions, hundredths or whole coins. Client sources from <c>Client/assets/cc30-roulette-3D-3959/_restored_scripts/</c>:
/// GW, BW, GS, PW = r000/GameWriter3959.ts, BetWriter3959.ts, GameState3959.ts, PlayerWriter3959.ts; FS = r012/FinishState3959.ts; NA, HC = r007/NumberAnalytic3959.ts,
/// HotColdAnalytic3959.ts; HI, RI, PH = r009/HistoryItem3959.ts, ResultItem3959.ts, PopupHistory3959.ts.
/// </summary>
public sealed class RouletteFramesTests
{
    private const long Starts = 1_761_000_000_000;

    private const long Ends = 1_761_000_029_000;

    private const string Gg = "1:35:50,2:17:100,3:11:150,4:8:200,5:5:300,6:2:500,7:2:500,8:1:1000,9:1:1000,10:1:1000";

    private static readonly RouletteSeat An = new(504, "an", "avatar_03", 9_980_000);

    private static readonly RouletteSeat Binh = new(77, "binh", "avatar_07", 58_100_950);

    /// <summary>17 comes: its straight (gate 18), Black, Odd, the first half's Low, the second dozen, the second column… a sample of its gates.</summary>
    private static readonly RouletteResult Seventeen = new(17, [18, 156, 157, 159]);

    private static readonly IReadOnlyList<RouletteGroupRule> Groups =
    [
        new(1, 35, 50_000_000), new(2, 17, 100_000_000), new(3, 11, 150_000_000), new(4, 8, 200_000_000), new(5, 5, 300_000_000),
        new(6, 2, 500_000_000), new(7, 2, 500_000_000), new(8, 1, 1_000_000_000), new(9, 1, 1_000_000_000), new(10, 1, 1_000_000_000),
    ];

    private static readonly RouletteTableFacts Facts = new(
        Groups,
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000],
        [new(0), new(32), new(15)],
        [17, 0, 3, 5, 9],
        [36, 1, 2, 4, 6]);

    /// <summary>
    /// Binh, seated: 2,000 on 17 pays 72,000, 5,000 on Red loses. An (the recipient): 3,000 on Odd pays 6,000, 1,000 on 5 loses. Chi, Dung, standing: 1,000 on 17 (36,000) and
    /// 2,000 on Odd (4,000), so "a" holds both.
    /// </summary>
    private static readonly RouletteRoundWins Wins = new(
        [77, 504],
        new Dictionary<long, RoulettePlayerWins>
        {
            [77] = new(77, [new(18, 2_000, 72_000), new(155, 5_000, 0)]),
            [504] = new(504, [new(157, 3_000, 6_000), new(6, 1_000, 0)]),
            [900] = new(900, [new(18, 1_000, 36_000)]),
            [901] = new(901, [new(157, 2_000, 4_000)]),
        });

    private static RouletteTableState State(int phase, IReadOnlyDictionary<int, long>? totals = null) =>
        new(RouletteWire.TableId, 12, 1234, 42, [Binh, An], phase, Starts, Ends, totals ?? new Dictionary<int, long>());

    private static RoulettePlayerState Me(IReadOnlyDictionary<int, long>? stakes = null, long index = 0, long lastIndex = 0) =>
        new(7, 1234, RouletteWire.TableId, An, stakes ?? new Dictionary<int, long>(), index, lastIndex);

    [Fact]
    public void The_names_of_the_wire_are_the_clients()
    {
        Assert.Equal("3959", RouletteWire.ServiceId);
        Assert.Equal("ktrng_3959", RouletteWire.HistoryGameId);
        Assert.Equal("3959000001", RouletteWire.TableId);
        Assert.Equal("presence-3959", RouletteWire.RoomChannel);
        Assert.Equal("presence-3959000001", RouletteWire.TableChannel);
        Assert.Equal("cancel-bet", RouletteWire.CancelBet);
        Assert.Equal("cbs", RouletteWire.CancelResult);
        Assert.Equal("0049", RouletteWire.CancelFailed);
        Assert.Equal("0039", RouletteWire.NothingToCancel);
        Assert.Equal("history/getStatisticHistoryFull", RouletteWire.StatisticPath);
        Assert.Equal("action/3959/getTopWinnersInfo", RouletteWire.TopWinnersPath);
        Assert.Equal("action/3959/getTablePlayers", RouletteWire.TablePlayersPath);
    }

    [Fact]
    public void Money_goes_in_each_fields_own_unit_never_in_sicbos()
    {
        // tbd, pbd, lbd, cbd: thousands (BW:108, 134; GS:139), not Sicbo's hundredths.
        Assert.Equal("39:5,155:1000", RouletteFrames.GateAmounts(new Dictionary<int, long> { [155] = 1_000_000, [39] = 5_000 }));
        // A seat's money: hundredths (PW:29).
        Assert.Equal("77:binh:avatar_07:581009.5:,504:an:avatar_03:99800:", RouletteFrames.Seats([Binh, An]));
        Assert.Equal("504:an:avatar_03:99800:0:", RouletteFrames.PlayerInfo(An));
        // rob: thousands (GW:87).
        Assert.Equal("1,5,10,50,100,500,1000,5000,10000,50000", RouletteFrames.Chips(Facts.Chips));
        // gg's limits: millions (GS:119; GW:534).
        Assert.Equal(Gg, RouletteFrames.GroupRules(Groups));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(999)]
    [InlineData(1_500)]
    public void An_amount_that_is_not_whole_thousands_is_refused(long coins)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteFrames.Thousands(coins));
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteFrames.GateAmounts(new Dictionary<int, long> { [1] = coins }));
    }

    /// <summary>🔴 The client only assigns the gates it is told (BW:234-247): a gate cancelled to nothing must be heard as "39:0" on the table, and is not a stake of a player.</summary>
    [Fact]
    public void A_gate_at_zero_stays_in_the_tables_total_and_out_of_a_players_stakes()
    {
        var totals = new Dictionary<int, long> { [39] = 0, [1] = 2_000 };
        Assert.Equal("1:2,39:0", RouletteFrames.TableAmounts(totals));
        Assert.Equal("1:2", RouletteFrames.GateAmounts(totals));
        Assert.Equal("1:2,39:0", RouletteFrames.TableUpdate(State(1, totals))["tbd"]!.GetValue<string>());
    }

    [Fact]
    public void Gg_needs_all_ten_groups_in_order_with_whole_millions()
    {
        Assert.Throws<ArgumentException>(() => RouletteFrames.GroupRules(Groups.Take(9).ToList()));
        Assert.Throws<ArgumentException>(() => RouletteFrames.GroupRules(Groups.Reverse().ToList()));
        Assert.Throws<ArgumentException>(() => RouletteFrames.GroupRules(Groups.Select(rule => rule.Group == 1 ? rule with { Limit = 1_500_000 } : rule).ToList()));
    }

    /// <summary>🔴 The client has no state 3: <c>TIMELINE_OF_STATE[3].fsmState</c> throws (GS:39-62).</summary>
    [Fact]
    public void Phase_3_does_not_exist()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteFrames.Cs(3, Starts, Ends));
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteFrames.TableUpdate(State(3)));
        Assert.Equal($"0:{Starts}:{Ends}", RouletteFrames.Cs(0, Starts, Ends));
        Assert.Equal($"4:{Starts}:{Ends}", RouletteFrames.Cs(4, Starts, Ends));
    }

    [Fact]
    public void The_table_of_a_join_has_the_rules_the_chips_the_road_and_the_last_number()
    {
        var table = RouletteFrames.Table(State(1, new Dictionary<int, long> { [18] = 3_000 }), Facts);

        Assert.Equal(RouletteWire.TableId, table["tId"]!.GetValue<string>());
        Assert.Equal(12, table["v"]!.GetValue<long>());
        Assert.Equal("#1234", table["gn"]!.GetValue<string>());
        Assert.Equal(42, table["cp"]!.GetValue<int>());
        Assert.Equal($"1:{Starts}:{Ends}", table["cs"]!.GetValue<string>());
        Assert.Equal("18:3", table["tbd"]!.GetValue<string>());
        Assert.Equal(Gg, table["gg"]!.GetValue<string>());
        Assert.Equal("1,5,10,50,100,500,1000,5000,10000,50000", table["rob"]!.GetValue<string>());
        Assert.Equal("17:0:3:5:9,36:1:2:4:6", table["hc"]!.GetValue<string>());
        Assert.Equal("0:0:0,32:0:0,15:0:0", table["rh"]!.GetValue<string>());
        // A string: the number 0 would read as no last number (GW:129-131).
        Assert.Equal("0", table["lhr"]!.GetValue<string>());
        foreach (var absent in new[] { "mxa", "gr", "md5", "feav", "rh2", "dr", "gwr" })
        {
            Assert.Null(table[absent]);
        }
    }

    [Fact]
    public void A_table_with_no_past_says_nothing_of_it()
    {
        var table = RouletteFrames.Table(State(0), Facts with { Road = [], Hot = [], Cold = [] });

        Assert.Null(table["hc"]);
        Assert.Null(table["rh"]);
        Assert.Null(table["lhr"]);
        Assert.Equal(Gg, table["gg"]!.GetValue<string>());
    }

    [Fact]
    public void A_new_round_is_told_in_phase_0_with_its_rules_and_road_and_no_chips()
    {
        var tsu = RouletteFrames.NewRound(State(0), Facts);

        Assert.Equal(Gg, tsu["gg"]!.GetValue<string>());
        Assert.Equal("17:0:3:5:9,36:1:2:4:6", tsu["hc"]!.GetValue<string>());
        Assert.Equal("0:0:0,32:0:0,15:0:0", tsu["rh"]!.GetValue<string>());
        Assert.Null(tsu["rob"]);
        Assert.Throws<ArgumentException>(() => RouletteFrames.NewRound(State(1), Facts));
    }

    [Fact]
    public void Tbr_tells_the_new_bets_by_seat_and_under_a()
    {
        var tbr = RouletteFrames.TableBetting(
            RouletteWire.TableId,
            3,
            1234,
            new Dictionary<int, long> { [18] = 3_000, [155] = 0 },
            new RouletteNewBets([new(77, new Dictionary<int, long> { [18] = 2_000 })], new Dictionary<int, long> { [18] = 1_000 }),
            [Binh, An]);

        Assert.Equal("""[{"77":"18:2"},{"a":"18:1"}]""", tbr["lbd"]!.ToJsonString());
        Assert.Equal("18:3,155:0", tbr["tbd"]!.GetValue<string>());
        Assert.Equal("77:581009.5,504:99800", tbr["psm"]!.GetValue<string>());
        Assert.Equal(3, tbr["v"]!.GetValue<long>());
    }

    [Fact]
    public void A_players_row_has_its_stakes_in_thousands_its_total_whole_and_no_result()
    {
        var row = RouletteFrames.Player(Me(new Dictionary<int, long> { [18] = 2_000, [157] = 3_000 }, 4, 3));

        Assert.Equal("18:2,157:3", row["pbd"]!.GetValue<string>());
        Assert.Equal(5_000, row["ttb"]!.GetValue<long>());
        Assert.Equal(9_980_000, row["mn"]!.GetValue<long>());
        Assert.Equal("4:3", row["idx"]!.GetValue<string>());
        Assert.Equal("504:an:avatar_03:99800:0:", row["pi"]!.GetValue<string>());
        Assert.Null(row["dr"]);
        Assert.Null(row["cs"]);
    }

    [Fact]
    public void Cbr_names_its_commands()
    {
        var cbr = RouletteFrames.BetResult(Me(new Dictionary<int, long> { [18] = 2_000 }), ["a", "b"]);

        Assert.Equal("a;b", cbr["cId"]!.GetValue<string>());
        Assert.Equal("18:2", cbr["pbd"]!.GetValue<string>());
    }

    /// <summary>🔴 The client takes a cbs by its EXACT command (GS:245) and walks cbd unchecked (BW:181, 188).</summary>
    [Fact]
    public void Cbs_names_what_came_back_under_its_command_and_never_says_nothing()
    {
        var cbs = RouletteFrames.CancelResult(9, 1234, new Dictionary<int, long> { [155] = 5_000, [18] = 2_000 }, 0, "c-1");

        Assert.Equal(9, cbs["v"]!.GetValue<long>());
        Assert.Equal("#1234", cbs["gn"]!.GetValue<string>());
        Assert.Equal("18:2,155:5", cbs["cbd"]!.GetValue<string>());
        Assert.Equal(0, cbs["ttb"]!.GetValue<long>());
        Assert.Equal("c-1", cbs["cId"]!.GetValue<string>());
        Assert.Equal("c-1", cbs["commandId"]!.GetValue<string>());
        Assert.Null(cbs["pbd"]);

        Assert.Throws<ArgumentException>(() => RouletteFrames.CancelResult(9, 1234, new Dictionary<int, long>(), 0, "c-1"));
        Assert.Throws<ArgumentException>(() => RouletteFrames.CancelResult(9, 1234, new Dictionary<int, long> { [18] = 0 }, 0, "c-1"));
    }

    [Fact]
    public void Pfe_tells_the_number_and_the_wins_gross_and_net_each_as_the_client_reads_it()
    {
        var pfe = RouletteFrames.Finish(20, 1234, RouletteWire.TableId, Starts, Ends, Seventeen, Wins, 504, 10_006_000);

        Assert.Equal($"4:{Starts}:{Ends}", pfe["cs"]!.GetValue<string>());
        Assert.Equal(20, pfe["v"]!.GetValue<long>());
        Assert.Equal("#1234", pfe["gn"]!.GetValue<string>());
        Assert.Equal(RouletteWire.TableId, pfe["tId"]!.GetValue<string>());
        Assert.Equal(17, pfe["dr"]!.GetValue<int>());
        Assert.Equal("18,156,157,159", pfe["gwr"]!.GetValue<string>());
        // pbr: the recipient's own, GROSS in thousands (GW:627-641).
        Assert.Equal("157:6", pfe["pbr"]!.GetValue<string>());
        // tbr: each winning gate's NET over the whole table (GW:643-667): 17 pays 70 + 35, Odd 3 + 2.
        Assert.Equal("18:105,157:5", pfe["tbr"]!.GetValue<string>());
        // prd: GROSS, the seated, "a", the recipient last (GW:669-691).
        Assert.Equal("77:18|72,a:18|36;157|4,504:157|6", pfe["prd"]!.GetValue<string>());
        // pwr: GROSS beside a seat; the recipient's own and "a" have no line (GW:693-712).
        Assert.Equal("77:72", pfe["pwr"]!.GetValue<string>());
        // wam, mn: whole coins (GW:199-200, 236).
        Assert.Equal(6_000, pfe["wam"]!.GetValue<long>());
        Assert.Equal(10_006_000, pfe["mn"]!.GetValue<long>());
        foreach (var absent in new[] { "brs", "tam", "ti", "cr", "sr", "key", "keyI", "keyR", "md5", "feav", "jp", "jpw", "jaw", "nw" })
        {
            Assert.Null(pfe[absent]);
        }
    }

    /// <summary>The jackpot's fields (GW:178-184, 206, 571-602): the gold as numbers, the meter whole; a pop lights the title and sets the meter after. A player's own <c>jpw</c> never: no pop reaches a wallet.</summary>
    [Fact]
    public void Pfe_tells_the_jackpot_when_it_runs()
    {
        var quiet = RouletteFrames.Finish(20, 1234, RouletteWire.TableId, Starts, Ends, Seventeen, Wins, 504, jackpot: new RouletteJackpotShown([], 50_001_000, 0, 0));
        Assert.Equal(50_001_000, quiet["ja"]!.GetValue<long>());
        Assert.Null(quiet["nw"]);
        Assert.Null(quiet["jp"]);
        Assert.Null(quiet["jaw"]);

        var forShow = RouletteFrames.Finish(20, 1234, RouletteWire.TableId, Starts, Ends, Seventeen, Wins, 504, jackpot: new RouletteJackpotShown([3, 30], 50_001_000, 0, 0));
        Assert.Equal("3,30", forShow["nw"]!.GetValue<string>());
        Assert.Null(forShow["jp"]);

        var popped = RouletteFrames.Finish(20, 1234, RouletteWire.TableId, Starts, Ends, Seventeen, Wins, 504, jackpot: new RouletteJackpotShown([17], 70_000_000, 70_000_000, 50_000_000));
        Assert.Equal("17", popped["nw"]!.GetValue<string>());
        Assert.Equal(70_000_000, popped["ja"]!.GetValue<long>());
        Assert.Equal(70_000_000, popped["jp"]!.GetValue<long>());
        Assert.Equal(50_000_000, popped["jaw"]!.GetValue<long>());
        Assert.Null(popped["jpw"]);

        var row = RouletteFrames.PlayerInFinish(Me(), Starts, Ends, Seventeen, Wins, new RouletteJackpotShown([17], 70_000_000, 70_000_000, 50_000_000));
        Assert.Equal("17", row["nw"]!.GetValue<string>());

        Assert.Equal(50_001_000, RouletteFrames.Table(State(1), Facts with { Jackpot = 50_001_000 })["ja"]!.GetValue<long>());
        Assert.Equal(50_001_000, RouletteFrames.NewRound(State(0), Facts with { Jackpot = 50_001_000 })["ja"]!.GetValue<long>());
        Assert.Null(RouletteFrames.Table(State(1), Facts)["ja"]);
    }

    /// <summary>🔴 NOT the <c>{data: {…}}</c> of the other calls: the popup reads <c>total</c> and <c>data</c> off the answer itself (PopupJackpotHistory3959.ts:150-160).</summary>
    [Fact]
    public void The_jackpots_history_is_laid_out_as_its_popup_reads_it()
    {
        var body = RouletteRestBodies.JackpotHistory(
            7,
            [new RouletteJackpotPop(1_761_000_000_000, 1234, 70_000_000, 18, [new RouletteJackpotPopWinner("Thu Trang", 52_500_000), new RouletteJackpotPopWinner("Hoang Nam", 17_500_000)])]);

        Assert.Equal(7, body["total"]!.GetValue<long>());
        var line = body["data"]![0]!;
        Assert.Equal(1_761_000_000_000, line["time"]!.GetValue<long>());
        Assert.Equal("#1234", line["gn"]!.GetValue<string>());
        Assert.Equal(70_000_000, line["jpAmt"]!.GetValue<long>());
        Assert.Equal(18, line["extDt"]!["gate"]!.GetValue<int>());
        Assert.Equal(("Thu Trang", 52_500_000, false), (line["pl"]![0]!["dn"]!.GetValue<string>(), line["pl"]![0]!["winAmt"]!.GetValue<long>(), line["pl"]![0]!["isCU"]!.GetValue<bool>()));
        Assert.Empty(RouletteRestBodies.JackpotHistory(0, [])["data"]!.AsArray());
    }

    [Fact]
    public void A_pfe_for_a_player_who_won_nothing_still_ends_prd_with_it_and_an_unread_balance_is_left_out()
    {
        var pfe = RouletteFrames.Finish(20, 1234, RouletteWire.TableId, Starts, Ends, Seventeen, Wins, 999);

        Assert.Equal(string.Empty, pfe["pbr"]!.GetValue<string>());
        Assert.Equal(0, pfe["wam"]!.GetValue<long>());
        Assert.Null(pfe["mn"]);
        Assert.EndsWith(",999:", pfe["prd"]!.GetValue<string>(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_win_the_number_does_not_allow_is_refused()
    {
        RouletteRoundWins Paying(RouletteGateWin gate) => new([], new Dictionary<long, RoulettePlayerWins> { [504] = new(504, [gate]) });

        // A losing gate that paid, a winning gate that paid no more than its stake, a return on no stake.
        Assert.Throws<ArgumentException>(() => RouletteFrames.Finish(1, 1, "t", Starts, Ends, Seventeen, Paying(new(155, 1_000, 2_000)), 504));
        Assert.Throws<ArgumentException>(() => RouletteFrames.Finish(1, 1, "t", Starts, Ends, Seventeen, Paying(new(157, 1_000, 1_000)), 504));
        Assert.Throws<ArgumentException>(() => RouletteFrames.Finish(1, 1, "t", Starts, Ends, Seventeen, Paying(new(18, 0, 1_000)), 504));
    }

    [Fact]
    public void A_result_names_a_number_of_the_wheel_among_its_winning_gates()
    {
        var noWin = new RouletteRoundWins([], new Dictionary<long, RoulettePlayerWins>());

        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteFrames.Finish(1, 1, "t", Starts, Ends, new RouletteResult(37, [38]), noWin, 504));
        // The number's own straight (number + 1) must be among them: the id and the number are two things (docs/HOP-DONG-ROULETTE.md §11).
        Assert.Throws<ArgumentException>(() => RouletteFrames.Finish(1, 1, "t", Starts, Ends, new RouletteResult(17, [17, 156]), noWin, 504));
    }

    /// <summary>🔴 A phase-4 row without <c>dr</c> or <c>cs</c> spins to nothing (GW:165, 210; FS:118-136), and a row with the result before phase 4 shows the ball early.</summary>
    [Fact]
    public void A_table_in_phase_4_goes_with_a_row_that_carries_the_result_and_no_other_does()
    {
        var finishTable = RouletteFrames.Table(State(4), Facts);
        var finishRow = RouletteFrames.PlayerInFinish(Me(), Starts, Ends, Seventeen, Wins);
        Assert.Equal(17, finishRow["dr"]!.GetValue<int>());
        Assert.Equal($"4:{Starts}:{Ends}", finishRow["cs"]!.GetValue<string>());
        Assert.Equal(6_000, finishRow["wam"]!.GetValue<long>());
        Assert.Equal(9_980_000, finishRow["mn"]!.GetValue<long>());

        Assert.NotNull(RouletteFrames.JoinResult("504", Me(), finishRow.DeepClone().AsObject(), finishTable.DeepClone().AsObject(), "j"));
        Assert.NotNull(RouletteFrames.MultiState("504", RouletteWire.TableId, finishRow.DeepClone().AsObject(), finishTable.DeepClone().AsObject(), "g"));
        Assert.Throws<ArgumentException>(() => RouletteFrames.JoinResult("504", Me(), RouletteFrames.Player(Me()), finishTable.DeepClone().AsObject(), "j"));
        Assert.Throws<ArgumentException>(() => RouletteFrames.MultiState("504", RouletteWire.TableId, RouletteFrames.Player(Me()), finishTable.DeepClone().AsObject(), "g"));

        var bettingTable = RouletteFrames.Table(State(1), Facts);
        Assert.Throws<ArgumentException>(() => RouletteFrames.JoinResult("504", Me(), finishRow.DeepClone().AsObject(), bettingTable.DeepClone().AsObject(), "j"));
    }

    [Fact]
    public void The_join_and_the_catch_up_are_keyed_as_the_client_reads_them()
    {
        var nlr = RouletteFrames.JoinResult("504", Me(), RouletteFrames.Player(Me()), RouletteFrames.Table(State(1), Facts), "j-1");
        Assert.Equal(RouletteWire.TableId, nlr["userInfo"]!["tableId"]!.GetValue<string>());
        Assert.Equal("504", nlr["userInfo"]!["mdu"]!["eui"]!.GetValue<string>());
        Assert.Equal(9_980_000, nlr["userInfo"]!["mdu"]!["mn"]!.GetValue<long>());
        Assert.NotNull(nlr["504"]);
        Assert.NotNull(nlr[RouletteWire.TableId]);
        Assert.Equal("3959", nlr["serviceId"]!.GetValue<string>());
        Assert.Equal("presence-3959", nlr["gc"]!.GetValue<string>());
        Assert.Equal("j-1", nlr["cId"]!.GetValue<string>());

        var mst = RouletteFrames.MultiState("504", RouletteWire.TableId, RouletteFrames.Player(Me()), RouletteFrames.Table(State(2), Facts), "g-1");
        Assert.Equal("g-1", mst["cId"]!.GetValue<string>());
        Assert.Equal("g-1", mst["commandId"]!.GetValue<string>());
    }

    /// <summary>A name holding a separator would shift every field after it.</summary>
    [Fact]
    public void A_name_cannot_shift_the_fields()
    {
        Assert.Equal("1:a b c:avatar_01:10:", RouletteFrames.Seats([new RouletteSeat(1, "a:b,c", "avatar_01", 1_000)]));
    }

    /// <summary>
    /// 🔴 Only phase 4's builders take a result: no other public builder of a frame has a way to write one, whatever a narrator does (docs/THIET-KE-ROULETTE.md §4.8). A
    /// new one taking a <see cref="RouletteResult"/> or wins fails here, and has to be looked at.
    /// </summary>
    [Fact]
    public void A_result_can_reach_no_frame_but_phase_4s()
    {
        var builders = typeof(RouletteFrames).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(RouletteResult) || parameter.ParameterType == typeof(RouletteRoundWins)))
            .Select(method => method.Name)
            .Distinct()
            .Order()
            .ToList();

        Assert.Equal(["Finish", "OwnWins", "Payouts", "PlayerInFinish", "SeatWins", "TableNet", "WinningGates"], builders);
        Assert.DoesNotContain(typeof(RouletteTableState).GetProperties(), property => property.PropertyType == typeof(RouletteResult));
        Assert.DoesNotContain(typeof(RoulettePlayerState).GetProperties(), property => property.PropertyType == typeof(RouletteResult));
    }

    /// <summary>🔴 <c>dozens</c> has five entries, the three at 2, 3, 4 (NA:52-54), and <c>numberDetails[0]</c> is the zero's (HC:214-226).</summary>
    [Fact]
    public void The_statistics_are_laid_out_as_the_popups_index_them()
    {
        var block = new RouletteStatisticBlock(
            [17, 5],
            [1, 2],
            [.. Enumerable.Range(0, 37).Select(number => number == 0 ? 7.5 : 2.5)],
            48,
            44.5,
            40,
            52.5,
            30,
            62.5,
            [10, 20, 30],
            [11, 22, 33]);

        var body = RouletteRestBodies.Statistic([block], [new(17), new(0, 5, 1)]);

        var data = body["data"]!;
        var one = data["statistic"]![0]!;
        Assert.Equal("[17,5]", one["hot"]!.ToJsonString());
        Assert.Equal("[1,2]", one["cold"]!.ToJsonString());
        Assert.Equal(37, one["numberDetails"]!.AsArray().Count);
        Assert.Equal(0, one["numberDetails"]![0]!["type"]!.GetValue<int>());
        Assert.Equal(7.5, one["numberDetails"]![0]!["per"]!.GetValue<double>());
        Assert.Equal(36, one["numberDetails"]![36]!["type"]!.GetValue<int>());
        // [red, black], [odd, even], [low, high].
        Assert.Equal("""[{"per":48},{"per":44.5}]""", one["blackRed"]!.ToJsonString());
        Assert.Equal("""[{"per":40},{"per":52.5}]""", one["evenOdd"]!.ToJsonString());
        Assert.Equal("""[{"per":30},{"per":62.5}]""", one["numbers"]!.ToJsonString());
        Assert.Equal("""[{"per":10},{"per":20},{"per":30}]""", one["columns"]!.ToJsonString());
        Assert.Equal("""[{"per":0},{"per":0},{"per":11},{"per":22},{"per":33}]""", one["dozens"]!.ToJsonString());
        Assert.Equal("""[{"type":17,"luckyType":0,"isWinJp":0},{"type":0,"luckyType":5,"isWinJp":1}]""", data["latestRsList"]!.ToJsonString());
    }

    [Fact]
    public void A_block_that_is_not_whole_is_refused()
    {
        var block = new RouletteStatisticBlock([], [], [1, 2], 0, 0, 0, 0, 0, 0, [1, 2, 3], [1, 2, 3]);
        Assert.Throws<ArgumentException>(() => RouletteRestBodies.Statistic([block], []));
    }

    /// <summary><c>code</c> is the gate id, <c>value</c> the stake, <c>gain</c> signed (HI:157-170); <c>result[0].type</c> the number (RI:90-99); the round's <c>gain</c> its net (PH:192).</summary>
    [Fact]
    public void The_history_is_one_round_a_page_with_its_gates_and_its_number()
    {
        var body = RouletteRestBodies.UserHistory(
            [new RouletteHistoryRound(1234, 1_761_000_000_000, 17, [new(157, 3_000, 6_000), new(6, 1_000, 0)])],
            1,
            5);

        var data = body["data"]!;
        Assert.Equal(1, data["curPage"]!.GetValue<int>());
        Assert.Equal(5, data["totalPage"]!.GetValue<int>());
        var round = data["resultList"]![0]!;
        Assert.Equal("#1234", round["gameNum"]!.GetValue<string>());
        Assert.Equal(1_761_000_000_000, round["timeMilli"]!.GetValue<long>());
        Assert.Equal(2_000, round["gain"]!.GetValue<long>());
        Assert.Null(round["jpAmt"]);
        Assert.Equal("""[{"code":6,"value":1000,"gain":-1000},{"code":157,"value":3000,"gain":3000}]""", round["items"]!.ToJsonString());
        Assert.Equal("""[{"type":17}]""", round["result"]!.ToJsonString());
    }

    [Fact]
    public void The_players_list_is_sicbos_shape_and_the_top_ranks_from_one()
    {
        var players = RouletteRestBodies.TablePlayers(2, 3, [Binh, An])["data"]!;
        Assert.Equal(2, players["currPage"]!.GetValue<int>());
        Assert.Equal(3, players["totalPage"]!.GetValue<int>());
        Assert.Equal("77:binh:avatar_07:581009.5:,504:an:avatar_03:99800:", players["players"]!.GetValue<string>());
        Assert.Null(players["totalHits"]);

        var winners = RouletteRestBodies.TopWinners([new("binh", 72_000, "avatar_07"), new("an", 6_000, "avatar_03")])["data"]!["winners"]!;
        Assert.Equal("""{"rank":1,"displayName":"binh","winAmount":72000,"avt":"avatar_07"}""", winners[0]!.ToJsonString());
        Assert.Equal(2, winners[1]!["rank"]!.GetValue<int>());
    }
}
