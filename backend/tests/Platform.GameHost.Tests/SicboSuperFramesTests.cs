using System.Globalization;
using System.Text.Json.Nodes;
using Games.Sicbo;
using Platform.Protocol.Cc30;
using Platform.Protocol.Sicbo;
using Platform.Protocol.Sicbo.Super;
using SicboCommitment = Games.Sicbo.Commitment;
using SicboPaytable = Games.Sicbo.Paytable;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Super's frames (<see cref="SicboSuperFrames"/>, <see cref="SicboSuperTable"/>, <see cref="SicboSuperPlayer"/>), each
/// field as bundle ktek_rng_3932 reads it. Cited from Client/hitclub/assets (go88's are byte-identical):
/// GS = scripts/T452/gameState3932.js (the FINAL class), TBL = scripts/T418/BTGameStateTable3932.js,
/// BGS = scripts/T418/BTGameState3932.js, W = subgames/ktek_rng_3932/scripts/T453/GameWriter3932.js,
/// CFG = subgames/ktek_rng_3932/scripts/T439/Config3932.js, MD5 = subgames/ktek_rng_3932/scripts/T445/MD53932.js.
/// </summary>
public sealed class SicboSuperFramesTests
{
    private static readonly Cc30TableSeat Me = new(994_158, "Người chơi", "Avatar41", 1_250_000);

    private static readonly Cc30TableSeat Other = new(770_001, "Bạn cùng bàn", "Avatar7", 640_000);

    private static readonly SicboTableFacts Facts = new(
        MinimumStake: 1_000,
        GateLimits: [.. Gates.All.Select(gate => SicboVariants.Super.Limits.Of(gate.Id))],
        GateRates: [.. Gates.All.Select(SicboPaytable.ListedReturn)],
        SingleFaceRates: [2, 3, 4],
        Chips: [1_000, 5_000, 10_000],
        ResultHistory: [1, 2, 1],
        LastResult: new SicboLastResult(5, 3, 6, 1),
        LastBonus: null);

    private static SicboTableState ATable(
        int phase = 1,
        long version = 7,
        IReadOnlyDictionary<int, long>? totals = null,
        string? md5 = "0123456789abcdef0123456789abcdef") => new(
        SicboSuperWire.TableId,
        version,
        31_768,
        PlayerCount: 42,
        [Me, Other],
        phase,
        PhaseStartsMilliseconds: 1_700_000_000_000,
        PhaseEndMilliseconds: 1_700_000_015_000,
        totals ?? new Dictionary<int, long> { [3] = 8_000, [1] = 5_000, [9] = 0 },
        md5);

    private static SicboPlayerState APlayer(IReadOnlyDictionary<int, long>? stakes = null, long index = 0, long lastIndex = 0) => new(
        Version: 11,
        GameNumber: 31_768,
        SicboSuperWire.TableId,
        Me,
        stakes ?? new Dictionary<int, long>(),
        index,
        lastIndex);

    private static string Str(JsonNode? node) => node!.GetValue<string>();

    // ---- the packed strings -------------------------------------------------------------------------------------------

    /// <summary>The label takes the field unchanged (GameDirector3932.js:567-572); the scene's placeholder is "#12345678".</summary>
    [Fact]
    public void The_round_number_is_a_hash_and_eight_digits()
    {
        Assert.Equal("#00031768", SicboSuperFrames.GameNumber(31_768));
        Assert.Equal("#00000001", SicboSuperFrames.GameNumber(1));
        Assert.Equal("#12345678", SicboSuperFrames.GameNumber(12_345_678));
    }

    /// <summary>
    /// 🔴 Whole coins, not Tài Phú's hundredths: GS:168-177 <c>_setForeignCurrency</c> forces both multipliers to 1 before
    /// W:659-663 reads the join frame's declared values, so the server cannot scale the wire (contract §5).
    /// </summary>
    [Fact]
    public void Money_on_the_wire_is_whole_coins()
    {
        Assert.Equal("8000", SicboSuperFrames.Coins(8_000));
        Assert.Equal("1:5000,3:8000", SicboSuperFrames.GateAmounts(new Dictionary<int, long> { [3] = 8_000, [1] = 5_000 }));
    }

    /// <summary>A gate holding nothing is left out, and the rest come by ascending gate (W:216-246).</summary>
    [Fact]
    public void A_gate_with_nothing_on_it_is_left_out_of_the_packed_amounts()
    {
        Assert.Equal("2:400,17:900", SicboSuperFrames.GateAmounts(new Dictionary<int, long> { [17] = 900, [5] = 0, [2] = 400 }));
        Assert.Equal(string.Empty, SicboSuperFrames.GateAmounts(new Dictionary<int, long> { [5] = 0 }));
    }

    /// <summary>W:132-141 <c>_parsePlayerByStr</c> reads exactly four fields, the id FIRST.</summary>
    [Fact]
    public void A_shown_seat_is_four_fields_with_the_id_first()
    {
        Assert.Equal("994158:Người chơi:Avatar41:1250000", SicboSuperFrames.SeatText(Me));
        Assert.Equal(4, SicboSuperFrames.SeatText(Me).Split(':').Length);
        Assert.Equal("994158:Người chơi:Avatar41:1250000,770001:Bạn cùng bàn:Avatar7:640000", SicboSuperFrames.Seats([Me, Other]));
    }

    /// <summary>A separator inside a name would shift every field after it, so it is cleaned away before the join.</summary>
    [Fact]
    public void A_separator_inside_a_name_never_reaches_the_wire()
    {
        var sneaky = new Cc30TableSeat(5, "a:b,c", "Avatar1", 10);
        Assert.Equal(4, SicboSuperFrames.SeatText(sneaky).Split(':').Length);
        Assert.DoesNotContain(",", SicboSuperFrames.SeatText(sneaky), StringComparison.Ordinal);
    }

    /// <summary>
    /// 🔴 <c>pi</c> has SEVEN fields and field 5 is <c>uenv</c> = 0 (contract §6.2): TBL:1014-1022 splices field 4 away and
    /// BTGameState.js:2177-2193 reads field 4 of the rest. A non-zero one draws the lobby menu, which has no way back out.
    /// </summary>
    [Fact]
    public void The_players_own_row_has_seven_fields_and_a_zero_where_uenv_is_read()
    {
        var fields = SicboSuperFrames.PlayerInfo(Me).Split(':');
        Assert.Equal(7, fields.Length);
        Assert.Equal(SicboSuperFrames.SeatText(Me), string.Join(':', fields[..4]));
        Assert.Equal(["0", "0", "0"], fields[4..]);
    }

    /// <summary><c>psm</c>: "id:coins" only, the seats' money after they bet (W:429-440).</summary>
    [Fact]
    public void The_seats_money_is_the_id_and_the_coins()
    {
        Assert.Equal("994158:1250000,770001:640000", SicboSuperFrames.SeatMoney([Me, Other]));
    }

    /// <summary><c>dr</c> and <c>lhr</c>: the three faces, their total and the type (W:279-297).</summary>
    [Fact]
    public void A_result_is_the_three_faces_then_the_total_then_the_type()
    {
        Assert.Equal("5,3,6:14:1", SicboSuperFrames.Result(new SicboLastResult(5, 3, 6, 1)));
    }

    /// <summary>🔴 <c>gr</c> is "gate:rate", NOT Tài Phú's "gate|1:rate" (W:456-473), and <c>mxa</c> is "gate:limit".</summary>
    [Fact]
    public void The_rates_and_the_ceilings_are_the_gate_and_the_number_with_no_middle_field()
    {
        var rates = SicboSuperFrames.GateRates([11, 12, 13]).Split(',');
        Assert.Equal(["1:11", "2:12", "3:13"], rates);
        Assert.DoesNotContain("|", SicboSuperFrames.GateRates([11, 12, 13]), StringComparison.Ordinal);
        Assert.Equal(["1:100", "2:200"], SicboSuperFrames.GateLimits([100, 200]).Split(','));
    }

    /// <summary><c>er</c>: three entries, read BY POSITION — one, two and three dice (W:474-485).</summary>
    [Fact]
    public void The_single_face_rates_are_three_and_positional()
    {
        Assert.Equal("1:2,2:3,3:4", SicboSuperFrames.SingleFaceRates([2, 3, 4]));
        Assert.Throws<ArgumentException>(() => SicboSuperFrames.SingleFaceRates([2, 3]));
    }

    /// <summary><c>gb</c>: the gates Tụ Phú Quý raised, four numbers each (W:298-319).</summary>
    [Fact]
    public void A_raised_gate_is_four_numbers()
    {
        Assert.Equal(
            "17:1:3:2,21:1:5:3",
            SicboSuperFrames.RaisedGates([new SicboSuperRaisedGate(17, 1, 3, 2), new SicboSuperRaisedGate(21, 1, 5, 3)]));
    }

    /// <summary><c>rh</c> has no ";" tail of Dragon's: the panel beside the board reads <c>lhr</c> (W:1618-1628).</summary>
    [Fact]
    public void The_result_history_is_plain_numbers()
    {
        Assert.Equal("1,2,1", SicboSuperFrames.ResultHistory([1, 2, 1]));
        Assert.DoesNotContain(";", SicboSuperFrames.ResultHistory([1, 2, 1]), StringComparison.Ordinal);
    }

    /// <summary>
    /// The commitment: the client splices <c>key[0..keyI] + keyR + key[keyI..]</c> (MD5:125-146) and verifies nothing, so
    /// <c>keyI</c> has to be 0 — then the string it shows is character for character the one the family hashed.
    /// </summary>
    [Fact]
    public void The_spliced_key_is_the_string_the_family_hashed()
    {
        Assert.Equal(SicboCommitment.Separator, SicboSuperFrames.KeySeparator);
        Assert.Equal(0, SicboSuperFrames.KeyInsertAt);

        const string Key = "b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte";
        var keyR = SicboCommitment.KeyROf(new Dice(5, 3, 6));
        var wire = SicboSuperFrames.WireKey(Key);
        var spliced = wire[..SicboSuperFrames.KeyInsertAt] + keyR + wire[SicboSuperFrames.KeyInsertAt..];
        Assert.Equal(keyR + SicboCommitment.Separator + Key, spliced);
        Assert.Equal(SicboCommitment.Md5Of(keyR, Key), SicboCommitment.Md5Of(spliced.Split(SicboCommitment.Separator)[0], Key));
    }

    // ---- the table's frames -------------------------------------------------------------------------------------------

    /// <summary>
    /// 🔴 <c>tsu</c> carries the PLURAL names and <c>version</c>, not Tài Phú's <c>v</c> / <c>tbd</c> / <c>cp</c>: §2.1's
    /// <c>_convertProp</c> renames the short ones into these, so these are what a capture must show.
    /// </summary>
    [Fact]
    public void The_table_frame_speaks_this_bundles_plural_names()
    {
        var frame = SicboSuperTable.Update(ATable());
        Assert.Equal(SicboSuperWire.TableId, Str(frame["tableId"]));
        Assert.Equal(7, frame["version"]!.GetValue<long>());
        Assert.Equal("#00031768", Str(frame["gn"]));
        Assert.Equal(42, frame["cps"]!.GetValue<int>());
        Assert.Equal(1, frame["cs"]!.GetValue<int>());
        Assert.Equal("1:5000,3:8000", Str(frame["tbds"]));
        Assert.All(["v", "tbd", "cp", "lbd", "svt", "clt"], gone => Assert.Null(frame[gone]));
    }

    /// <summary>
    /// 🔴 <c>cs</c>, <c>st</c> and <c>nt</c> are three separate fields, not Tài Phú's packed "phase:st:nt" (W:346-371);
    /// <c>svt</c> rides the envelope and <c>clt</c> is the client's own clock, so neither belongs in the data.
    /// </summary>
    [Fact]
    public void The_phase_and_its_two_times_are_three_fields_of_their_own()
    {
        var frame = SicboSuperTable.Update(ATable(phase: 3));
        Assert.Equal(3, frame["cs"]!.GetValue<int>());
        Assert.Equal(1_700_000_000_000, frame["st"]!.GetValue<long>());
        Assert.Equal(1_700_000_015_000, frame["nt"]!.GetValue<long>());
    }

    /// <summary>🔴 GS:339-342 rebuilds the ceilings only for a round whose frame carries <c>mxa</c> (contract §7.2).</summary>
    [Fact]
    public void A_new_rounds_frame_carries_the_gate_ceilings_and_the_past()
    {
        var frame = SicboSuperTable.NewRound(ATable(phase: 0), Facts);
        Assert.Equal(52, Str(frame["mxa"]).Split(',').Length);
        Assert.Equal(52, Str(frame["gr"]).Split(',').Length);
        Assert.Equal(3, Str(frame["er"]).Split(',').Length);
        Assert.Equal("1,2,1", Str(frame["rh"]));
        Assert.Equal("5,3,6:14:1", Str(frame["lhr"]));

        // A plain phase change carries none of them: only the round's first frame does.
        Assert.Null(SicboSuperTable.Update(ATable(phase: 1))["mxa"]);
    }

    /// <summary>The join's table: both multipliers written as 1, the version string, the minimum and the chips.</summary>
    [Fact]
    public void The_joined_table_declares_both_multipliers_as_one()
    {
        var frame = SicboSuperTable.Joined(ATable(), Facts, SicboSuperWire.GameVersion);
        Assert.Equal(1, frame["tableAmountMultiplier"]!.GetValue<int>());
        Assert.Equal(1, frame["playerAmountMultiplier"]!.GetValue<int>());
        Assert.Equal("1.0.0", Str(frame["gv"]));
        Assert.Equal(1_000, frame["bam"]!.GetValue<long>());
        Assert.Equal("1000,5000,10000", Str(frame["rob"]));
        Assert.Equal(52, Str(frame["mxa"]).Split(',').Length);
    }

    /// <summary>
    /// <c>tbr</c>: the money per gate, the bets since the last one by player, and everybody the table seats nowhere summed
    /// under "a" — W:1202-1252 finds no player for that key and flies the chips from the crowd.
    /// </summary>
    [Fact]
    public void The_betting_frame_puts_the_unseated_bets_under_the_crowds_key()
    {
        var frame = SicboSuperTable.Betting(
            SicboSuperWire.TableId,
            4,
            31_768,
            new Dictionary<int, long> { [3] = 8_000 },
            new SicboNewBets(
                [new SicboPlayerBets(Me.PlayerId, new Dictionary<int, long> { [3] = 5_000 })],
                new Dictionary<int, long> { [1] = 2_000 }),
            [Me, Other]);

        Assert.Equal("#00031768", Str(frame["gn"]));
        Assert.Equal("3:8000", Str(frame["tbds"]));
        Assert.Equal("994158:1250000,770001:640000", Str(frame["psm"]));
        var bets = frame["lbds"]!.AsArray();
        Assert.Equal(2, bets.Count);
        Assert.Equal("3:5000", Str(bets[0]!["994158"]));
        Assert.Equal("1:2000", Str(bets[1]!["a"]));
    }

    /// <summary>With nobody unseated there is no "a" entry at all.</summary>
    [Fact]
    public void The_betting_frame_leaves_the_crowds_key_out_when_the_crowd_bet_nothing()
    {
        var frame = SicboSuperTable.Betting(
            SicboSuperWire.TableId, 4, 31_768, new Dictionary<int, long> { [3] = 5_000 },
            new SicboNewBets([new SicboPlayerBets(Me.PlayerId, new Dictionary<int, long> { [3] = 5_000 })], new Dictionary<int, long>()),
            [Me]);
        Assert.Single(frame["lbds"]!.AsArray());
    }

    /// <summary>🔴 <c>psu</c> is DIFFERENTIAL (W:1330-1383): who left and who came, never the whole list again.</summary>
    [Fact]
    public void The_player_list_frame_tells_only_who_left_and_who_came()
    {
        var frame = SicboSuperTable.PlayerList(9, [770_001], [Me], 41, 1, [Me]);
        Assert.Equal(9, frame["version"]!.GetValue<long>());
        var change = frame["le"]!.AsObject();
        Assert.Equal(41, change["cps"]!.GetValue<int>());
        Assert.Equal("770001", Str(change["lps"]));
        Assert.Equal(SicboSuperFrames.SeatText(Me), Str(change["jps"]));

        // Only the count changed: neither key is written, and the client reads the frame for its count alone.
        var quiet = SicboSuperTable.PlayerList(10, [], [], 40, 1, [Me]).AsObject();
        Assert.Equal(40, quiet["le"]!["cps"]!.GetValue<int>());
        Assert.Null(quiet["le"]!["lps"]);
        Assert.Null(quiet["le"]!["jps"]);
    }

    // ---- the player's frames ------------------------------------------------------------------------------------------

    /// <summary>The row: plural names again, and no <c>cs</c> — a row with one would move the client's phase (W:1413-1417).</summary>
    [Fact]
    public void The_players_row_carries_its_stakes_and_leaves_the_phase_alone()
    {
        var bare = SicboSuperPlayer.Row(APlayer());
        Assert.Equal(SicboSuperWire.TableId, Str(bare["tbId"]));
        Assert.Equal(1_250_000, bare["mn"]!.GetValue<long>());
        Assert.All(["cs", "pbds", "ttbam", "idx", "tId", "pbd", "ttb"], gone => Assert.Null(bare[gone]));

        var betting = SicboSuperPlayer.Row(APlayer(new Dictionary<int, long> { [3] = 8_000, [1] = 2_000 }, index: 2, lastIndex: 1));
        Assert.Equal("1:2000,3:8000", Str(betting["pbds"]));
        Assert.Equal(10_000, betting["ttbam"]!.GetValue<long>());
        Assert.Equal("2:1", Str(betting["idx"]));
    }

    /// <summary>🔴 BGS:505-520 panics unless the answer holds the table id, the row under the user and the table under its id.</summary>
    [Fact]
    public void The_join_answer_keys_the_row_by_user_and_the_table_by_table_id()
    {
        var player = APlayer();
        var row = SicboSuperPlayer.Row(player);
        var table = SicboSuperTable.Joined(ATable(), Facts, SicboSuperWire.GameVersion);
        var joined = SicboSuperPlayer.JoinResult("994158", player, row, table, "j-1");

        Assert.Equal(SicboSuperWire.TableId, Str(joined["userInfo"]!["tableId"]));
        var mdu = joined["userInfo"]!["mdu"]!;
        Assert.Equal(("Người chơi", "Avatar41", "994158"), (Str(mdu["dn"]), Str(mdu["av"]), Str(mdu["eui"])));
        Assert.Equal(0, mdu["env"]!.GetValue<int>());
        Assert.Equal(1_250_000, mdu["mn"]!.GetValue<long>());
        Assert.Same(row, joined["994158"]);
        Assert.Same(table, joined[SicboSuperWire.TableId]);
        Assert.Equal((SicboSuperWire.ServiceId, SicboSuperWire.RoomChannel, "j-1"),
            (Str(joined["serviceId"]), Str(joined["gc"]), Str(joined["cId"])));
    }

    /// <summary>The catch-up answers both names the client waits on: the panic handler reads <c>cId</c>, the glt <c>commandId</c>.</summary>
    [Fact]
    public void The_catch_up_answers_both_names_of_the_command()
    {
        var row = SicboSuperPlayer.Row(APlayer());
        var table = SicboSuperTable.Joined(ATable(), Facts, SicboSuperWire.GameVersion);
        var state = SicboSuperPlayer.MultiState("994158", SicboSuperWire.TableId, row, table, "g-1");
        Assert.Equal(("g-1", "g-1"), (Str(state["cId"]), Str(state["commandId"])));
    }

    /// <summary><c>cbr</c>: the row again, with every command it answers joined by ";" (TBL:425-441 splits on it).</summary>
    [Fact]
    public void The_bet_answer_names_every_command_it_takes()
    {
        var answer = SicboSuperPlayer.BetResult(APlayer(new Dictionary<int, long> { [3] = 8_000 }), ["b-1", "b-2"]);
        Assert.Equal("b-1;b-2", Str(answer["cId"]));
        Assert.Equal("3:8000", Str(answer["pbds"]));
    }

    /// <summary>
    /// The reveal writes the commitment's three fields together or not at all (MD5:129-135 splices only when none is null),
    /// and writes Tụ Phú Quý only when the round raised a gate.
    /// </summary>
    [Fact]
    public void The_reveal_writes_all_three_commitment_fields_or_none()
    {
        var dice = new SicboLastResult(5, 3, 6, 1);
        var open = SicboSuperPlayer.Revealed(3, 1, 2, new SicboSuperReveal(dice, [1, 3], [], "[5-3-6]", "secret"));
        Assert.Equal("5,3,6:14:1", Str(open["dr"]));
        Assert.Equal("1,3", Str(open["gwrs"]));
        Assert.Equal("[5-3-6]", Str(open["keyR"]));
        Assert.Equal(0, open["keyI"]!.GetValue<int>());
        Assert.Equal("|secret", Str(open["key"]));
        Assert.All(["gb", "gbw"], gone => Assert.Null(open[gone]));

        var sealed_ = SicboSuperPlayer.Revealed(3, 1, 2, new SicboSuperReveal(dice, [1, 3], [], null, null));
        Assert.All(["keyR", "keyI", "key"], gone => Assert.Null(sealed_[gone]));
    }

    /// <summary>
    /// <c>gb</c> rides the player frame with <c>gbw</c> beside it: W:298-319 marks a raised gate as won by LOOKING IT UP in
    /// <c>gbw</c>, so <c>gbw</c> is the winning gates and a raised gate that lost simply is not in it.
    /// </summary>
    [Fact]
    public void A_raised_gate_is_told_on_the_player_frame_with_the_winning_gates_beside_it()
    {
        var reveal = new SicboSuperReveal(
            new SicboLastResult(5, 3, 6, 1),
            [1, 3],
            [new SicboSuperRaisedGate(3, 1, 3, 2), new SicboSuperRaisedGate(17, 1, 5, 3)],
            null,
            null);
        var fields = SicboSuperPlayer.Revealed(3, 1, 2, reveal);
        Assert.Equal("3:1:3:2,17:1:5:3", Str(fields["gb"]));
        Assert.Equal("1,3", Str(fields["gbw"]));

        // And never on the table's: that is what lets the close commit them before they are told (contract §7).
        Assert.Null(SicboSuperTable.Update(ATable(phase: 3))["gb"]);
    }

    /// <summary>
    /// The finish's win table (W:1446-1472): <c>brs</c> the recipient's own winning boxes with the NET, <c>wam</c> its
    /// gross, <c>pwrs</c> everyone ELSE (W:247-278 drops the context player and uses <c>wam</c>), <c>prd</c> what flies
    /// from each box, <c>tbrs</c> the table's net per winning gate, <c>owb</c> the others who won a raised gate.
    /// </summary>
    [Fact]
    public void The_finish_tells_my_boxes_by_net_and_everyone_elses_by_gross()
    {
        var wins = new SicboRoundWins(
            [1, 3],
            new Dictionary<int, long> { [1] = 4_000, [3] = 9_000, [9] = -2_000 },
            [Me.PlayerId, Other.PlayerId],
            new Dictionary<long, SicboPlayerWins>
            {
                [Me.PlayerId] = new(Me.PlayerId, [new SicboGateWin(3, 8_000, 16_000), new SicboGateWin(9, 1_000, 0)]),
                [Other.PlayerId] = new(Other.PlayerId, [new SicboGateWin(1, 2_000, 4_000)]),
            });

        var frame = SicboSuperPlayer.Won(Me.PlayerId, wins, [Other.PlayerId, Me.PlayerId]);
        Assert.Equal("3:8000:0", Str(frame["brs"]));
        Assert.Equal(16_000, frame["wam"]!.GetValue<long>());
        Assert.Equal("770001:4000", Str(frame["pwrs"]));
        Assert.DoesNotContain("994158:", Str(frame["pwrs"]), StringComparison.Ordinal);
        Assert.Equal("770001:1|4000,994158:3|16000", Str(frame["prd"]));
        Assert.Equal("1:4000,3:9000", Str(frame["tbrs"]));
        Assert.Equal("770001", Str(frame["owb"]));
    }

    /// <summary>A losing round writes the win table empty, not absent: W:1446-1472 reads the four fields unconditionally.</summary>
    [Fact]
    public void A_round_that_paid_me_nothing_still_writes_the_win_table()
    {
        var wins = new SicboRoundWins([1], new Dictionary<int, long>(), [Me.PlayerId], new Dictionary<long, SicboPlayerWins>
        {
            [Me.PlayerId] = new(Me.PlayerId, [new SicboGateWin(3, 8_000, 0)]),
        });
        var frame = SicboSuperPlayer.Won(Me.PlayerId, wins, []);
        Assert.Equal(string.Empty, Str(frame["brs"]));
        Assert.Equal(0, frame["wam"]!.GetValue<long>());
        Assert.Equal(string.Empty, Str(frame["pwrs"]));
        Assert.Null(frame["owb"]);
    }

    /// <summary>The finish is the reveal and the win table on one row: the client builds no win table before phase 4.</summary>
    [Fact]
    public void The_finish_frame_carries_the_reveal_and_the_win_table_together()
    {
        var reveal = new SicboSuperReveal(new SicboLastResult(5, 3, 6, 1), [1, 3], [], null, null);
        var wins = new SicboRoundWins([1, 3], new Dictionary<int, long> { [3] = 9_000 }, [Me.PlayerId], new Dictionary<long, SicboPlayerWins>
        {
            [Me.PlayerId] = new(Me.PlayerId, [new SicboGateWin(3, 8_000, 16_000)]),
        });
        var frame = SicboSuperPlayer.Finish(APlayer(new Dictionary<int, long> { [3] = 8_000 }), 4, 1, 2, reveal, wins, []);
        Assert.Equal(4, frame["cs"]!.GetValue<int>());
        Assert.Equal("5,3,6:14:1", Str(frame["dr"]));
        Assert.Equal("3:8000", Str(frame["pbds"]));
        Assert.Equal("3:8000:0", Str(frame["brs"]));
    }

    /// <summary>🔴 The win table holds no <c>pdb</c> and no non-zero <c>typeWin</c>: the client has no threshold (contract §13.6).</summary>
    [Fact]
    public void No_big_win_skin_is_claimed_while_nobody_has_set_its_threshold()
    {
        var wins = new SicboRoundWins([3], new Dictionary<int, long> { [3] = 9_000 }, [Me.PlayerId], new Dictionary<long, SicboPlayerWins>
        {
            [Me.PlayerId] = new(Me.PlayerId, [new SicboGateWin(3, 1_000, 1_000_000)]),
        });
        var frame = SicboSuperPlayer.Won(Me.PlayerId, wins, []);
        Assert.Null(frame["pdb"]);
        Assert.EndsWith(":0", Str(frame["brs"]), StringComparison.Ordinal);
    }

    // ---- the constants the bundle reads -------------------------------------------------------------------------------

    /// <summary>
    /// 🔴 The chat numbers come from CFG:181-187 <c>CHAT_CONFIG</c>, the only one anything reads (ChatPopup3932.js:350,
    /// :355, :377; GameDirector3932.js:66, :68) — NOT from BTBaseConfig3932.js:136-139, which declares 20 and 5 s.
    /// </summary>
    [Fact]
    public void The_chat_numbers_are_the_ones_the_bundle_actually_reads()
    {
        Assert.Equal(TimeSpan.FromSeconds(3), SicboSuperWire.ChatEvery);
        Assert.Equal(14, SicboSuperWire.TotalEmotions);
        Assert.Equal(40, SicboSuperWire.ChatHistoryKept);
        Assert.Equal(20_000, SicboSuperWire.ChatLeastBalance);
    }

    /// <summary>
    /// 🔴 The chat channel is the table's, with NO language suffix: BGS:379-382 <c>isSupportFilterChatByLanguage</c> is
    /// false and GS overrides it nowhere. Rồng Hổ 3919's final class returns true — its "-vi" channel is not this one's.
    /// </summary>
    [Fact]
    public void The_chat_stays_on_the_tables_own_channel()
    {
        Assert.False(SicboSuperWire.ChatHasItsOwnChannel);
        Assert.Equal("presence-3932", SicboSuperWire.RoomChannel);
        Assert.Equal("3932000001", SicboSuperWire.TableId);
        Assert.DoesNotContain("-vi", SicboSuperWire.TableNamespace, StringComparison.Ordinal);
    }

    /// <summary>One table of seven seats, and the display brake GS:140-143 sets at three seconds before the close.</summary>
    [Fact]
    public void The_table_has_seven_seats_and_a_three_second_display_brake()
    {
        Assert.Equal(7, SicboSuperWire.SeatCount);
        Assert.Equal(TimeSpan.FromMilliseconds(3_000), SicboSuperWire.BettingLockedBeforeEnd);
        Assert.Equal(TimeSpan.FromMilliseconds(1_000), SicboSuperWire.PhaseChangeGrace);
    }
}
