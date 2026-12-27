using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Platform.Protocol.Baccarat;
using Platform.Protocol.Cc30;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Kim Tài's golden frames and REST bodies (docs/HOP-DONG-BACCARAT.md §5–8): every name as the client reads it,
/// character for character — cc30 speaks JSON alone. Client sources are cited from <c>Client/assets/</c>: GW, CFG, PW, BW =
/// cc30-bacc-kimtai-3971/_restored_scripts/r000/GameWriter3971.ts, Config3971.ts, PlayerWriter3971.ts, BetWriter3971.ts;
/// SR2, FS2 = …/r010/ShowResultState3971_v2.ts, FinishState3971_v2.ts; PA = …/r006/PopupAnalytic3971.ts; PH =
/// …/r009/PopupHistory3971.ts; BGS, BGT = cc-common/_restored_scripts/r023/BTGameState.ts, BTGameStateTable.ts.
/// </summary>
public sealed class BaccaratFramesTests
{
    private const string Key = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJK";
    private const string Md5 = "0123456789abcdef0123456789abcdef";
    private const string Rob = "1000,5000,10000,50000,100000,500000,1000000,2000000,5000000,10000000,50000000";

    /// <summary>The settlement's moment: the end of phase 3, which depends on the cards — never in a frame before phase 3.</summary>
    private const long Settles = 1_761_000_037_123;

    /// <summary>Player 5♥ K♦ = 5 against Banker 4♥ 4♣ = 8, a natural: the Banker wins, on a pair.</summary>
    private static readonly BaccaratReveal BankerOnAPair = new(
        new BaccaratHand([4, 25], 5, 5),
        new BaccaratHand([3, 29], 8, 8),
        [2, 5],
        "4,25-3,29",
        Key,
        5);

    /// <summary>Player 2♥ 2♠ 3♦ = 7 against Banker 10♣ 3♥ A♠ = 4: the Player wins, on a pair; six cards.</summary>
    private static readonly BaccaratReveal PlayerOnAPair = new(
        new BaccaratHand([1, 40, 15], 4, 7),
        new BaccaratHand([35, 2, 39], 3, 4),
        [1, 4],
        "1,40,15-35,2,39",
        Key,
        5);

    /// <summary>Player 6♥ K♠ = 6 against Banker 7♦ 9♣ = 6: a tie.</summary>
    private static readonly BaccaratReveal Tie = new(
        new BaccaratHand([5, 51], 6, 6),
        new BaccaratHand([19, 34], 6, 6),
        [3],
        "5,51-19,34",
        Key,
        36);

    private static readonly Cc30TableSeat An = new(504, "an", "avatar_03", 9_980_000);
    private static readonly Cc30TableSeat Binh = new(77, "binh", "avatar_07", 58_100_950);

    /// <summary>Newest first: a Banker natural on a Banker pair, a tie, a Banker win, a Player win on a Player pair.</summary>
    private static readonly BaccaratRoadResult[] Road =
    [
        new(2, PlayerPair: false, BankerPair: true, Natural: true, PlayerPoints: 5, BankerPoints: 8),
        new(3, false, false, false, 6, 6),
        new(2, false, false, false, 3, 7),
        new(1, true, false, false, 7, 4),
    ];

    private static readonly BaccaratTableFacts Facts = new(
        [1_000_000_000, 1_000_000_000, 120_000_000, 120_000_000, 120_000_000],
        [20_000, 19_500, 90_000, 120_000, 120_000],
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000, 50_000_000],
        Road);

    /// <summary>CFG:35-38 (gameID "3971"), PH:372 / PA:163 ("ktrng_" + GAME_ID), BGS:665 (presence- + serviceId), CFG:243-247.</summary>
    [Fact]
    public void The_names_of_the_game_are_the_clients()
    {
        Assert.Equal("3971", BaccaratWire.ServiceId);
        Assert.Equal("ktrng_3971", BaccaratWire.HistoryGameId);
        Assert.Equal("3971000001", BaccaratWire.TableId);
        Assert.Equal("presence-3971", BaccaratWire.RoomChannel);
        Assert.Equal("presence-3971000001", BaccaratWire.TableChannel);
        Assert.Equal(1, BaccaratWire.BackendVersion);
        Assert.Equal(7, BaccaratWire.SeatCount);
        Assert.Equal("history/getStatisticBaccarat", BaccaratWire.StatisticPath);
        Assert.Equal("action/3971/getTopWinnersInfo", BaccaratWire.TopWinnersPath);
        Assert.Equal("action/3971/getTablePlayers", BaccaratWire.TablePlayersPath);
    }

    /// <summary>
    /// GW:615-651: <c>cr</c> is split on "," (Player, then Banker), each on ":" (cards, two-card points, final points), the cards
    /// on ";" (two first, the third after). The final points are always there: GW:621 reads them as <c>t[2] || null</c>.
    /// </summary>
    [Fact]
    public void A_coup_is_told_cards_then_two_card_points_then_final_points_the_Player_first()
    {
        Assert.Equal("4;25:5:5,3;29:8:8", BaccaratFrames.CardResult(BankerOnAPair));
        Assert.Equal("1;40;15:4:7,35;2;39:3:4", BaccaratFrames.CardResult(PlayerOnAPair));
        Assert.Equal("5;51:6:6,19;34:6:6", BaccaratFrames.CardResult(Tie));

        // A hand of two cards counts its two cards; a card is 0 to 51; a hand is two or three cards.
        Assert.Throws<ArgumentException>(() => BaccaratFrames.CardResult(BankerOnAPair with { Player = new BaccaratHand([4, 25], 5, 7) }));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.CardResult(BankerOnAPair with { Player = new BaccaratHand([4, 52], 5, 5) }));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.CardResult(BankerOnAPair with { Player = new BaccaratHand([4], 4, 4) }));
    }

    /// <summary>
    /// GW:203, 625-634: <c>gwr</c> the winning gates; GW:209-211 and SR2:69, 150-173: <c>sr</c> the pair gates, lit as the first
    /// two cards open. The client tells the winner by the points (GW:647): winning gates that name another are refused.
    /// </summary>
    [Fact]
    public void The_winning_gates_name_the_winner_of_the_points_and_the_sure_wins_are_the_pairs()
    {
        Assert.Equal("2,5", BaccaratFrames.WinningGates(BankerOnAPair));
        Assert.Equal("5", BaccaratFrames.SureWins(BankerOnAPair));
        Assert.Equal("1,4", BaccaratFrames.WinningGates(PlayerOnAPair));
        Assert.Equal("4", BaccaratFrames.SureWins(PlayerOnAPair));
        Assert.Equal("3", BaccaratFrames.WinningGates(Tie));
        Assert.Equal(string.Empty, BaccaratFrames.SureWins(Tie));
        Assert.Equal("1,4,5", BaccaratFrames.WinningGates(PlayerOnAPair with { WinningGates = [5, 1, 4] }));

        Assert.Throws<ArgumentException>(() => BaccaratFrames.WinningGates(BankerOnAPair with { WinningGates = [1, 5] }));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.WinningGates(Tie with { WinningGates = [1, 2, 3] }));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.WinningGates(BankerOnAPair with { WinningGates = [2, 5, 5] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => BaccaratFrames.WinningGates(BankerOnAPair with { WinningGates = [2, 6] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => BaccaratFrames.WinningGates(BankerOnAPair with { KeyIndex = Key.Length }));
    }

    /// <summary>
    /// DynamicPayout3971.ts:57-63 prints "1 ăn " + the part after ":" of each "gate|1:N"; BTBetItem.ts:95-97 the "1:N" itself
    /// (BTGameWriter.ts:140-150). <c>mxa</c> "gate:limit" in whole coins (GW:602-613; BGS:1814-1823), all five gates.
    /// </summary>
    [Fact]
    public void The_rates_print_as_the_rules_read_them_and_the_limits_name_every_gate()
    {
        Assert.Equal("1|1:2,2|1:1.95,3|1:9,4|1:12,5|1:12", BaccaratFrames.GateRates(Facts.GateReturns));
        Assert.Equal("1:1000000000,2:1000000000,3:120000000,4:120000000,5:120000000", BaccaratFrames.GateLimits(Facts.GateLimits));
        Assert.Equal(
            ("2", "1.95", "9", "12", "10.5"),
            (BaccaratFrames.Rate(20_000), BaccaratFrames.Rate(19_500), BaccaratFrames.Rate(90_000), BaccaratFrames.Rate(120_000), BaccaratFrames.Rate(105_000)));

        Assert.Throws<ArgumentException>(() => BaccaratFrames.GateRates([20_000, 19_500, 90_000, 120_000]));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.GateLimits([1, 2, 3, 4, 5, 6]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BaccaratFrames.Rate(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BaccaratFrames.GateLimits([1, 2, 0, 4, 5]));
    }

    /// <summary>
    /// GW:685-709: <c>rh2</c> split on "-" (the road, the streak), the road on "," then "|" (rs, pair), reversed — so newest
    /// first on the wire. The pair is "banker;player", "0" for none (BigRoadMiniItem3971.ts:72-83); the streak "side:count",
    /// side 1 the Player (ChainResults3971.ts:57-66).
    /// </summary>
    [Fact]
    public void The_mini_road_is_newest_first_banker_pair_before_player_pair_then_the_running_streak()
    {
        Assert.Equal("2|1;0,3|0;0,2|0;0,1|0;1-2:2", BaccaratFrames.Road(Road));

        // Ties neither count in the streak nor break it; a road of ties alone has none, an empty road is empty.
        BaccaratRoadResult player = new(1, false, false, false, 7, 4);
        BaccaratRoadResult banker = new(2, false, false, false, 3, 7);
        BaccaratRoadResult tie = new(3, false, false, false, 6, 6);
        Assert.Equal("1|0;0,1|0;0,3|0;0,1|0;0,2|0;0-1:3", BaccaratFrames.Road([player, player, tie, player, banker]));
        Assert.Equal("3|0;0,3|0;0", BaccaratFrames.Road([tie, tie]));
        Assert.Null(BaccaratFrames.Streak([tie, tie]));
        Assert.Equal(string.Empty, BaccaratFrames.Road([]));

        // A winner its points do not name.
        Assert.Throws<ArgumentException>(() => BaccaratFrames.Road([new BaccaratRoadResult(1, false, false, false, 3, 7)]));
    }

    /// <summary>
    /// The table of a join (GW:50-138): gn, rh2 (with feav 1, GameDirector3971.ts:486-487), ps, cp, rob, gr, tbd, mxa, feav,
    /// md5, cs — the short names GameState3971.ts:62-70 renames (tbd → tbds, cp → cps).
    /// </summary>
    [Fact]
    public void A_joined_table_carries_its_rules_its_road_its_chips_and_the_backend_version()
    {
        var table = BaccaratFrames.Table(State(phase: 1, starts: 1_000, end: 26_000), Facts);

        Assert.Equal(
            """{"tId":"3971000001","v":7,"gn":"#121","cp":3,"ps":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:","cs":"1:1000:26000","tbd":"1:60,2:310","st":"t","md5":"0123456789abcdef0123456789abcdef","""
            + $$"""
            "rob":"{{Rob}}","mxa":"1:1000000000,2:1000000000,3:120000000,4:120000000,5:120000000","gr":"1|1:2,2|1:1.95,3|1:9,4|1:12,5|1:12","rh2":"2|1;0,3|0;0,2|0;0,1|0;1-2:2","feav":1}
            """,
            table.ToJsonString());
    }

    /// <summary>
    /// GW:424-492: <c>tsu</c> of phase 0 deals the cards face down and shows ITS md5 (GW:457-462), and on a new game number
    /// redraws the mini road from ITS rh2 (GW:465-475); the rates and limits ride along (GW:454-456).
    /// </summary>
    [Fact]
    public void A_new_round_is_told_in_phase_0_with_its_md5_its_rules_and_its_road()
    {
        var tsu = BaccaratFrames.NewRound(State(phase: 0, starts: 0, end: 9_000) with { GateTotals = new Dictionary<int, long>() }, Facts);

        Assert.Equal(
            """{"tId":"3971000001","v":7,"gn":"#121","cp":3,"ps":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:","cs":"0:0:9000","tbd":"","st":"t","md5":"0123456789abcdef0123456789abcdef","mxa":"1:1000000000,2:1000000000,3:120000000,4:120000000,5:120000000","gr":"1|1:2,2|1:1.95,3|1:9,4|1:12,5|1:12","rh2":"2|1;0,3|0;0,2|0;0,1|0;1-2:2"}""",
            tsu.ToJsonString());
        Assert.Throws<ArgumentException>(() => BaccaratFrames.NewRound(State(phase: 0, starts: 0, end: 9_000) with { Md5 = null }, Facts));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.NewRound(State(phase: 1, starts: 0, end: 9_000), Facts));
    }

    /// <summary>GW:436-456: a phase's <c>tsu</c> — cs, tbd, cp, ps; phase 2 ends at the reveal (docs/THIET-KE-BACCARAT.md §4.2).</summary>
    [Fact]
    public void A_phase_change_tells_the_phase_its_end_the_money_and_the_seats()
    {
        Assert.Equal(
            """{"tId":"3971000001","v":7,"gn":"#121","cp":3,"ps":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:","cs":"2:26000:29000","tbd":"1:60,2:310","st":"t","md5":"0123456789abcdef0123456789abcdef"}""",
            BaccaratFrames.TableUpdate(State(phase: 2, starts: 26_000, end: 29_000)).ToJsonString());
        Assert.Throws<ArgumentOutOfRangeException>(() => BaccaratFrames.TableUpdate(State(phase: 5, starts: 0, end: 1)));
    }

    /// <summary>
    /// BW:23-56: <c>tbr</c> — tbd, psm "id:hundredths" (BW:69-83), and lbd's entries by id, "a" for the unseated: the client
    /// flies chips from a seat or from the crowd (BW:35-55). <c>v</c> may not jump by more than one (BGT:237-242).
    /// </summary>
    [Fact]
    public void The_bets_since_the_last_tbr_fly_from_their_seats_or_from_the_crowd()
    {
        var tbr = BaccaratFrames.TableBetting(
            BaccaratWire.TableId,
            5,
            121,
            new Dictionary<int, long> { [1] = 6_000, [2] = 31_000, [5] = 50_000 },
            new BaccaratNewBets(
                [new BaccaratPlayerBets(504, new Dictionary<int, long> { [2] = 20_000 }), new BaccaratPlayerBets(77, new Dictionary<int, long> { [1] = 6_000 })],
                new Dictionary<int, long> { [5] = 50_000, [2] = 11_000 }),
            [An, Binh]);

        Assert.Equal(
            """{"lbd":[{"504":"2:200"},{"77":"1:60"},{"a":"2:110,5:500"}],"tId":"3971000001","v":5,"gn":"#121","tbd":"1:60,2:310,5:500","psm":"504:99800,77:581009.5"}""",
            tbr.ToJsonString());
        Assert.Equal(
            """{"lbd":[],"tId":"3971000001","v":6,"gn":"#121","tbd":"","psm":""}""",
            BaccaratFrames.TableBetting(BaccaratWire.TableId, 6, 121, new Dictionary<int, long>(), BaccaratNewBets.None, []).ToJsonString());
    }

    /// <summary>PlayerWriter3971.ts:22-30 reads "id:name:avatar:money/100:rank"; <c>psu</c> {v, ps, cp} (GameState3971.ts:67).</summary>
    [Fact]
    public void The_seats_are_told_with_their_money_in_hundredths()
    {
        Assert.Equal(
            """{"v":8,"ps":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:","cp":12}""",
            BaccaratFrames.PlayerList(8, [An, Binh], 12).ToJsonString());
        Assert.Equal("1:a b c:avatar_01:10:", BaccaratFrames.Seats([new Cc30TableSeat(1, "a:b,c", "avatar_01", 1_000)]));
    }

    /// <summary>
    /// The player's row (GW:63-87: pi, pbd → pbds, ttb → ttbam; GameState3971.ts:71-80) and <c>cbr</c>, the row with the
    /// confirmed command ids "a;b" (BGT:248-283).
    /// </summary>
    [Fact]
    public void A_row_carries_stakes_once_there_are_some_and_a_bet_result_its_command_ids()
    {
        var empty = Me(new Dictionary<int, long>(), 0, 0);
        Assert.Equal(
            """{"v":5,"gn":"#121","tId":"3971000001","pi":"504:an:avatar_03:99800:0:","st":"p","mn":9980000}""",
            BaccaratFrames.Player(empty).ToJsonString());

        var betting = Me(new Dictionary<int, long> { [2] = 10_000, [1] = 5_000 }, 4, 3);
        Assert.Equal(
            """{"v":5,"gn":"#121","tId":"3971000001","pi":"504:an:avatar_03:99800:0:","st":"p","mn":9980000,"pbd":"1:50,2:100","ttb":15000,"idx":"4:3","cId":"c-1;c-2"}""",
            BaccaratFrames.BetResult(betting, ["c-1", "c-2"]).ToJsonString());
    }

    /// <summary>
    /// GW:192-231, 575 and SR2:36-43: <c>pse</c> — cs (the animation runs for nt − svt), cr and gwr (shown only with both,
    /// GW:203), sr, and the key that opens the MD5, keyI a NUMBER: the client splits the key at <c>keyI + 1</c>
    /// (MD53971.ts:100-103).
    /// </summary>
    [Fact]
    public void The_result_is_told_with_the_cards_the_gates_the_pairs_and_the_key()
    {
        var pse = BaccaratFrames.ShowResult(9, 120, 29_000, Settles, BankerOnAPair);

        Assert.Equal(
            $$"""{"cs":"3:29000:{{Settles}}","v":9,"gn":"#120","cr":"4;25:5:5,3;29:8:8","gwr":"2,5","sr":"5","key":"{{Key}}","keyI":5,"keyR":"4,25-3,29"}""",
            pse.ToJsonString());

        // The client's own merge (MD53971.ts:100-104): the result goes in after the key's character at keyI.
        var keyI = pse["keyI"]!.GetValue<int>();
        var shown = Key[..(keyI + 1)] + pse["keyR"]!.GetValue<string>() + Key[(keyI + 1)..];
        Assert.Equal("abcdef4,25-3,29ghijklmnopqrstuvwxyzABCDEFGHIJK", shown);

        // No pair, no sr.
        Assert.Null(BaccaratFrames.ShowResult(9, 120, 29_000, Settles, Tie)["sr"]);
    }

    /// <summary>
    /// GW:233-281, 653-683 and FS2:98-141: the Banker wins on a Banker pair. <c>tbr</c> each winning gate's NET over the table
    /// (FS2:108-117, chips from the dealer into the box); <c>prd</c> what flies from the boxes to each seat, the others ("a")
    /// and the recipient, GROSS (FS2:119-141); <c>pwr</c> the same per seat (GW:653-674); <c>brs</c> the recipient's boxes,
    /// net "gate:hundredths:w" (CompoBet3971.ts:200-218); <c>wam</c> its gross in whole coins, <c>tam</c> 0.
    /// </summary>
    [Fact]
    public void A_finished_round_tells_net_per_gate_and_gross_per_seat_the_Banker_paid_at_one_ninety_five()
    {
        var wins = Wins(
            [501, 502, 505, 509],
            Bets(501, (2, 10_000, 19_500), (1, 5_000, 0)),
            Bets(502, (5, 2_000, 24_000)),
            Bets(503, (2, 3_000, 5_850), (3, 1_000, 0)),
            Bets(504, (2, 1_000, 1_950), (5, 1_000, 12_000), (4, 1_000, 0)),
            Bets(505, (1, 1_000, 0)));

        var pfe = BaccaratFrames.Finish(11, 120, BaccaratWire.TableId, Settles, Settles + 8_000, BankerOnAPair, wins, recipientId: 504);

        // Net over the table: Banker 9,500 + 2,850 + 950; Banker pair 22,000 + 11,000 — in hundredths.
        Assert.Equal(
            $$"""{"cs":"4:{{Settles}}:{{Settles + 8_000}}","v":11,"gn":"#120","tId":"3971000001","gwr":"2,5","brs":"2:9.5:w,5:110:w","pwr":"501:195,502:240,a:58.5,504:139.5","tbr":"2:133,5:330","prd":"501:2|195,502:5|240,a:2|58.5,504:2|19.5;5|120","wam":13950,"tam":0}""",
            pfe.ToJsonString());
    }

    /// <summary>
    /// A tie gives the Player and Banker stakes back: FS2:103 keeps their chips by itself (gwr "3" alone), the box shows "hoàn"
    /// for a net of 0 (CompoBet3971.ts:210-212), a seat "hoàn" for "id:0:given back" (GW:661-671; FS2:156-159), and the
    /// recipient's <c>tam</c> is added to its <c>wam</c> (GW:675). The stakes come home in <c>prd</c>: FS2:123 clears every
    /// chip of the table first.
    /// </summary>
    [Fact]
    public void A_tie_gives_the_Player_and_Banker_stakes_back_as_hoan()
    {
        var wins = Wins(
            [501, 502],
            Bets(501, (1, 10_000, 10_000), (3, 2_000, 18_000)),
            Bets(502, (2, 5_000, 5_000)),
            Bets(503, (2, 1_000, 1_000), (4, 1_000, 0)),
            Bets(504, (2, 3_000, 3_000), (3, 1_000, 9_000)));

        var pfe = BaccaratFrames.Finish(11, 120, BaccaratWire.TableId, 1_000, 2_000, Tie, wins, recipientId: 504);

        Assert.Equal(
            """{"cs":"4:1000:2000","v":11,"gn":"#120","tId":"3971000001","gwr":"3","brs":"2:0:w,3:80:w","pwr":"501:180:100,502:0:50,a:0:10,504:90:30","tbr":"3:240","prd":"501:1|100;3|180,502:2|50,a:2|10,504:2|30;3|90","wam":9000,"tam":3000}""",
            pfe.ToJsonString());
    }

    /// <summary>
    /// GW:655, 675-680: the client builds its own line — its "+wam", its "hoàn", the dealer's loss animation for a bet that
    /// got nothing (FS2:192-210) — only from a <c>pwr</c> that is not empty. Its own entry is there whenever it bet; one who
    /// did not bet has none, and its <c>prd</c> ends with its empty entry.
    /// </summary>
    [Fact]
    public void A_bettor_always_finds_its_own_entry_in_pwr_and_one_who_did_not_bet_none()
    {
        var wins = Wins([501], Bets(504, (1, 1_000, 0)));

        var lost = BaccaratFrames.Finish(3, 120, BaccaratWire.TableId, 1_000, 2_000, BankerOnAPair, wins, recipientId: 504);
        Assert.Equal(("504:0", "504:", "", ""), (Text(lost, "pwr"), Text(lost, "prd"), Text(lost, "brs"), Text(lost, "tbr")));
        Assert.Equal((0L, 0L), (lost["wam"]!.GetValue<long>(), lost["tam"]!.GetValue<long>()));

        var watching = BaccaratFrames.Finish(3, 120, BaccaratWire.TableId, 1_000, 2_000, BankerOnAPair, wins, recipientId: 999);
        Assert.Equal(("", "999:"), (Text(watching, "pwr"), Text(watching, "prd")));
    }

    /// <summary>What the round does not allow is no frame: a refund off a tie, a win that does not pay, a part refund.</summary>
    [Fact]
    public void Wins_the_round_does_not_allow_are_refused()
    {
        Assert.Throws<ArgumentException>(() => Finish(BankerOnAPair, Bets(504, (1, 1_000, 1_000))));
        Assert.Throws<ArgumentException>(() => Finish(BankerOnAPair, Bets(504, (2, 1_000, 1_000))));
        Assert.Throws<ArgumentException>(() => Finish(Tie, Bets(504, (1, 10_000, 5_000))));
        Assert.Throws<ArgumentException>(() => Finish(Tie, Bets(504, (4, 1_000, 1_000))));
        Assert.Throws<ArgumentException>(() => Finish(Tie, Bets(504, (3, 0, 9_000))));
        Assert.Throws<ArgumentOutOfRangeException>(() => Finish(Tie, Bets(504, (6, 1_000, 0))));

        static JsonObject Finish(BaccaratReveal reveal, BaccaratPlayerWins player) =>
            BaccaratFrames.Finish(1, 120, BaccaratWire.TableId, 1_000, 2_000, reveal, Wins([], player), player.PlayerId);
    }

    /// <summary>
    /// A join in phase 3 reads the result from the ROW, its duration from the row's cs (GW:153, 192-231); in phase 4 the cards
    /// as already shown and the wins (GW:153-172; mst: GW:401-419). <c>nlr</c> keyed as BGS:538-569 reads it.
    /// </summary>
    [Fact]
    public void A_join_in_phase_3_or_4_carries_the_result_in_the_players_row()
    {
        var me = Me(new Dictionary<int, long> { [2] = 1_000 }, 1, 1);
        var showing = BaccaratFrames.PlayerInShowResult(me, 29_000, Settles, BankerOnAPair);
        Assert.Equal(
            $$"""{"v":5,"gn":"#121","tId":"3971000001","pi":"504:an:avatar_03:99800:0:","st":"p","mn":9980000,"pbd":"2:10","ttb":1000,"idx":"1:1","cs":"3:29000:{{Settles}}","cr":"4;25:5:5,3;29:8:8","gwr":"2,5","sr":"5","key":"{{Key}}","keyI":5,"keyR":"4,25-3,29"}""",
            showing.ToJsonString());

        var finished = BaccaratFrames.PlayerInFinish(me, Settles, Settles + 8_000, BankerOnAPair, Wins([], Bets(504, (2, 1_000, 1_950))));
        Assert.Equal(
            $$"""{"v":5,"gn":"#121","tId":"3971000001","pi":"504:an:avatar_03:99800:0:","st":"p","mn":9980000,"pbd":"2:10","ttb":1000,"idx":"1:1","cr":"4;25:5:5,3;29:8:8","gwr":"2,5","sr":"5","key":"{{Key}}","keyI":5,"keyR":"4,25-3,29","cs":"4:{{Settles}}:{{Settles + 8_000}}","brs":"2:9.5:w","pwr":"504:19.5","tbr":"2:9.5","prd":"504:2|19.5","wam":1950,"tam":0}""",
            finished.ToJsonString());

        var table = BaccaratFrames.Table(State(phase: 4, starts: Settles, end: Settles + 8_000), Facts);
        var nlr = BaccaratFrames.JoinResult("504", me, finished, table, "j-1");
        Assert.Equal(
            ["userInfo", "504", "3971000001", "groupId", "serviceId", "gc", "cId"],
            nlr.Select(pair => pair.Key));
        Assert.Equal(
            """{"tableId":"3971000001","mdu":{"dn":"an","mn":9980000,"av":"avatar_03","eui":"504","env":0}}""",
            nlr["userInfo"]!.ToJsonString());
        Assert.Equal(("3971", "3971", "presence-3971", "j-1"), (Text(nlr, "groupId"), Text(nlr, "serviceId"), Text(nlr, "gc"), Text(nlr, "cId")));
        Assert.Same(finished, nlr["504"]);
        Assert.Same(table, nlr["3971000001"]);

        var mst = BaccaratFrames.MultiState("504", BaccaratWire.TableId, showing, BaccaratFrames.Table(State(phase: 3, starts: 29_000, end: Settles), Facts), "g-1");
        Assert.Equal(["504", "3971000001", "cId", "commandId"], mst.Select(pair => pair.Key));
        Assert.Equal(("g-1", "g-1"), (Text(mst, "cId"), Text(mst, "commandId")));
    }

    /// <summary>
    /// GameDirector3971.ts:737-750 reads a phase-4 join's cards without a check — a phase-4 table with a plain row throws in the
    /// client — and a phase 0–2 table with a result row would show the coup early: both are refused.
    /// </summary>
    [Fact]
    public void A_table_and_its_row_agree_on_whether_the_result_is_shown()
    {
        var me = Me(new Dictionary<int, long>(), 0, 0);
        var plain = BaccaratFrames.Player(me);
        var showing = BaccaratFrames.PlayerInShowResult(me, 29_000, Settles, BankerOnAPair);

        Assert.Throws<ArgumentException>(() => BaccaratFrames.JoinResult("504", me, plain, BaccaratFrames.Table(State(phase: 4, starts: 1, end: 2), Facts), "j"));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.MultiState("504", BaccaratWire.TableId, plain, BaccaratFrames.Table(State(phase: 3, starts: 1, end: 2), Facts), "g"));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.JoinResult("504", me, showing, BaccaratFrames.Table(State(phase: 2, starts: 1, end: 2), Facts), "j"));
        Assert.Throws<ArgumentException>(() => BaccaratFrames.MultiState("504", BaccaratWire.TableId, showing, BaccaratFrames.Table(State(phase: 1, starts: 1, end: 2), Facts), "g"));
        Assert.NotNull(BaccaratFrames.JoinResult("504", me, plain, BaccaratFrames.Table(State(phase: 2, starts: 1, end: 2), Facts), "j"));
    }

    /// <summary>
    /// Nothing early (docs/THIET-KE-BACCARAT.md §4.2, §4.8): no frame of phases 0 to 2 holds the cards, the key, the winning
    /// gates or the end of phase 3 — whose length tells the number of cards. The builders of those frames cannot even be
    /// handed a result: only the phase-3 and phase-4 builders and the field grammar take a <see cref="BaccaratReveal"/> or a
    /// <see cref="BaccaratRoundWins"/>, and no state, fact or bet record has a place for one.
    /// </summary>
    [Fact]
    public void Nothing_of_the_result_is_told_before_phase_3()
    {
        string[] result = ["cr", "key", "keyI", "keyR", "gwr", "sr", "brs", "pwr", "prd", "wam", "tam", "tbr"];
        var me = Me(new Dictionary<int, long> { [1] = 1_000 }, 2, 2);
        List<JsonNode> early =
        [
            BaccaratFrames.NewRound(State(phase: 0, starts: 0, end: 9_000), Facts),
            .. Enumerable.Range(0, 3).Select(phase => BaccaratFrames.TableUpdate(State(phase, 9_000, 29_000))),
            .. Enumerable.Range(0, 3).Select(phase => BaccaratFrames.Table(State(phase, 9_000, 29_000), Facts)),
            BaccaratFrames.TableBetting(BaccaratWire.TableId, 1, 121, new Dictionary<int, long> { [1] = 1_000 }, BaccaratNewBets.None, [An]),
            BaccaratFrames.PlayerList(1, [An], 1),
            BaccaratFrames.Player(me),
            BaccaratFrames.BetResult(me, ["c"]),
            BaccaratFrames.JoinResult("504", me, BaccaratFrames.Player(me), BaccaratFrames.Table(State(phase: 2, starts: 26_000, end: 29_000), Facts), "j"),
            BaccaratFrames.MultiState("504", BaccaratWire.TableId, BaccaratFrames.Player(me), BaccaratFrames.Table(State(phase: 1, starts: 9_000, end: 26_000), Facts), "g"),
        ];

        Assert.Equal(13, early.Count);
        foreach (var frame in early)
        {
            var keys = FrameAssert.Keys(frame).Select(key => key[(key.LastIndexOf('.') + 1)..]).ToList();
            Assert.Contains("v", keys);
            Assert.Empty(keys.Intersect(result));
            Assert.DoesNotContain(Settles.ToString(CultureInfo.InvariantCulture), frame.ToJsonString(), StringComparison.Ordinal);
        }

        // The result goes out only through these.
        string[] mayTakeTheResult =
        [
            nameof(BaccaratFrames.CardResult), nameof(BaccaratFrames.WinningGates), nameof(BaccaratFrames.SureWins),
            nameof(BaccaratFrames.BoxResults), nameof(BaccaratFrames.TableNet), nameof(BaccaratFrames.Payouts),
            nameof(BaccaratFrames.PlayerWins), nameof(BaccaratFrames.ShowResult), nameof(BaccaratFrames.Finish),
            nameof(BaccaratFrames.PlayerInShowResult), nameof(BaccaratFrames.PlayerInFinish),
        ];
        var takers = typeof(BaccaratFrames).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(method => method.GetParameters().Any(parameter => HoldsAResult(parameter.ParameterType)))
            .Select(method => method.Name)
            .Distinct()
            .Order()
            .ToList();
        Assert.Equal(mayTakeTheResult.Order(), takers);
        foreach (var record in new[] { typeof(BaccaratTableState), typeof(BaccaratTableFacts), typeof(BaccaratPlayerState), typeof(Cc30TableSeat), typeof(BaccaratNewBets), typeof(BaccaratPlayerBets), typeof(BaccaratRoadResult) })
        {
            Assert.DoesNotContain(record.GetProperties(), property => HoldsAResult(property.PropertyType));
        }

        static bool HoldsAResult(Type type) =>
            type == typeof(BaccaratReveal) || type == typeof(BaccaratHand) || type == typeof(BaccaratRoundWins) || type == typeof(BaccaratPlayerWins)
            || type == typeof(BaccaratGateWin) || type.GetGenericArguments().Any(HoldsAResult) || (type.IsArray && HoldsAResult(type.GetElementType()!));
    }

    /// <summary>
    /// The client turns every hundredths figure back into coins with a plain <c>100 * Number(…)</c> — GW:252 (brs), GW:661-662
    /// (pwr), FS2:115, 131 (tbr, prd), BW:43 (lbd): exact for the multiples of 0.5 that stakes of 1,000 coins make, the
    /// Banker's 0.95 included. Not for any amount: 7 coins come back as 7.000000000000001.
    /// </summary>
    [Fact]
    public void Money_in_hundredths_comes_back_to_the_exact_coin()
    {
        var stakes = Enumerable.Range(1, 2_000).Select(i => i * 1_000L).Concat([120_000_000L, 999_999_000L, 1_000_000_000L]).ToList();
        var checkedAmounts = 0;
        foreach (var stake in stakes)
        {
            long[] amounts =
            [
                stake,                              // a stake, or one given back on a tie
                stake * 2, stake,                   // the Player: gross, net
                stake + (stake * 95 / 100), stake * 95 / 100, // the Banker: gross, net
                stake * 9, stake * 8,               // the Tie
                stake * 12, stake * 11,             // a pair
            ];
            foreach (var coins in amounts)
            {
                Assert.Equal((double)coins, 100 * double.Parse(BaccaratFrames.Hundredths(coins), CultureInfo.InvariantCulture));
                checkedAmounts++;
            }
        }

        Assert.Equal(stakes.Count * 9, checkedAmounts);
        Assert.Equal(("10", "19.5", "9.5"), (BaccaratFrames.Hundredths(1_000), BaccaratFrames.Hundredths(1_950), BaccaratFrames.Hundredths(950)));
        Assert.NotEqual(7.0, 100 * double.Parse(BaccaratFrames.Hundredths(7), CultureInfo.InvariantCulture));
    }

    /// <summary>The wallet and the error are the framework's (Cc30Frames).</summary>
    [Fact]
    public void The_wallet_and_the_error_are_the_frameworks()
    {
        Assert.Equal(Cc30Frames.Error("0031", "c-1").ToJsonString(), BaccaratFrames.Error("0031", "c-1").ToJsonString());
        Assert.Equal(Cc30Frames.Wallet(5_000, 3, 9, "c").ToJsonString(), BaccaratFrames.Wallet(5_000, 3, 9, "c").ToJsonString());
    }

    // -----------------------------------------------------------------------------------------------------------------------
    // REST bodies
    // -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// PA:297-331: data.results reversed (so newest first), {rs, pair, natr, score} — rs a NUMBER (ScoreRoadItem3971.ts:94
    /// switches on it strictly), pair "banker;player" (DishRoadItem3971.ts:82-85), natr 1 (:79-81), score "banker;player"
    /// (ScoreRoadItem3971.ts:93-110); statistics an array of {tp, cWin, per} (StatisticAnalytic3971.ts:44-52) with cIdx the
    /// total; latestGate and countLatestGate the streak (PA:508-516).
    /// </summary>
    [Fact]
    public void The_statistics_are_the_roads_results_newest_first_with_their_counts_and_streak()
    {
        var body = BaccaratRestBodies.Statistic(Road);

        Assert.Equal(
            """{"data":{"results":[{"rs":2,"pair":"1;0","natr":1,"score":"8;5"},{"rs":3,"pair":"0;0","natr":0,"score":"6;6"},{"rs":2,"pair":"0;0","natr":0,"score":"7;3"},{"rs":1,"pair":"0;1","natr":0,"score":"4;7"}],"statistics":["""
            + """{"tp":"1","cWin":1,"per":25},{"tp":"2","cWin":2,"per":50},{"tp":"3","cWin":1,"per":25},{"tp":"4","cWin":1,"per":25},{"tp":"5","cWin":1,"per":25}],"cIdx":4,"latestGate":2,"countLatestGate":2}}""",
            body.ToJsonString());
        Assert.All(body["data"]!["results"]!.AsArray(), result => Assert.Equal(System.Text.Json.JsonValueKind.Number, result!["rs"]!.GetValueKind()));

        BaccaratRoadResult player = new(1, false, false, false, 7, 4);
        BaccaratRoadResult banker = new(2, false, false, false, 3, 7);
        var thirds = BaccaratRestBodies.Statistic([player, banker, banker])["data"]!;
        Assert.Equal(
            """[{"tp":"1","cWin":1,"per":33.33},{"tp":"2","cWin":2,"per":66.67},{"tp":"3","cWin":0,"per":0},{"tp":"4","cWin":0,"per":0},{"tp":"5","cWin":0,"per":0}]""",
            thirds["statistics"]!.ToJsonString());
        Assert.Equal((1, 1), (thirds["latestGate"]!.GetValue<int>(), thirds["countLatestGate"]!.GetValue<int>()));

        Assert.Equal(
            """{"data":{"results":[],"statistics":[{"tp":"1","cWin":0,"per":0},{"tp":"2","cWin":0,"per":0},{"tp":"3","cWin":0,"per":0},{"tp":"4","cWin":0,"per":0},{"tp":"5","cWin":0,"per":0}],"cIdx":0,"latestGate":0,"countLatestGate":0}}""",
            BaccaratRestBodies.Statistic([]).ToJsonString());
    }

    /// <summary>
    /// PH:390-431: data.resultList[0] {gameNum, timeMilli, items [{code, value, gain}] (HistoryItem3971.ts:49-57: gain signed),
    /// result[0] {pScore, bScore, pIds, bIds (two or three, PH:412-421), md5, keyR, key, keyIndex — a NUMBER: PH:427, 499
    /// splits at keyIndex + 1}}, data.curPage, data.totalPage.
    /// </summary>
    [Fact]
    public void A_players_history_is_one_round_a_page_with_its_cards_its_key_and_its_gates()
    {
        var body = BaccaratRestBodies.UserHistory(
            [new BaccaratHistoryRound(120, 1_761_000_000_000, PlayerOnAPair, Md5, [new(4, 1_000, 12_000), new(1, 10_000, 20_000), new(2, 5_000, 0)])],
            3,
            7);

        Assert.Equal(
            $$$"""{"data":{"resultList":[{"gameNum":"#120","timeMilli":1761000000000,"items":[{"code":1,"value":10000,"gain":10000},{"code":2,"value":5000,"gain":-5000},{"code":4,"value":1000,"gain":11000}],"result":[{"pScore":7,"bScore":4,"pIds":[1,40,15],"bIds":[35,2,39],"md5":"{{{Md5}}}","keyR":"1,40,15-35,2,39","key":"{{{Key}}}","keyIndex":5}]}],"curPage":3,"totalPage":7}}""",
            body.ToJsonString());
        Assert.Equal(
            """{"data":{"resultList":[],"curPage":1,"totalPage":0}}""",
            BaccaratRestBodies.UserHistory([], 1, 0).ToJsonString());

        // A tie's refund gains nothing: "0" (HistoryItem3971.ts:56).
        var tie = BaccaratRestBodies.UserHistory([new BaccaratHistoryRound(121, 1, Tie, Md5, [new(1, 1_000, 1_000)])], 1, 1);
        Assert.Equal(0, tie["data"]!["resultList"]![0]!["items"]![0]!["gain"]!.GetValue<long>());
    }

    /// <summary>
    /// PlayerWriter3971.ts:68-89: data.data.totalHits and data.data.players — not Sicbo's currPage/totalPage; the popup pages
    /// by totalHits (PopupListUser3971.ts:106-108).
    /// </summary>
    [Fact]
    public void The_tables_players_are_counted_by_total_hits()
    {
        Assert.Equal(
            """{"data":{"totalHits":25,"players":"504:an:avatar_03:99800:,77:binh:avatar_07:581009.5:"}}""",
            BaccaratRestBodies.TablePlayers(25, [An, Binh]).ToJsonString());
    }

    /// <summary>
    /// BTPopupTopWinner.ts:137-152: data.winners[] {rank, displayName, winAmount, avt}; placed by rank
    /// (PopupTopWinner3971.ts:77-88), winAmount printed only as a NUMBER (RankItem3971.ts:61).
    /// </summary>
    [Fact]
    public void The_top_winners_are_ranked_from_one_with_their_amounts_as_numbers()
    {
        Assert.Equal(
            """{"data":{"winners":[{"rank":1,"displayName":"an","winAmount":1250000,"avt":"avatar_03"},{"rank":2,"displayName":"binh","winAmount":900000,"avt":"avatar_07"}]}}""",
            BaccaratRestBodies.TopWinners([new("an", 1_250_000, "avatar_03"), new("binh", 900_000, "avatar_07")]).ToJsonString());
        Assert.Equal("""{"data":{"winners":[]}}""", BaccaratRestBodies.TopWinners([]).ToJsonString());
    }

    private static BaccaratTableState State(int phase, long starts, long end) =>
        new(
            BaccaratWire.TableId,
            7,
            121,
            3,
            [An, Binh],
            phase,
            starts,
            end,
            new Dictionary<int, long> { [2] = 31_000, [1] = 6_000 },
            Md5);

    private static BaccaratPlayerState Me(IReadOnlyDictionary<int, long> stakes, long index, long lastIndex) =>
        new(5, 121, BaccaratWire.TableId, An, stakes, index, lastIndex);

    private static BaccaratPlayerWins Bets(long playerId, params (int Gate, long Stake, long Returned)[] gates) =>
        new(playerId, [.. gates.Select(gate => new BaccaratGateWin(gate.Gate, gate.Stake, gate.Returned))]);

    private static BaccaratRoundWins Wins(IReadOnlyList<long> seated, params BaccaratPlayerWins[] players) =>
        new(seated, players.ToDictionary(player => player.PlayerId));

    private static string Text(JsonNode frame, string key) => frame[key]!.GetValue<string>();
}
