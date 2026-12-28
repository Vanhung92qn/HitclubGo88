using System.Text.Json.Nodes;
using Platform.Protocol.Cc30;
using Platform.Protocol.RongHo.Ktek;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ 3919's frames (<see cref="RongHoKtekFrames"/>), each field as its own bundle reads it
/// (docs/cong/go88/HOP-DONG-RONG-HO-3919.md §4–5). Cited from Client/hitclub/assets/:
/// GW = subgames/ktek_rng_3919/scripts/T368/GameWriter3919.js, BGS = scripts/T373/BTGameState3919.js,
/// BGT = scripts/T373/BTGameStateTable3919.js, GST = scripts/T366/gameState3919.js, GD = scripts/T367/GameDefine3919.js,
/// SB = scripts/T394/BTSettingButton3919.js, DIR = subgames/ktek_rng_3919/scripts/T379/BTDirector3919.js.
/// </summary>
public sealed class RongHoKtekFramesTests
{
    private static readonly Cc30TableSeat Me = new(994_158, "Người chơi", "Avatar7", 1_250_000);

    private static readonly Cc30TableSeat Other = new(778_001, "Khách", "Avatar12", 480_000);

    private static readonly RongHoKtekTableFacts Facts = new(
        GateLimits: [.. Enumerable.Repeat(100_000_000L, 19)],
        GateRates: ["2", "2", "16", "1.95", "1.95", "1.95", "1.95", "2.1", "2.1", "2.1", "2.1", "3.9", "3.9", "3.9", "3.9", "3.9", "3.9", "3.9", "3.9"],
        Chips: [1_000, 5_000, 10_000],
        ResultHistory: [1, 3, 2],
        ServerVersion: "1.0.0",
        LastReveal: null);

    private static RongHoKtekTableState ATable(int phase = RongHoKtekWire.PhaseBetting, string? md5 = "e1b2c3") => new(
        TableId: RongHoKtekWire.TableId,
        Version: 42,
        GameNumber: 1_333,
        PlayerCount: 37,
        Seats: [Me, Other],
        Phase: phase,
        PhaseStartsMilliseconds: 1_700_000_000_000,
        PhaseEndMilliseconds: 1_700_000_017_000,
        GateTotals: new Dictionary<int, long> { [1] = 250_000, [3] = 0, [12] = 40_000 },
        Md5: md5);

    private static RongHoKtekPlayerState APlayer(IReadOnlyDictionary<int, long>? stakes = null) => new(
        Version: 7,
        GameNumber: 1_333,
        TableId: RongHoKtekWire.TableId,
        Me: Me,
        Stakes: stakes ?? new Dictionary<int, long>(),
        Index: 3,
        LastIndex: 2);

    // ---- the row the client splices ----

    /// <summary>
    /// 🔴 <c>pi</c> has SEVEN fields, and the seventh-to-fifth are read only after this bundle's own table layer has cut
    /// field 4 out: BGT:1006-1008 takes index 6 as the wallet type, BGT:1014-1020 splices index 4 away, and BGS:2419-2422
    /// then takes index 4 of what is left as <c>uenv</c>. This walks the same three steps over the row we write.
    /// </summary>
    [Fact]
    public void The_players_own_row_says_the_game_has_no_lobby_after_the_client_cuts_field_four_out()
    {
        var row = RongHoKtekFrames.PlayerInfo(Me);
        var fields = row.Split(':');
        Assert.Equal(7, fields.Length);

        // BGT:1006-1008: the wallet type, before the splice. 0 is the main wallet (BGS:1952 reads it with ==).
        Assert.Equal("0", fields[6]);

        // BGT:1014-1020 _reFormatUserData: field 4 goes away.
        var spliced = fields.Where((_, index) => index != 4).ToArray();
        Assert.Equal(6, spliced.Length);

        // BGS:2419-2422: uenv. DIR:763-765 turns uenv == 0 into isNoLobbyMode, and SB:49-50, 99-103 picks the table menu
        // from it — a row of four fields gives Number(undefined), the LOBBY menu, and no button to leave the game.
        Assert.Equal("0", spliced[4]);
        Assert.Equal(0, int.Parse(spliced[4], System.Globalization.CultureInfo.InvariantCulture));

        // GW:128-137 _parsePlayerByStr reads the first four of the spliced row.
        Assert.Equal("994158", spliced[0]);
        Assert.Equal("Người chơi", spliced[1]);
        Assert.Equal("Avatar7", spliced[2]);
        Assert.Equal("1250000", spliced[3]);
    }

    /// <summary>A seat is the four fields GW:128-137 reads, in that order — not Sicbo Dragon's name-first row.</summary>
    [Fact]
    public void A_seat_is_id_then_name_then_avatar_then_whole_coins()
    {
        Assert.Equal("994158:Người chơi:Avatar7:1250000,778001:Khách:Avatar12:480000", RongHoKtekFrames.Seats([Me, Other]));
    }

    /// <summary>A ':' or ',' in a name would shift every field after it: both are cleaned away.</summary>
    [Fact]
    public void A_name_can_never_shift_the_fields_after_it()
    {
        var seat = RongHoKtekFrames.Seats([Me with { DisplayName = "a:b,c" }]);
        Assert.Equal("994158:a b c:Avatar7:1250000", seat);
        Assert.Equal(4, seat.Split(':').Length);
    }

    // ---- whole coins ----

    /// <summary>
    /// 🔴 Nothing on this wire is in hundredths: GST:155-159 passes 1 to <c>_setForeignCurrency</c> where the BT layer
    /// defaults to 100 (BGS:467), so both multipliers are 1 (contract §3.3). 1,000 coins is "1000", never "10".
    /// </summary>
    [Fact]
    public void Every_amount_is_whole_coins()
    {
        Assert.Equal("1:1000,12:58100980", RongHoKtekFrames.GateAmounts(new Dictionary<int, long> { [1] = 1_000, [12] = 58_100_980 }));
        Assert.Contains("1250000", RongHoKtekFrames.Seats([Me]), StringComparison.Ordinal);

        var table = RongHoKtekFrames.TableUpdate(ATable());
        Assert.Equal("1:250000,12:40000", (string?)table["tbd"]);

        var player = RongHoKtekFrames.Player(APlayer(new Dictionary<int, long> { [1] = 2_000 }));
        Assert.Equal("1:2000", (string?)player["pbd"]);
        Assert.Equal(2_000, (long?)player["ttb"]);
        Assert.Equal(1_250_000, (long?)player["mn"]);
    }

    // ---- the table ----

    [Fact]
    public void The_round_number_is_a_hash_and_the_number()
    {
        // GW:112 getCurrentSession splits it back on "#", and BGT:1003 compares the whole string.
        Assert.Equal("#1333", RongHoKtekFrames.GameNumber(1_333));
        Assert.Equal("#1", RongHoKtekFrames.GameNumber(1));
    }

    /// <summary>BGS:2380-2387 splits <c>cs</c> into the phase, the start and the end.</summary>
    [Fact]
    public void The_clock_is_one_packed_field()
    {
        var table = RongHoKtekFrames.TableUpdate(ATable());
        var parts = ((string?)table["cs"])!.Split(':');
        Assert.Equal(["1", "1700000000000", "1700000017000"], parts);
    }

    /// <summary>A frame never writes <c>svt</c>: the client copies it off the envelope (BGS:506-525, BGT:355-358).</summary>
    [Fact]
    public void No_frame_writes_the_server_clock()
    {
        Assert.Null(RongHoKtekFrames.TableUpdate(ATable())["svt"]);
        Assert.Null(RongHoKtekFrames.Table(ATable(), Facts)["svt"]);
        Assert.Null(RongHoKtekFrames.Player(APlayer())["svt"]);
    }

    /// <summary>
    /// 🔴 <c>gr</c> is "gate|rate": GW:398-402 splits an entry on "|" and takes two fields. Baccarat's "gate:1:rate"
    /// would leave every rate undefined. And 🔴 <c>mxa</c> is "gate:cap" AND the client's only list of bettable gates
    /// (BGS:2388-2402 fills GATE_IDS from it), so all nineteen must be in it.
    /// </summary>
    [Fact]
    public void The_rates_are_piped_and_the_caps_name_every_gate()
    {
        var table = RongHoKtekFrames.Table(ATable(), Facts);

        var rates = ((string?)table["gr"])!.Split(',');
        Assert.Equal(19, rates.Length);
        Assert.Equal("1|2", rates[0]);
        Assert.Equal("3|16", rates[2]);
        Assert.Equal("19|3.9", rates[18]);
        Assert.All(rates, entry => Assert.Equal(2, entry.Split('|').Length));

        var caps = ((string?)table["mxa"])!.Split(',');
        Assert.Equal(19, caps.Length);
        Assert.Equal([.. Enumerable.Range(1, 19).Select(id => $"{id}:100000000")], caps);

        Assert.Equal("1000,5000,10000", (string?)table["rob"]);
        Assert.Equal("1.0.0", (string?)table["gv"]);
    }

    /// <summary>
    /// <c>rh</c> is newest first (GW:731-737 unshifts the new one onto the front) and <c>lhr</c> is the one just
    /// finished, which the client unshifts itself: a result in both would be drawn twice.
    /// </summary>
    [Fact]
    public void The_road_is_newest_first_and_the_result_just_finished_rides_apart()
    {
        var opening = RongHoKtekFrames.NewRound(ATable(RongHoKtekWire.PhaseStart), Facts, RongHoKtekWire.Tie);
        Assert.Equal("1,3,2", (string?)opening["rh"]);
        Assert.Equal("3", (string?)opening["lhr"]);

        // A join carries the road alone: the client is drawing the board for the first time.
        Assert.Null(RongHoKtekFrames.Table(ATable(), Facts)["lhr"]);
    }

    /// <summary>The round before's key, so its MD5 box can still be opened (GW:828-842 reads the three fields).</summary>
    [Fact]
    public void The_previous_rounds_key_rides_as_an_object()
    {
        var facts = Facts with { LastReveal = new RongHoKtekReveal("abcdef", "12-40", 5) };
        var last = RongHoKtekFrames.Table(ATable(), facts)["lMd5"]!.AsObject();
        Assert.Equal("abcdef", (string?)last["key"]);
        Assert.Equal("12-40", (string?)last["keyR"]);
        Assert.Equal(5, (int?)last["keyI"]);
    }

    // ---- taking bets ----

    /// <summary>
    /// <c>tbr</c>'s <c>lbd</c> is an array of one-key objects: a seated player's chips fly from its seat, everybody
    /// else's from the crowd under "a" (GW:1206-1213 — an id the client does not know becomes a null player).
    /// </summary>
    [Fact]
    public void New_bets_name_the_seated_and_sum_the_rest_under_a()
    {
        var frame = RongHoKtekFrames.TableBetting(
            RongHoKtekWire.TableId,
            43,
            1_333,
            new Dictionary<int, long> { [1] = 250_000 },
            new RongHoKtekNewBets([new RongHoKtekPlayerBets(Other.PlayerId, new Dictionary<int, long> { [2] = 20_000 })],
                new Dictionary<int, long> { [1] = 5_000, [3] = 1_000 }),
            [Me, Other]);

        var bets = frame["lbd"]!.AsArray();
        Assert.Equal(2, bets.Count);
        Assert.Equal("2:20000", (string?)bets[0]!["778001"]);
        Assert.Equal("1:5000,3:1000", (string?)bets[1]!["a"]);
        Assert.Equal("994158:1250000,778001:480000", (string?)frame["psm"]);
        Assert.Equal("#1333", (string?)frame["gn"]);
    }

    /// <summary><c>cbr</c>: the player's row with the command ids it answers, joined with ";" (BGT:400-424).</summary>
    [Fact]
    public void A_taken_bet_answers_its_command_ids()
    {
        var row = RongHoKtekFrames.BetResult(APlayer(new Dictionary<int, long> { [1] = 2_000 }), ["c1", "c2"]);
        Assert.Equal("c1;c2", (string?)row["cId"]);
        Assert.Equal("3:2", (string?)row["idx"]);
    }

    // ---- joining ----

    /// <summary>
    /// 🔴 Joining IS sitting down: the answer carries the player's row under its id and the table under the id named in
    /// <c>userInfo.tableId</c> (BGS:505-526). Either one missing sends the client into panic mode.
    /// </summary>
    [Fact]
    public void The_join_answer_carries_both_rows_where_the_client_looks_for_them()
    {
        var player = APlayer();
        var row = RongHoKtekFrames.Player(player);
        var table = RongHoKtekFrames.Table(ATable(), Facts);
        var answer = RongHoKtekFrames.JoinResult("994158", player, row, table, "cmd-1");

        var extend = answer["userInfo"]!.AsObject();
        Assert.Equal(RongHoKtekWire.TableId, (string?)extend["tableId"]);
        Assert.Equal("994158", (string?)extend["mdu"]!["eui"]);
        Assert.NotNull(answer["994158"]);
        Assert.NotNull(answer[RongHoKtekWire.TableId]);
        Assert.Equal("cmd-1", (string?)answer["cId"]);
        Assert.Equal(RongHoKtekWire.ServiceId, (string?)answer["serviceId"]);
    }

    /// <summary>The catch-up names the command id twice: the glt waits on one, the panic handler reads the other (BGT:556-620).</summary>
    [Fact]
    public void The_catch_up_names_its_command_id_twice()
    {
        var answer = RongHoKtekFrames.MultiState(
            "994158",
            RongHoKtekWire.TableId,
            RongHoKtekFrames.Player(APlayer()),
            RongHoKtekFrames.Table(ATable(), Facts),
            "cmd-9");
        Assert.Equal("cmd-9", (string?)answer["cId"]);
        Assert.Equal("cmd-9", (string?)answer["commandId"]);
    }

    /// <summary>
    /// 🔴 A join that lands in the result phase hands the client the table it builds its finish from: GW:1036-1040 runs
    /// <c>_makeScriptFinishTable</c> on the TABLE object whenever <c>cs</c> opens with phase 3, for every client, and that
    /// script reads <c>rg</c>/<c>gwrs</c>/<c>prd</c>/<c>pwrs</c> there with no check (GW:1472-1527). So the table of a join
    /// says everything the phase-3 <c>tsu</c> says AND everything a join says: the rules and the road as well.
    /// </summary>
    [Fact]
    public void The_table_of_a_join_in_the_result_phase_says_what_both_frames_say()
    {
        var state = ATable(RongHoKtekWire.PhaseResult);
        var reveal = new RongHoKtekReveal("k", "12-40", 5);
        var shown = RongHoKtekFrames.TableShown(state, Facts, AResult(), reveal);

        foreach (var source in new[] { RongHoKtekFrames.Table(state, Facts), RongHoKtekFrames.TableResult(state, AResult(), reveal) })
        {
            foreach (var (name, value) in source)
            {
                Assert.Equal(value?.ToJsonString(), shown[name]?.ToJsonString());
            }
        }

        // The two it is made of: the road of a join, the winning gates of a result.
        Assert.NotNull(shown["gr"]);
        Assert.NotNull(shown["rh"]);
        Assert.Equal("1,5,8", (string?)shown["gwr"]);
        Assert.Equal("k", (string?)shown["key"]);
    }

    /// <summary>
    /// 🔴 The chock: a join or a catch-up whose table says phase 3 and names no winning gate is refused here, because the
    /// client throws on it (<c>hideFrameBetLose(null)</c>, CompoBet3919.js:173-178) and then never enables its betting box
    /// again. The same for the other way round: a result told before phase 3 shows a round nobody has drawn.
    /// </summary>
    [Fact]
    public void A_join_whose_table_does_not_say_what_its_phase_says_is_refused()
    {
        var reveal = new RongHoKtekReveal("k", "12-40", 5);
        var showing = ATable(RongHoKtekWire.PhaseResult);
        // A frame is built anew for every call: JoinResult and MultiState adopt what they are handed (a JsonNode has one parent).
        JsonObject PlainTable() => RongHoKtekFrames.Table(showing, Facts);
        JsonObject ShownTable() => RongHoKtekFrames.TableShown(showing, Facts, AResult(), reveal);
        JsonObject BettingTable() => RongHoKtekFrames.Table(ATable(), Facts);
        JsonObject PlainRow() => RongHoKtekFrames.Player(APlayer());
        JsonObject ShownRow() => RongHoKtekFrames.Finish(
            APlayer(new Dictionary<int, long> { [1] = 50_000 }),
            RongHoKtekWire.PhaseResult,
            1_700_000_018_000,
            1_700_000_034_000,
            AResult(),
            reveal);

        Assert.Throws<ArgumentException>(() => RongHoKtekFrames.JoinResult("994158", APlayer(), PlainRow(), PlainTable(), "j"));
        Assert.Throws<ArgumentException>(() => RongHoKtekFrames.JoinResult("994158", APlayer(), ShownRow(), PlainTable(), "j"));
        Assert.Throws<ArgumentException>(() => RongHoKtekFrames.JoinResult("994158", APlayer(), PlainRow(), ShownTable(), "j"));
        Assert.Throws<ArgumentException>(() => RongHoKtekFrames.MultiState("994158", RongHoKtekWire.TableId, PlainRow(), PlainTable(), "g"));
        Assert.Throws<ArgumentException>(() => RongHoKtekFrames.MultiState("994158", RongHoKtekWire.TableId, ShownRow(), PlainTable(), "g"));

        // Before the cards are drawn, neither frame carries them.
        Assert.Throws<ArgumentException>(() => RongHoKtekFrames.JoinResult("994158", APlayer(), ShownRow(), BettingTable(), "j"));

        Assert.NotNull(RongHoKtekFrames.JoinResult("994158", APlayer(), ShownRow(), ShownTable(), "j"));
        Assert.NotNull(RongHoKtekFrames.MultiState("994158", RongHoKtekWire.TableId, ShownRow(), ShownTable(), "g"));
        Assert.NotNull(RongHoKtekFrames.JoinResult("994158", APlayer(), PlainRow(), BettingTable(), "j"));
    }

    /// <summary>Who left and who came (GW:1320-1363): leavers by id, newcomers as whole rows.</summary>
    [Fact]
    public void The_list_of_comings_and_goings_names_leavers_by_id_only()
    {
        var frame = RongHoKtekFrames.PlayerListEvent(44, [778_001], [Me], 36);
        var last = frame["le"]!.AsObject();
        Assert.Equal("778001", (string?)last["lps"]);
        Assert.Equal("994158:Người chơi:Avatar7:1250000", (string?)last["jps"]);
        Assert.Equal(36, (int?)last["cps"]);
    }

    // ---- the result ----

    private static RongHoKtekRoundWins AResult() => new(
        Result: new RongHoKtekResult(DragonCard: 12, DragonScore: 13, TigerCard: 40, TigerScore: 2, ResultType: RongHoKtekWire.Dragon),
        WinningGates: [1, 5, 8],
        GateNet: new Dictionary<int, long> { [1] = 100_000, [5] = 9_500, [8] = 11_000 },
        Seated: [Me.PlayerId, Other.PlayerId],
        Players: new Dictionary<long, RongHoKtekPlayerWins>
        {
            [Me.PlayerId] = new(Me.PlayerId, [new RongHoKtekGateWin(1, 50_000, 100_000), new RongHoKtekGateWin(2, 30_000, 0)]),
            [Other.PlayerId] = new(Other.PlayerId, [new RongHoKtekGateWin(5, 10_000, 19_500)]),
            [555_000] = new(555_000, [new RongHoKtekGateWin(8, 10_000, 21_000)]),
        })
    {
        Crowd = new Dictionary<int, long> { [1] = 60_000 },
    };

    /// <summary>GW:412-430 <c>_parseCardResult</c>: "dragon:score,tiger:score,type", the type 1 Dragon · 2 Tiger · 3 tie.</summary>
    [Fact]
    public void The_cards_ride_as_one_packed_field()
    {
        var table = RongHoKtekFrames.TableResult(ATable(RongHoKtekWire.PhaseResult), AResult(), new RongHoKtekReveal("k", "12-40", 5));
        Assert.Equal("12:13,40:2,1", (string?)table["rg"]);
        Assert.Equal("1,5,8", (string?)table["gwr"]);
        Assert.Equal("1:100000,5:9500,8:11000", (string?)table["tbr"]);
    }

    /// <summary>
    /// <c>prd</c> flies the chips: a seated winner from its seat, everybody else — the unseated and the virtual crowd —
    /// from the edge under "a" (GW:432-456, GW:1206-1213). The reader's own entry is left out: the client skips it
    /// anyway (GW:440-442) and renders its own from <c>pbr</c>.
    /// </summary>
    [Fact]
    public void The_chips_fly_from_the_seats_and_from_the_crowd()
    {
        var table = RongHoKtekFrames.TableResult(ATable(RongHoKtekWire.PhaseResult), AResult(), new RongHoKtekReveal("k", "12-40", 5));

        // Nobody is the reader here: every winner is named, and the unseated 555000 joins the crowd's 60,000 on gate 1.
        Assert.Equal("778001:5|19500,994158:1|100000,a:1|60000;8|21000", (string?)table["prd"]);

        // pwr names only the seated: GW:226-247 looks every id up and drops the ones the table does not draw.
        Assert.Equal("778001:19500:1,994158:100000:1", (string?)table["pwr"]);

        var own = RongHoKtekFrames.ShowResult(
            APlayer(new Dictionary<int, long> { [1] = 50_000, [2] = 30_000 }),
            RongHoKtekWire.PhaseResult,
            1_700_000_018_000,
            1_700_000_034_000,
            AResult(),
            RongHoKtekWire.Dragon,
            new RongHoKtekReveal("k", "12-40", 5));
        Assert.Equal("778001:5|19500,a:1|60000;8|21000", (string?)own["prd"]);
        Assert.Equal("778001:19500:1", (string?)own["pwr"]);
    }

    /// <summary>
    /// 🔴 A <c>pse</c> must carry <c>pwr</c>, even empty: GW:1437-1442 takes that field as the mark that the finish has
    /// been drawn, so a frame without it lets the next one draw the whole finish a second time.
    /// </summary>
    [Fact]
    public void The_private_result_always_carries_the_field_that_marks_the_finish_drawn()
    {
        var alone = AResult() with { Seated = [Me.PlayerId], Crowd = new Dictionary<int, long>() };
        var frame = RongHoKtekFrames.ShowResult(
            APlayer(new Dictionary<int, long> { [1] = 50_000 }),
            RongHoKtekWire.PhaseResult,
            1_700_000_018_000,
            1_700_000_034_000,
            alone,
            RongHoKtekWire.Dragon,
            new RongHoKtekReveal("k", "12-40", 5));
        Assert.NotNull(frame["pwr"]);
        Assert.Equal(RongHoKtekWire.Dragon, (int?)frame["sc"]);
    }

    /// <summary>
    /// The reader's own boxes (<c>pbr</c> "gate:coins:type") and its own money. GD:39-43: 1 won, 2 was refunded, and the
    /// client calls the round a tie for it when only <c>tam</c> is there (GW:209-224).
    /// </summary>
    [Fact]
    public void A_half_refunded_main_gate_is_told_as_a_refund_and_not_as_a_win()
    {
        var tie = new RongHoKtekRoundWins(
            Result: new RongHoKtekResult(12, 13, 25, 13, RongHoKtekWire.Tie),
            WinningGates: [3],
            GateNet: new Dictionary<int, long> { [3] = 150_000 },
            Seated: [Me.PlayerId],
            Players: new Dictionary<long, RongHoKtekPlayerWins>
            {
                // 50,000 on Dragon comes back as 25,000 (half), 10,000 on the tie pays 160,000.
                [Me.PlayerId] = new(Me.PlayerId, [new RongHoKtekGateWin(1, 50_000, 25_000), new RongHoKtekGateWin(3, 10_000, 160_000)]),
            });

        var frame = RongHoKtekFrames.Finish(
            APlayer(new Dictionary<int, long> { [1] = 50_000, [3] = 10_000 }),
            RongHoKtekWire.PhaseResult,
            1_700_000_018_000,
            1_700_000_034_000,
            tie,
            new RongHoKtekReveal("k", "12-25", 5));

        Assert.Equal($"1:25000:{RongHoKtekWire.Refund},3:160000:{RongHoKtekWire.Win}", (string?)frame["pbr"]);
        Assert.Equal(160_000, (long?)frame["wam"]);
        Assert.Equal(25_000, (long?)frame["tam"]);

        // 🔴 mn is the wallet AFTER the payout: GST:263-279 subtracts wam and tam from it to find where to count up from.
        Assert.Equal(Me.Money, (long?)frame["mn"]);
    }

    /// <summary>A loser is told nothing but zeroes: no box of its own, and both totals flat (GW:209-224).</summary>
    [Fact]
    public void A_loser_is_told_zero_and_no_boxes()
    {
        var frame = RongHoKtekFrames.Finish(
            APlayer(new Dictionary<int, long> { [2] = 30_000 }),
            RongHoKtekWire.PhaseResult,
            1_700_000_018_000,
            1_700_000_034_000,
            AResult() with
            {
                Players = new Dictionary<long, RongHoKtekPlayerWins>
                {
                    [Me.PlayerId] = new(Me.PlayerId, [new RongHoKtekGateWin(2, 30_000, 0)]),
                },
                Seated = [Me.PlayerId],
                Crowd = new Dictionary<int, long>(),
            },
            new RongHoKtekReveal("k", "12-40", 5));

        Assert.Null(frame["pbr"]);
        Assert.Equal(0, (long?)frame["wam"]);
        Assert.Equal(0, (long?)frame["tam"]);
    }

    /// <summary>The three fields that open the MD5 (GW:1605-1612); the index is a number, not a string.</summary>
    [Fact]
    public void The_key_opens_the_rounds_hash()
    {
        var frame = RongHoKtekFrames.TableResult(
            ATable(RongHoKtekWire.PhaseResult),
            AResult(),
            new RongHoKtekReveal("!#$%&()*+,-0123456789;<=>@ABCDEFGHIJK", "12-40", 5));
        Assert.Equal("!#$%&()*+,-0123456789;<=>@ABCDEFGHIJK", (string?)frame["key"]);
        Assert.Equal("12-40", (string?)frame["keyR"]);
        Assert.Equal(5, (int?)frame["keyI"]);
    }

    // ---- chat ----

    /// <summary>
    /// 🔴 The chat group carries the language: GST:145-148 turns the filter on, so BGS:1903-1918 sends and expects
    /// "&lt;tableId&gt;-vi". A line in the bare table group reaches nobody, and no error says so.
    /// </summary>
    [Fact]
    public void A_chat_line_names_the_group_with_its_language()
    {
        var line = RongHoKtekFrames.Chat(RongHoKtekWire.TableId, 994_158, "Người chơi", "Avatar7", "xin chào");
        Assert.Equal("3919-1-vi", (string?)line["groupId"]);
        Assert.Equal("994158:::xin chào", (string?)line["content"]);
        Assert.Equal("Người chơi", (string?)line["senderName"]);
        Assert.Equal("Avatar7", (string?)line["av"]);

        Assert.Equal("presence-3919-1-vi", RongHoKtekWire.ChatChannel(RongHoKtekWire.TableId));
        Assert.Equal("presence-3919-1", RongHoKtekWire.TableChannel(RongHoKtekWire.TableId));
        Assert.Equal("presence-3919-notify", RongHoKtekWire.NotifyChannel);
    }

    /// <summary>GW:1267-1286: the history is one array under its own key.</summary>
    [Fact]
    public void The_chat_history_is_one_list()
    {
        var one = RongHoKtekFrames.Chat(RongHoKtekWire.TableId, 1, "a", "Avatar1", "hi");
        var history = RongHoKtekFrames.ChatHistory([one]);
        Assert.Single(history["listMessageChat"]!.AsArray());
    }

    /// <summary>The names are the framework's: this bundle maps the four long ones back (BGT:131-139).</summary>
    [Fact]
    public void The_bundle_speaks_the_short_names()
    {
        Assert.Equal("ep", RongHoKtekWire.Error);
        Assert.Equal("mst", RongHoKtekWire.MultiState);
        Assert.Equal("lg", RongHoKtekWire.LeaveGameResult);
        Assert.Equal("pfe", RongHoKtekWire.Finish);
        Assert.Equal("pse", RongHoKtekWire.ShowResult);
        Assert.Equal("nlr", RongHoKtekWire.JoinResult);
        Assert.Equal("tsu", RongHoKtekWire.TableState);
        Assert.Equal("tbr", RongHoKtekWire.TableBetting);
        Assert.Equal("cbr", RongHoKtekWire.BetResult);
        Assert.Equal("psu", RongHoKtekWire.PlayerList);
        Assert.Equal("glt", RongHoKtekWire.LatestState);
    }

    /// <summary><c>ep</c> is an array whose last element carries the code and the command id (Cc30Frames).</summary>
    [Fact]
    public void An_error_names_the_bet_it_refuses()
    {
        var error = RongHoKtekFrames.Error(RongHoKtekWire.BettingActionFailed, "cmd-3");
        var body = error[^1]!.AsObject();
        Assert.Equal("0031", (string?)body["code"]);
        Assert.Equal("cmd-3", (string?)body["commandId"]);
    }
}
