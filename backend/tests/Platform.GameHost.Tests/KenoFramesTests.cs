using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Games.Keno;
using Platform.Protocol.Keno;

namespace Platform.GameHost.Tests;

/// <summary>
/// Keno's golden frames (docs/HOP-DONG-KENO.md §4–5): every name as the client reads it, character for character — cc30 speaks JSON alone.
/// Client sources are cited from <c>Client/assets/cc30-keno-3995/_restored_scripts/</c>: GW = r000/GameWriter3995.ts, GS = r000/GameState3995.ts,
/// CFG = r000/Config3995.ts, GD = r010/GameDirector3995.ts; BGS, BGT = cc-common/_restored_scripts/r023/BTGameState.ts, BTGameStateTable.ts.
/// The rules' strings are the owner's table written out by hand (docs/THIET-KE-KENO.md §4.1), never by the code under test.
/// </summary>
public sealed class KenoFramesTests
{
    private const string Gr =
        "1|1:1.95,2|1:1.95,3|1:78,4|1:2.1,5|1:2.1,6|1:9.4,7|1:2.7,8|1:2.7,9|1:3.4,10|1:1.95,11|1:1.95,12|1:9.7,13|1:4.9,14|1:2.35,15|1:4.9,16|1:9.7,17|1:3.95,18|1:3.85,19|1:3.95,20|1:3.85";

    private const string Er = "2|2:16.5,3|2:3;3:45,4|2:1.5;3:9;4:120,5|3:6;4:35;5:400,6|4:23;5:200,7|4:15;5:30;6:200;7:2000,8|5:38;6:300;7:2000";

    private const string Mxa =
        "1:1000000000,2:1000000000,3:20000000,4:900000000,5:900000000,6:200000000,7:700000000,8:700000000,9:500000000,10:1000000000,11:1000000000,"
        + "12:200000000,13:400000000,14:800000000,15:400000000,16:200000000,17:500000000,18:500000000,19:500000000,20:500000000,21:10000000";

    /// <summary>The ten balls of this round in the order they fall: total 205, five of 1..20.</summary>
    private const string Balls = "38,3,26,7,11,34,15,19,22,30";

    private static readonly KenoSeat An = new(504, "an", "avatar_03", 9_980_000);
    private static readonly KenoSeat Binh = new(77, "binh", "avatar_07", 58_100_950);

    /// <summary>The previous round: total 68, Xỉu; its balls fell in this order and lie rising on the tray.</summary>
    private static readonly KenoPastRound Previous = new([12, 1, 9, 4, 2, 11, 6, 10, 5, 8], 68, 2);

    private static readonly KenoTableFacts Facts = new(
        [.. Enumerable.Range(1, 20).Select(GateLimits.Approved.Of)],
        GateLimits.Approved.Tickets,
        [.. Gates.All.Select(Paytable.ReturnHundredths)],
        [.. TicketPaytable.Tiers.Select(tier => new KenoTicketRate(tier.Numbers, tier.Hits, tier.ReturnHundredths))],
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000],
        [10_000, 50_000, 100_000, 500_000, 1_000_000],
        [3, 1, 2, 2, 1],
        Previous,
        [7, 12, 30, 33, 40],
        [1, 9, 18, 25, 36]);

    private static readonly KenoTicketBoardLine[] Board = [new(6, 3, [[1, 2], [3, 4], [5, 6]]), new(8, 1, [[1, 2, 3], [4, 5, 6], [7, 8]])];

    /// <summary>Total 205: Điểm 205, Hổ, Giữa, Lẻ, Thủy win; the 30th ball makes the last four sure, the 19th makes Giữa sure.</summary>
    private static readonly KenoReveal Reveal = new(
        [38, 3, 26, 7, 11, 34, 15, 19, 22, 30],
        205,
        3,
        [3, 5, 9, 11, 14],
        [new KenoSureWin(19, [9]), new KenoSureWin(30, [3, 5, 11, 14])],
        [1, 2, 4, 5, 6, 8, 9, 10, 11, 12]);

    /// <summary>An: Tài 2,000 lost, Lẻ 1,000 back 1,950; ticket 1 [3, 7] two of two back 165,000, ticket 2 [1..6] one of six, nothing.</summary>
    private static readonly KenoPlayerWins AnWins = new(
        504,
        [new KenoGateWin(1, 2_000, 0), new KenoGateWin(11, 1_000, 1_950)],
        [new KenoTicketWin(1, [3, 7], 2, 10_000, 165_000), new KenoTicketWin(2, [3], 4, 20_000, 0)]);

    /// <summary>Binh, seated: Hổ 10,000 back 21,000, Xỉu 5,000 lost. A player not seated: Điểm 205 1,000 back 78,000, a ticket back 165,000.</summary>
    private static readonly KenoRoundWins Wins = new(
        [504, 77],
        new Dictionary<long, KenoPlayerWins>
        {
            [504] = AnWins,
            [77] = new(77, [new KenoGateWin(5, 10_000, 21_000), new KenoGateWin(2, 5_000, 0)], []),
            [900] = new(900, [new KenoGateWin(3, 1_000, 78_000)], [new KenoTicketWin(1, [22, 26], 2, 10_000, 165_000)]),
        });

    /// <summary>CFG:34-37 (gameID "3995"), PopupHistory3995.ts:302 ("ktrng_" + GAME_ID), BGS:665, CFG:142-145.</summary>
    [Fact]
    public void The_names_of_the_game_are_the_clients()
    {
        Assert.Equal("3995", KenoWire.ServiceId);
        Assert.Equal("ktrng_3995", KenoWire.HistoryGameId);
        Assert.Equal("3995000001", KenoWire.TableId);
        Assert.Equal("presence-3995", KenoWire.RoomChannel);
        Assert.Equal("presence-3995000001", KenoWire.TableChannel);
        Assert.Equal("bet-number-request", KenoWire.BuyTickets);
        Assert.Equal("history/getStatisticHistoryFull", KenoWire.StatisticPath);
        Assert.Equal("jackpothistory/rng", KenoWire.JackpotHistoryPath);
        Assert.Equal("action/3995/getTopWinnersInfo", KenoWire.TopWinnersPath);
        Assert.Equal("action/3995/getTablePlayers", KenoWire.TablePlayersPath);
        Assert.Equal("action/3995/getSaveNumbers", KenoWire.SavedNumbersPath);
    }

    /// <summary>
    /// <c>gr</c> "gate|1:N" (BTGameWriter.ts:140-150), <c>er</c> "numbers|hits:multiple;…" (GW:1070-1090), <c>mxa</c> gates 1..21 (GW:809-820),
    /// <c>rob</c> and <c>ron</c> in thousands (GW:1064-1068).
    /// </summary>
    [Fact]
    public void The_rules_print_as_the_client_reads_them()
    {
        Assert.Equal(Gr, KenoFrames.GateRates(Facts.GateReturns));
        Assert.Equal(Er, KenoFrames.TicketRates(Facts.TicketRates));
        Assert.Equal(Mxa, KenoFrames.GateLimits(Facts.GateLimits, Facts.TicketLimit));
        Assert.Equal("1,5,10,50,100,500,1000,5000,10000,50000", KenoFrames.ThousandsList(Facts.Chips));
        Assert.Equal("10,50,100,500,1000", KenoFrames.ThousandsList(Facts.TicketSteps));

        Assert.Throws<ArgumentException>(() => KenoFrames.GateRates([195, 195]));
        Assert.Throws<ArgumentException>(() => KenoFrames.TicketRates(Facts.TicketRates.Take(17).ToList()));
        Assert.Throws<ArgumentException>(() => KenoFrames.GateLimits([1, 2, 3], 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => KenoFrames.GateLimits(Facts.GateLimits, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => KenoFrames.ThousandsList([1_500]));
    }

    /// <summary>
    /// <c>hc</c> "hot|cold" (GW:1015-1025), <c>rh</c> codes newest first (GW:186-188), <c>lhr</c> rising "balls:total:code" and <c>lrb</c> the
    /// same balls as they fell (GW:157-167, 523-541), <c>hn</c> "tier:tickets:band;band;band|…" (GW:1027-1051), <c>bn</c> "index|numbers|hundreds"
    /// (GW:882-898). Balls in plain decimals: the client compares them as strings.
    /// </summary>
    [Fact]
    public void The_past_and_the_tickets_print_as_the_client_reads_them()
    {
        Assert.Equal("7,12,30,33,40|1,9,18,25,36", KenoFrames.HotAndCold(Facts.Hot, Facts.Cold));
        Assert.Equal("3,1,2,2,1", KenoFrames.Road(Facts.Road));
        Assert.Equal("1,2,4,5,6,8,9,10,11,12:68:2", KenoFrames.LastResult(Previous));
        Assert.Equal("12,1,9,4,2,11,6,10,5,8", KenoFrames.LastBalls(Previous));
        Assert.Equal("6:3:1,2;3,4;5,6|8:1:1,2,3;4,5,6;7,8", KenoFrames.TicketBoard(Board));
        Assert.Equal("1|3,7|100;2|1,2,3,4,5,6|200", KenoFrames.Tickets([new KenoTicket(2, [1, 2, 3, 4, 5, 6], 20_000), new KenoTicket(1, [3, 7], 10_000)]));

        Assert.Throws<ArgumentException>(() => KenoFrames.Road([1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2, 3, 1]));
        Assert.Throws<ArgumentException>(() => KenoFrames.Road([4]));
        Assert.Throws<ArgumentException>(() => KenoFrames.LastResult(Previous with { Balls = [1, 2, 3] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => KenoFrames.Tickets([new KenoTicket(1, [3, 7], 10_050)]));
    }

    /// <summary>The table of a join (GW:179-405): the short names GameState3995.ts renames, its rules, its chips and steps, its past, the "soi số" boxes.</summary>
    [Fact]
    public void A_joined_table_carries_its_rules_its_chips_and_steps_and_its_past()
    {
        var table = KenoFrames.Table(State(phase: 1, starts: 1_000, end: 36_000), Facts, Board);

        Assert.Equal(
            """{"tId":"3995000001","v":7,"gn":"#121","cp":3,"ps":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:","cs":"1:1000:36000","tbd":"1:60,2:310","st":"t","rob":"1,5,10,50,100,500,1000,5000,10000,50000","ron":"10,50,100,500,1000","""
            + $$"""
            "mxa":"{{Mxa}}","gr":"{{Gr}}","er":"{{Er}}","hc":"7,12,30,33,40|1,9,18,25,36","rh":"3,1,2,2,1","lhr":"1,2,4,5,6,8,9,10,11,12:68:2","lrb":"12,1,9,4,2,11,6,10,5,8","hn":"6:3:1,2;3,4;5,6|8:1:1,2,3;4,5,6;7,8"}
            """,
            table.ToJsonString());
    }

    /// <summary>GW:457-552: <c>tsu</c> of phase 0 — the rules (applied when they change), the hot and cold balls (once a round), the road, the last result.</summary>
    [Fact]
    public void A_new_round_is_told_in_phase_0_with_its_rules_and_its_past()
    {
        var tsu = KenoFrames.NewRound(State(phase: 0, starts: 0, end: 5_000) with { GateTotals = new Dictionary<int, long>() }, Facts, []);

        Assert.Equal(
            $$"""
            {"tId":"3995000001","v":7,"gn":"#121","cp":3,"ps":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:","cs":"0:0:5000","tbd":"","st":"t","mxa":"{{Mxa}}","gr":"{{Gr}}","er":"{{Er}}","hc":"7,12,30,33,40|1,9,18,25,36","rh":"3,1,2,2,1","lhr":"1,2,4,5,6,8,9,10,11,12:68:2","lrb":"12,1,9,4,2,11,6,10,5,8"}
            """,
            tsu.ToJsonString());
        Assert.Throws<ArgumentException>(() => KenoFrames.NewRound(State(phase: 1, starts: 0, end: 5_000), Facts, []));
    }

    /// <summary>BW:23-60: <c>tbr</c> — the side gates' totals, the new bets ("a" for whoever has no seat), the seats' money, and <c>hn</c> once tickets fill the boxes.</summary>
    [Fact]
    public void The_table_while_it_takes_bets_tells_the_new_bets_and_the_ticket_boxes()
    {
        var newBets = new KenoNewBets([new KenoPlayerBets(77, new Dictionary<int, long> { [2] = 5_000 })], new Dictionary<int, long> { [3] = 1_000 });

        var tbr = KenoFrames.TableBetting(KenoWire.TableId, 8, 121, new Dictionary<int, long> { [1] = 6_000, [2] = 31_000 }, newBets, [An, Binh], Board);

        Assert.Equal(
            """{"lbd":[{"77":"2:50"},{"a":"3:10"}],"tId":"3995000001","v":8,"gn":"#121","tbd":"1:60,2:310","psm":"504:99800,77:581009.5","hn":"6:3:1,2;3,4;5,6|8:1:1,2,3;4,5,6;7,8"}""",
            tbr.ToJsonString());
        Assert.False(KenoFrames.TableBetting(KenoWire.TableId, 8, 121, new Dictionary<int, long>(), KenoNewBets.None, [An]).ContainsKey("hn"));
    }

    /// <summary>
    /// GW:233-260; GS:202-237: the player's row — <c>pbd</c> its side stakes, <c>bn</c> its tickets, <c>ttb</c> everything it staked (the
    /// table's "total bet", GD:566-568), <c>idx</c> "cur:last". A <c>cbr</c> answers ONE command, its id whole (GS:223-224).
    /// </summary>
    [Fact]
    public void The_players_row_carries_its_side_stakes_its_tickets_and_a_cbr_answers_one_command()
    {
        var row = KenoFrames.Player(Me());
        var cbr = KenoFrames.BetResult(Me(), "c-77");

        Assert.Equal(
            """{"v":4,"gn":"#121","tId":"3995000001","pi":"504:an:avatar_03:99800:0:","st":"p","mn":9980000,"pbd":"1:20,11:10","ttb":33000,"idx":"2:2","bn":"1|3,7|100;2|1,2,3,4,5,6|200"}""",
            row.ToJsonString());
        Assert.Equal("c-77", cbr["cId"]!.GetValue<string>());
        Assert.Throws<ArgumentException>(() => KenoFrames.BetResult(Me(), "c-77;c-78"));
        Assert.Equal(
            """{"v":4,"gn":"#121","tId":"3995000001","pi":"504:an:avatar_03:99800:0:","st":"p","mn":9980000}""",
            KenoFrames.Player(Me() with { Stakes = new Dictionary<int, long>(), Tickets = [], Index = 0, LastIndex = 0 }).ToJsonString());
    }

    /// <summary>
    /// GW:670-696, 1106-1207: <c>pse</c> — the balls in the order they fall with their total and code, the winning gates, every ticket of the
    /// recipient with its numbers that fell and its THRESHOLD (a blank ticket too), the paying tickets, the sure-win marks (each with its "|"),
    /// and the tray's balls (the order of <c>lhr</c>).
    /// </summary>
    [Fact]
    public void The_result_tells_the_balls_as_they_fall_and_every_ticket_with_its_threshold()
    {
        var pse = KenoFrames.ShowResult(9, 121, 39_000, 61_000, Reveal, AnWins);

        Assert.Equal(
            $$"""
            {"cs":"3:39000:61000","v":9,"gn":"#121","br":"{{Balls}}:205:3","gwr":"3,5,9,11,14","bnw":"1|3,7|2;2|3|4","nwr":"1","sw":"19|9,30|3;5;11;14","lbr":"1,2,4,5,6,8,9,10,11,12"}
            """,
            pse.ToJsonString());

        // A player without tickets gets neither bnw nor nwr; the first round of all has no tray to empty.
        var bare = KenoFrames.ShowResult(9, 121, 39_000, 61_000, Reveal with { PreviousBalls = [] }, null);
        Assert.Equal($$"""{"cs":"3:39000:61000","v":9,"gn":"#121","br":"{{Balls}}:205:3","gwr":"3,5,9,11,14","sw":"19|9,30|3;5;11;14"}""", bare.ToJsonString());
        Assert.Throws<ArgumentException>(() => KenoFrames.ShowResult(9, 121, 39_000, 61_000, Reveal with { Balls = [1, 2, 3, 4, 5, 6, 7, 8, 9, 9] }, null));
    }

    /// <summary>
    /// GW:697-807; FS:97-123: <c>pfe</c> — the result again, <c>brs</c> the recipient's winning gates (net), <c>nrs</c> its paying tickets (net),
    /// <c>pwr</c> each seat's gross then "a" then its own, <c>tbr</c> each winning gate's net over the table, <c>prd</c> the gates' gross per seat
    /// then "a" then its own (no ticket: they have no chips), <c>wam</c> everything it got back, <c>tam</c> 0. Worked out by hand: An gets
    /// 1,950 + 165,000 = 166,950 back; Binh 21,000 on Hổ (net 11,000); the player with no seat 78,000 on 205 (net 77,000) and 165,000 on a
    /// ticket.
    /// </summary>
    [Fact]
    public void The_finish_tells_each_gate_and_ticket_net_and_each_seat_gross()
    {
        var pfe = KenoFrames.Finish(10, 121, KenoWire.TableId, 61_000, 69_000, Reveal, Wins, 504);

        Assert.Equal(
            $$"""
            {"cs":"4:61000:69000","v":10,"gn":"#121","tId":"3995000001","br":"{{Balls}}:205:3","gwr":"3,5,9,11,14","bnw":"1|3,7|2;2|3|4","nwr":"1","sw":"19|9,30|3;5;11;14","lbr":"1,2,4,5,6,8,9,10,11,12","brs":"11:9.5:w","nrs":"1:1550","pwr":"77:210,a:2430,504:1669.5","tbr":"3:770,5:110,11:9.5","prd":"77:5|210,a:3|780,504:11|19.5","wam":166950,"tam":0}
            """,
            pfe.ToJsonString());

        // Binh's own: its gross alone after the others', nothing on a ticket.
        var binh = KenoFrames.Finish(10, 121, KenoWire.TableId, 61_000, 69_000, Reveal, Wins, 77);
        Assert.Equal("504:1669.5,a:2430,77:210", binh["pwr"]!.GetValue<string>());
        Assert.Equal("504:11|19.5,a:3|780,77:5|210", binh["prd"]!.GetValue<string>());
        Assert.False(binh.ContainsKey("nrs"));
        Assert.Equal(21_000, binh["wam"]!.GetValue<long>());
    }

    /// <summary>
    /// A row with <c>br</c> shows the result whatever the phase (GW:261-281, 391-402): a join or catch-up in phase 3 or 4 carries it, one in
    /// phase 0 to 2 never does (mutation ⑨: a builder that lets the balls out with a table still taking bets).
    /// </summary>
    [Fact]
    public void A_join_in_phase_3_or_4_carries_the_result_and_one_before_never_does()
    {
        var showing = KenoFrames.PlayerInShowResult(Me(), 39_000, 61_000, Reveal, AnWins);
        var finishing = KenoFrames.PlayerInFinish(Me(), 61_000, 69_000, Reveal, Wins);

        Assert.Equal("3:39000:61000", showing["cs"]!.GetValue<string>());
        Assert.Equal("4:61000:69000", finishing["cs"]!.GetValue<string>());
        Assert.Equal(166_950, finishing["wam"]!.GetValue<long>());
        KenoFrames.JoinResult("504", Me(), showing, KenoFrames.Table(State(phase: 3, starts: 39_000, end: 61_000), Facts, []), "j");
        KenoFrames.MultiState("504", KenoWire.TableId, finishing, KenoFrames.Table(State(phase: 4, starts: 61_000, end: 69_000), Facts, []), "g");

        Assert.Throws<ArgumentException>(() => KenoFrames.JoinResult("504", Me(), showing, KenoFrames.Table(State(phase: 2, starts: 36_000, end: 39_000), Facts, []), "j"));
        Assert.Throws<ArgumentException>(() => KenoFrames.MultiState("504", KenoWire.TableId, KenoFrames.Player(Me()), KenoFrames.Table(State(phase: 3, starts: 39_000, end: 61_000), Facts, []), "g"));
    }

    /// <summary>
    /// 🔴 The balls never leave before phase 3 (docs/THIET-KE-KENO.md §4.8): no frame of phases 0 to 2 holds a result's key or the round's balls,
    /// and the result goes out only through the builders that take a <see cref="KenoReveal"/> or the wins — no table, player or bet record can hold one.
    /// </summary>
    [Fact]
    public void No_frame_before_phase_3_can_carry_the_result()
    {
        string[] result = ["br", "gwr", "bnw", "nwr", "sw", "lbr", "brs", "nrs", "pwr", "prd", "wam", "tam", "jpd", "jpw", "jpn", "jpp"];
        var me = Me();
        JsonObject[] early =
        [
            KenoFrames.Table(State(phase: 0, starts: 0, end: 5_000), Facts, Board),
            KenoFrames.Table(State(phase: 2, starts: 36_000, end: 39_000), Facts, Board),
            KenoFrames.NewRound(State(phase: 0, starts: 0, end: 5_000), Facts, Board),
            KenoFrames.TableUpdate(State(phase: 1, starts: 5_000, end: 36_000)),
            KenoFrames.TableUpdate(State(phase: 2, starts: 36_000, end: 39_000)),
            KenoFrames.TableBetting(KenoWire.TableId, 8, 121, new Dictionary<int, long> { [1] = 6_000 }, KenoNewBets.None, [An], Board),
            KenoFrames.PlayerList(9, [An, Binh], 3),
            KenoFrames.Player(me),
            KenoFrames.BetResult(me, "c-1"),
            KenoFrames.JoinResult("504", me, KenoFrames.Player(me), KenoFrames.Table(State(phase: 2, starts: 36_000, end: 39_000), Facts, Board), "j"),
            KenoFrames.MultiState("504", KenoWire.TableId, KenoFrames.Player(me), KenoFrames.Table(State(phase: 1, starts: 5_000, end: 36_000), Facts, Board), "g"),
        ];

        foreach (var frame in early)
        {
            var keys = FrameAssert.Keys(frame).Select(key => key[(key.LastIndexOf('.') + 1)..]).ToList();
            Assert.Contains("v", keys);
            Assert.Empty(keys.Intersect(result));
            Assert.DoesNotContain(Balls, frame.ToJsonString(), StringComparison.Ordinal);
        }

        string[] mayTakeTheResult =
        [
            nameof(KenoFrames.BallResult), nameof(KenoFrames.WinningGates), nameof(KenoFrames.SureWins), nameof(KenoFrames.PreviousBalls),
            nameof(KenoFrames.TicketHits), nameof(KenoFrames.WinningTickets), nameof(KenoFrames.BoxResults), nameof(KenoFrames.TicketResults),
            nameof(KenoFrames.TableNet), nameof(KenoFrames.Payouts), nameof(KenoFrames.PlayerWins), nameof(KenoFrames.ShowResult),
            nameof(KenoFrames.Finish), nameof(KenoFrames.PlayerInShowResult), nameof(KenoFrames.PlayerInFinish),
            nameof(KenoFrames.JackpotTickets), nameof(KenoFrames.JackpotWon), nameof(KenoFrames.JackpotNumbers), nameof(KenoFrames.JackpotWinners),
        ];
        var takers = typeof(KenoFrames).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.GetParameters().Any(parameter => HoldsAResult(parameter.ParameterType)))
            .Select(method => method.Name)
            .Distinct()
            .Order()
            .ToList();
        Assert.Equal(mayTakeTheResult.Order(), takers);
        foreach (var record in new[]
                 {
                     typeof(KenoTableState), typeof(KenoTableFacts), typeof(KenoPlayerState), typeof(KenoSeat), typeof(KenoNewBets), typeof(KenoPlayerBets),
                     typeof(KenoTicket), typeof(KenoTicketBoardLine), typeof(KenoPastRound), typeof(KenoTicketRate),
                 })
        {
            Assert.DoesNotContain(record.GetProperties(), property => HoldsAResult(property.PropertyType));
        }

        static bool HoldsAResult(Type type) =>
            type == typeof(KenoReveal) || type == typeof(KenoRoundWins) || type == typeof(KenoPlayerWins) || type == typeof(KenoGateWin)
            || type == typeof(KenoTicketWin) || type == typeof(KenoSureWin) || type == typeof(KenoJackpotPop) || type == typeof(KenoJackpotShown)
            || type == typeof(KenoJackpotWinner)
            || type.GetGenericArguments().Any(HoldsAResult) || (type.IsArray && HoldsAResult(type.GetElementType()!));
    }

    /// <summary>
    /// The jackpots (docs/HOP-DONG-KENO.md §9): <c>ja</c> on the table's frames, whole coins, "6:…,8:…" (GW:1092-1104); <c>jpd</c> with the result, each
    /// of the recipient's tickets that won one with its tier (GW:1178-1191); on <c>pfe</c> the recipient's share and its ticket's numbers — both or
    /// neither: the jackpot's screen needs the two (GW:697-707) —, the notice of every name best first, "tier|name:hundredths:avatar;…" (GW:1120-1144),
    /// and the meters after the round. Worked out by hand: An's ticket 3 of six numbers, all drawn, won a fifth of 65,730,009.
    /// </summary>
    [Fact]
    public void The_jackpots_are_told_as_the_client_reads_them()
    {
        var before = new KenoJackpotMeters(52_584_000, 500_000_000);
        Assert.Equal("6:52584000,8:500000000", KenoFrames.TableUpdate(State(phase: 1, starts: 5_000, end: 36_000) with { Jackpots = before })["ja"]!.GetValue<string>());
        Assert.False(KenoFrames.TableUpdate(State(phase: 1, starts: 5_000, end: 36_000)).ContainsKey("ja"));
        Assert.Equal("6:52584000,8:500000000", KenoFrames.Table(State(phase: 1, starts: 5_000, end: 36_000) with { Jackpots = before }, Facts, Board)["ja"]!.GetValue<string>());

        var anWon = AnWins with { Tickets = [.. AnWins.Tickets, new KenoTicketWin(3, [3, 7, 11, 15, 19, 22], 4, 30_000, 0, Jackpot: 6)] };
        var wins = Wins with { Players = new Dictionary<long, KenoPlayerWins>(Wins.Players) { [504] = anWon } };
        Assert.Equal("3:6", KenoFrames.ShowResult(9, 121, 39_000, 61_000, Reveal, anWon)["jpd"]!.GetValue<string>());
        Assert.False(KenoFrames.ShowResult(9, 121, 39_000, 61_000, Reveal, AnWins).ContainsKey("jpd"));

        var an = new KenoJackpotWinner(504, "an", "avatar_03", 13_146_002, [3, 7, 11, 15, 19, 22]);
        var name = new KenoJackpotWinner(9001, "Thu: Trang", "avatar_12", 52_584_007, [3, 7, 11, 15, 19, 22]);
        var jackpot = new KenoJackpotShown(
            new KenoJackpotMeters(50_000_000, 500_000_600),
            new KenoJackpotPop(6, [name, an], new Dictionary<long, KenoJackpotWinner> { [504] = an }));
        var pfe = KenoFrames.Finish(10, 121, KenoWire.TableId, 61_000, 69_000, Reveal, wins, 504, jackpot);

        Assert.Equal("3:6", pfe["jpd"]!.GetValue<string>());
        // 131460.02 × 100 is 13146001.999999998: written so that it comes back 13,146,002.
        var jpw = pfe["jpw"]!.GetValue<string>();
        Assert.StartsWith("6:131460.02", jpw, StringComparison.Ordinal);
        Assert.Equal(13_146_002, ClientCoins(jpw.Split(':')[1]));
        Assert.Equal("3,7,11,15,19,22", pfe["jpn"]!.GetValue<string>());
        // The name's ":" would split it; 525840.07 × 100 is 52584006.99999999 in a double: one more digit, far below a coin, brings it back.
        var jpp = pfe["jpp"]!.GetValue<string>();
        Assert.StartsWith("6|Thu  Trang:525840.07", jpp, StringComparison.Ordinal);
        var amounts = jpp.Split('|')[1].Split(';').Select(entry => entry.Split(':')).ToList();
        Assert.Equal([("Thu  Trang", 52_584_007L, "avatar_12"), ("an", 13_146_002L, "avatar_03")], amounts.Select(entry => (entry[0], ClientCoins(entry[1]), entry[2])));
        Assert.Equal("6:50000000,8:500000600", pfe["ja"]!.GetValue<string>());
        // Its own line: wam without the jackpot (the client adds jpw to it, GW:796-803).
        Assert.Equal(166_950, pfe["wam"]!.GetValue<long>());

        // Binh shares nothing: the notice and the meters, no jpw, no jpn.
        var binh = KenoFrames.Finish(10, 121, KenoWire.TableId, 61_000, 69_000, Reveal, wins, 77, jackpot);
        Assert.False(binh.ContainsKey("jpw") || binh.ContainsKey("jpn") || binh.ContainsKey("jpd"));
        Assert.Equal(jpp, binh["jpp"]!.GetValue<string>());

        // A join in phase 4: its share in its own line and the meters; the screen and the notice are pfe's alone.
        var row = KenoFrames.PlayerInFinish(Me(), 61_000, 69_000, Reveal, wins, jackpot);
        Assert.Equal((jpw, "6:50000000,8:500000600", "3:6"), (row["jpw"]!.GetValue<string>(), row["ja"]!.GetValue<string>(), row["jpd"]!.GetValue<string>()));
        Assert.False(row.ContainsKey("jpp") || row.ContainsKey("jpn"));

        // Off: none of it.
        var off = KenoFrames.Finish(10, 121, KenoWire.TableId, 61_000, 69_000, Reveal, Wins, 504);
        Assert.Empty(FrameAssert.Keys(off).Intersect(["ja", "jpw", "jpn", "jpp"]));
    }

    /// <summary>
    /// A jackpot's share is any whole number of coins: written in hundredths, the client's 100 × Number(…) floored (BTCommons.ts convertNumberToK) must
    /// give it back exactly — plain two decimals do not (52,584,007 comes back 52,584,006).
    /// </summary>
    [Fact]
    public void A_shares_hundredths_come_back_to_the_exact_coin()
    {
        Assert.Equal(52_584_006, ClientCoins(KenoFrames.Hundredths(52_584_007)));
        var random = new Random(415);
        var checkedShares = 0;
        foreach (var coins in Enumerable.Range(0, 200_000).Select(_ => random.NextInt64(1, 9_000_000_000_000)).Concat([1L, 99L, 100L, 52_584_007L, 9_007_199_254_740_991L]))
        {
            Assert.Equal(coins, ClientCoins(KenoFrames.ExactHundredths(coins)));
            checkedShares++;
        }

        Assert.Equal(200_005, checkedShares);
        Assert.Equal("19.5", KenoFrames.ExactHundredths(1_950));
        Assert.Equal("1000", KenoFrames.ExactHundredths(100_000));
    }

    /// <summary>
    /// PopupHistoryJP3995.ts:233-282: {total, data[]} off the answer itself; a row's time (epoch ms), gn, jpAmt and winAmt (whole coins), jpType MAJOR for
    /// JP6 and GRAND for JP8, the round's ten balls, each winner with its ticket's numbers (required) and isCU for the caller. A fifth row throws there.
    /// </summary>
    [Fact]
    public void The_jackpot_history_is_written_as_the_popup_reads_it()
    {
        var body = KenoRestBodies.JackpotHistory(
            5,
            [
                new KenoJackpotHistoryRow(1_762_400_000_000, 121, 65_730_009, 6, [38, 3, 26, 7, 11, 34, 15, 19, 22, 30],
                    [new KenoJackpotHistoryWinner(9001, "Thu Trang", 52_584_007, [3, 7, 11, 15, 19, 22]), new KenoJackpotHistoryWinner(504, "an", 13_146_002, [3, 7, 11, 15, 19, 22])]),
                new KenoJackpotHistoryRow(1_762_300_000_000, 98, 500_000_600, 8, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10],
                    [new KenoJackpotHistoryWinner(9002, "Hoang Nam", 500_000_600, [1, 2, 3, 4, 5, 6, 7, 8])]),
            ],
            504);

        Assert.Equal(
            """
            {"total":5,"data":[{"time":1762400000000,"gn":"#121","jpAmt":65730009,"jpType":"MAJOR","extDt":{"result":"38,3,26,7,11,34,15,19,22,30"},"pl":[{"dn":"Thu Trang","winAmt":52584007,"isCU":false,"extDt":{"betNumbers":["3,7,11,15,19,22"]}},{"dn":"an","winAmt":13146002,"isCU":true,"extDt":{"betNumbers":["3,7,11,15,19,22"]}}]},{"time":1762300000000,"gn":"#98","jpAmt":500000600,"jpType":"GRAND","extDt":{"result":"1,2,3,4,5,6,7,8,9,10"},"pl":[{"dn":"Hoang Nam","winAmt":500000600,"isCU":false,"extDt":{"betNumbers":["1,2,3,4,5,6,7,8"]}}]}]}
            """,
            body.ToJsonString());
        Assert.Throws<ArgumentException>(() => KenoRestBodies.JackpotHistory(5, [.. Enumerable.Repeat(new KenoJackpotHistoryRow(1, 1, 1, 6, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10], []), 5)], 504));
        Assert.Throws<ArgumentException>(() => KenoRestBodies.JackpotHistory(1, [new KenoJackpotHistoryRow(1, 1, 1, 6, [1, 2, 3], [])], 504));
        Assert.Equal("""{"total":0,"data":[]}""", KenoRestBodies.NoJackpotHistory().ToJsonString());
    }

    // What the client makes of a hundredths figure: 100 × Number(text), floored.
    private static long ClientCoins(string hundredths) => (long)Math.Floor(100 * double.Parse(hundredths, CultureInfo.InvariantCulture));

    /// <summary>
    /// The client turns every hundredths figure back into coins with a plain <c>100 * Number(…)</c> (BW:51; GW:727, 783, 1152): exact for every
    /// amount a stake of whole thousands can come to at the owner's rates — every rate ends in 0 or 5 hundredths, so every figure ends in .0 or .5.
    /// </summary>
    [Fact]
    public void Money_in_hundredths_comes_back_to_the_exact_coin()
    {
        var rates = Gates.All.Select(Paytable.ReturnHundredths).Concat(TicketPaytable.Tiers.Select(tier => tier.ReturnHundredths)).Distinct().ToList();
        var checkedAmounts = 0;
        foreach (var thousands in Enumerable.Range(1, 2_000).Select(i => (long)i).Concat([10_000L, 500_000L, 1_000_000L]))
        {
            var stake = thousands * 1_000;
            foreach (var rate in rates)
            {
                var returned = RoundRules.Times(stake, rate);
                foreach (var coins in new[] { stake, returned, returned - stake })
                {
                    var text = KenoFrames.Hundredths(coins);
                    Assert.Equal(coins, 100 * double.Parse(text, CultureInfo.InvariantCulture));
                    checkedAmounts++;
                }
            }
        }

        Assert.Equal(27, rates.Count);
        Assert.Equal(2_003 * 27 * 3, checkedAmounts);
        Assert.Equal("19.5", KenoFrames.Hundredths(1_950));
        Assert.Equal("100", KenoFrames.WholeHundreds(10_000));
    }

    private static KenoTableState State(int phase, long starts, long end) => new(
        KenoWire.TableId,
        7,
        121,
        3,
        [An, Binh],
        phase,
        starts,
        end,
        new Dictionary<int, long> { [1] = 6_000, [2] = 31_000 });

    private static KenoPlayerState Me() => new(
        4,
        121,
        KenoWire.TableId,
        An,
        new Dictionary<int, long> { [1] = 2_000, [11] = 1_000 },
        2,
        2,
        [new KenoTicket(1, [3, 7], 10_000), new KenoTicket(2, [1, 2, 3, 4, 5, 6], 20_000)]);
}
