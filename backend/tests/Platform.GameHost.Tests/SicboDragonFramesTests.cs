using System.Text.Json.Nodes;
using Games.Sicbo;
using Platform.Protocol.Sicbo.Dragon;
using SicboCommitment = Games.Sicbo.Commitment;
using SicboPaytable = Games.Sicbo.Paytable;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Dragon's frames (<see cref="SicboDragonFrames"/>), each field as its own bundle reads it. Cited from
/// Client/hitclub/assets/: GS = scripts/T412/gameState3998.js, DIR = subgames/ktek_rng_3998/scripts/T410/Director3998.js,
/// GL = …/scripts/T411/GameLayer3998.js, PH = …/scripts/T409/playerHolder3998.js, BB = …/scripts/T409/bettingBox3998.js,
/// HPC = scripts/T414/HelpPopupController3998.js.
/// </summary>
public sealed class SicboDragonFramesTests
{
    private static readonly SicboDragonSeat Me = new(994_158, "Người chơi", "12", 1_250_000);

    private static readonly SicboDragonPaytable Paytable = new(
        [.. Gates.All.Select(gate => SicboVariants.Dragon.Limits.Of(gate.Id))],
        [.. Gates.All.Select(SicboPaytable.ListedReturn)],
        [2, 3, 4],
        "1.0.0",
        [1_000, 5_000]);

    [Fact]
    public void The_wire_joins_the_two_halves_of_the_commitment_as_the_family_hashed_them()
    {
        // The protocol project references no game's rules, so it repeats the separator; this holds the two to each other.
        Assert.Equal(SicboCommitment.Separator, SicboDragonWire.KeySeparator);

        // BTMD5.js:180 copies keyR + key with nothing of its own between them, so the separator rides in the key half: what the
        // player copies is character for character the string the family hashed, keyR + "|" + key.
        const string Key = "b%S;94wj1w@CjUAxp]V8IGl3av[!SD-&ERhte";
        var keyR = SicboCommitment.KeyROf(new Dice(5, 3, 6), bracketed: true);
        Assert.Equal("|" + Key, SicboDragonFrames.WireKey(Key));
        Assert.Equal(keyR + SicboCommitment.Separator + Key, keyR + SicboDragonFrames.WireKey(Key));

        // HistoryPopup3998.js:551-559 splits the one field at 7: the result, then the key the copy button yields whole.
        var history = SicboDragonFrames.HistoryKey(keyR, Key);
        Assert.Equal(keyR + SicboCommitment.Separator + Key, history);
        Assert.Equal(keyR, history[..SicboCommitment.BracketedKeyRLength]);
        Assert.Equal(SicboDragonFrames.WireKey(Key), history[SicboCommitment.BracketedKeyRLength..]);
    }

    private static SicboDragonTable ATable(Action<SicboDragonTableBuilder>? change = null)
    {
        var builder = new SicboDragonTableBuilder();
        change?.Invoke(builder);
        return builder.Build();
    }

    /// <summary>The round number is "#" and seven digits: Center.prefab's matchingInfo still carries the former operator's "#0031768".</summary>
    [Fact]
    public void The_round_number_is_a_hash_and_seven_digits()
    {
        Assert.Equal("#0031768", SicboDragonFrames.GameNumber(31_768));
        Assert.Equal("#0000001", SicboDragonFrames.GameNumber(1));
        Assert.Equal("#12345678", SicboDragonFrames.GameNumber(12_345_678));
    }

    /// <summary>
    /// A seat is four fields in PH's order: PH:124 builds "dn:avatar:mn:eui" for the player's own, playerItem3998.js:71-78
    /// reads them in that order, and PH:357-364 finds the row by field 3 and its wallet in field 2, whole coins.
    /// </summary>
    [Fact]
    public void A_seat_is_the_name_avatar_whole_coins_and_eui()
    {
        Assert.Equal("Người chơi:12:1250000:994158", SicboDragonFrames.Seats([Me]));

        // A separator in a name would shift every field after it: PH would read the wallet as the avatar.
        var sneaky = SicboDragonFrames.Seats([Me with { DisplayName = "a:b,c" }]);
        Assert.Equal("a b c:12:1250000:994158", sneaky);
        Assert.Equal(4, sneaky.Split(':').Length);
    }

    /// <summary>Money per gate goes in hundredths: GL:367 and DIR:348 both multiply by 100.</summary>
    [Fact]
    public void Gate_money_is_written_in_hundredths_and_a_gate_with_nothing_is_left_out()
    {
        Assert.Equal("1:10,3:581009.8", SicboDragonFrames.GateAmounts(new Dictionary<int, long> { [1] = 1_000, [3] = 58_100_980, [7] = 0 }));
        Assert.Equal("994158:200,994159:5", SicboDragonFrames.PlayerAmounts(new Dictionary<long, long> { [994_159] = 500, [994_158] = 20_000 }));
    }

    /// <summary>The result is "d1,d2,d3:total:type" (GL:539-550); the board's history is the types, then ";" and the whole last result (GL:551-559).</summary>
    [Fact]
    public void The_result_and_the_board_are_packed_as_the_panels_read_them()
    {
        var result = new SicboDragonResult(5, 3, 6, 3);
        Assert.Equal("5,3,6:14:3", SicboDragonFrames.Result(result));
        Assert.Equal("3,4,11;5,3,6:14:3", SicboDragonFrames.ResultHistory([3, 4, 11], result));
        Assert.Equal(";", SicboDragonFrames.ResultHistory([], null));
    }

    /// <summary>
    /// 🔴 Before this round's own result is out, the tail of <c>rh</c> is the round BEFORE's: a client that joins mid-round
    /// reads that half alone for the panel beside the board (GL:551-559 splits on ";" and prints "total / type"), and an
    /// empty tail printed "UNDEFINED / UNDEFINED" there. Once the result is shown, the tail is this round's.
    /// </summary>
    [Fact]
    public void The_board_carries_the_last_result_SHOWN_before_this_round_has_one_of_its_own()
    {
        var before = new SicboDragonResult(5, 3, 6, 3);
        var now = new SicboDragonResult(1, 1, 1, 11);

        var betting = SicboDragonFrames.Table(ATable(builder =>
        {
            builder.ResultHistory = [3, 4, 11];
            builder.LastShownResult = before;
        }));
        Assert.Equal("3,4,11;5,3,6:14:3", betting["rh"]!.GetValue<string>());
        Assert.Null(betting["dr"]);

        var shown = SicboDragonFrames.Table(ATable(builder =>
        {
            builder.ResultHistory = [11, 3, 4];
            builder.LastShownResult = now;
            builder.Result = now;
        }));
        Assert.Equal("11,3,4;1,1,1:3:11", shown["rh"]!.GetValue<string>());
        Assert.Equal("1,1,1:3:11", shown["dr"]!.GetValue<string>());

        // A table that has never shown one carries no rh at all: an rh with an empty tail would print "undefined / undefined".
        var first = SicboDragonFrames.Table(ATable(builder => builder.ResultHistory = []));
        Assert.Null(first["rh"]);
    }

    /// <summary>
    /// The paytable the server pushes, because the bundle's rules image prints an empty table: the ceilings in whole coins
    /// (HPC:141-153), the rates as "gate:1:pays" so the popup shows "1:pays" (HPC:155-170), and three single-face groups (BB:102-108).
    /// </summary>
    [Fact]
    public void The_pushed_paytable_spells_the_ceilings_the_rates_and_the_three_single_face_groups()
    {
        var table = SicboDragonFrames.Table(ATable(builder => builder.Paytable = Paytable));
        var limits = table["mxa"]!.GetValue<string>().Split(',');
        var rates = table["gr"]!.GetValue<string>().Split(',');
        Assert.Equal(52, limits.Length);
        Assert.Equal(52, rates.Length);

        // Gate 3 Tài: a fifth of Tài Phú's ceiling, paying 1:2. Gate 12 a specific triple: 2,500,000 and 1:181.
        Assert.Equal("3:200000000", limits[2]);
        Assert.Equal("3:1:2", rates[2]);
        Assert.Equal("12:2500000", limits[11]);
        Assert.Equal("12:1:181", rates[11]);
        Assert.Equal("1:1:2,2:1:3,3:1:4", table["er"]!.GetValue<string>());
        Assert.Equal("1.0.0", table["pov"]!.GetValue<string>());
        Assert.Equal("1000,5000", table["rob"]!.GetValue<string>());
        Assert.Throws<ArgumentException>(() => SicboDragonFrames.SingleFaceRates([2, 3]));
    }

    /// <summary>
    /// 🔴 <c>ps</c> is always written: GS:774 and GS:797 split it with no guard, so a frame without it throws in the client.
    /// The clock is three fields, not one packed string, and the MD5 box is on.
    /// </summary>
    [Fact]
    public void A_table_frame_always_carries_its_seats_its_clock_and_the_md5_switch()
    {
        var empty = SicboDragonFrames.Table(ATable(builder => builder.Seated = []));
        Assert.Equal(string.Empty, empty["ps"]!.GetValue<string>());
        Assert.Equal(1, empty["ek"]!.GetValue<int>());
        Assert.Equal(1, empty["cs"]!.GetValue<int>());
        Assert.Equal(1_700_000_000_000, empty["st"]!.GetValue<long>());
        Assert.Equal(1_700_000_035_000, empty["nt"]!.GetValue<long>());
        Assert.Equal("3998T000001", empty["tableId"]!.GetValue<string>());
        Assert.Equal(12, empty["version"]!.GetValue<long>());
        Assert.Equal("#0031768", empty["gn"]!.GetValue<string>());

        // The standing are worked out as cps − the rows of ps (GL:402-407), so the count is the whole table, seats and all.
        Assert.Equal(140, empty["cps"]!.GetValue<int>());
    }

    /// <summary>🔴 The server never writes <c>le.jps</c> or <c>le.lps</c>: GS:769-795 deletes both and works them out from <c>ps</c>.</summary>
    [Fact]
    public void The_last_event_carries_the_new_bets_and_never_who_came_or_went()
    {
        var table = SicboDragonFrames.Table(ATable(builder =>
            builder.NewBets = [new SicboDragonBets(994_158, new Dictionary<int, long> { [17] = 2_000 })]));
        var last = table["le"]!.AsObject();
        Assert.Null(last["jps"]);
        Assert.Null(last["lps"]);
        var bets = last["lbds"]!.AsArray();
        Assert.Equal("17:20", bets[0]!["994158"]!.GetValue<string>());

        // Nothing happened: no le at all, which the client reads as "no effect to run" (DIR:392).
        Assert.Null(SicboDragonFrames.Table(ATable())["le"]);
    }

    /// <summary>The winning gates are read for the part before any ":" (BB:167-180), and the top bettor of a gate is its name (GL:374-390).</summary>
    [Fact]
    public void The_winning_gates_and_the_top_bettors_are_packed_by_gate()
    {
        var table = SicboDragonFrames.Table(ATable(builder =>
        {
            builder.WinningGates = [2, 3, 36];
            builder.TopBettors = new Dictionary<int, string> { [3] = "Cao thủ", [1] = "Ai:đó" };
        }));
        Assert.Equal("2,3,36", table["gwrs"]!.GetValue<string>());
        Assert.Equal("1:Ai đó,3:Cao thủ", table["tw"]!.GetValue<string>());
    }

    /// <summary>
    /// The commitment: only the hash before the reveal, both halves with it. 🔴 The copy button joins <c>keyR + key</c> with
    /// nothing between (BTMD5.js:180), so the separator rides in <c>key</c> and the copied string is what was hashed.
    /// </summary>
    [Fact]
    public void The_commitment_shows_the_hash_first_and_both_halves_at_the_reveal()
    {
        var hidden = SicboDragonFrames.Table(ATable(builder => builder.Commitment = new SicboDragonCommitment("abc", null, null)));
        Assert.Equal("abc", hidden["md5"]!.GetValue<string>());
        Assert.Null(hidden["keyR"]);
        Assert.Null(hidden["key"]);

        var shown = SicboDragonFrames.Table(ATable(builder => builder.Commitment = new SicboDragonCommitment("abc", "[5-3-6]", "|KEY")));
        Assert.Equal("[5-3-6]", shown["keyR"]!.GetValue<string>());
        Assert.Equal("|KEY", shown["key"]!.GetValue<string>());
        Assert.Equal("[5-3-6]|KEY", shown["keyR"]!.GetValue<string>() + shown["key"]!.GetValue<string>());

        // The history popup cuts the one string at 7 (HistoryPopup3998.js:551-559): the dice are exactly those seven.
        Assert.Equal("[5-3-6]", ("[5-3-6]|KEY")[..7]);
    }

    /// <summary>
    /// A player's frame while it bets: its own stakes in hundredths, their whole-coin total, and the command it answers —
    /// the client waits 3 s for its own command id in this frame (GS:1228-1240).
    /// </summary>
    [Fact]
    public void A_player_frame_answers_its_bet_with_its_stakes_and_its_command()
    {
        var player = SicboDragonFrames.Player(new SicboDragonPlayer
        {
            PlayerId = Me.PlayerId,
            Version = 4,
            GameNumber = 31_768,
            Phase = 1,
            Me = Me,
            Stakes = new Dictionary<int, long> { [3] = 20_000, [17] = 5_000 },
            CommandId = "c-9",
        });
        Assert.Equal("994158", player["eui"]!.GetValue<string>());
        Assert.Equal("#0031768", player["gn"]!.GetValue<string>());
        Assert.Equal(1_250_000, player["mn"]!.GetValue<long>());
        Assert.Equal("3:200,17:50", player["bds"]!.GetValue<string>());

        // No ttbam: this bundle reads none (its own scripts name it nowhere), unlike the Sunwin ones.
        Assert.Null(player["ttbam"]);
        Assert.Equal("c-9", player["commandId"]!.GetValue<string>());
        Assert.Null(player["st"]);

        // The client re-reads its own bds with parseInt (GS:1293-1299): every stake is a multiple of the 1,000-coin chip,
        // so each hundredth is whole and the two readings agree.
        foreach (var gate in player["bds"]!.GetValue<string>().Split(','))
        {
            Assert.DoesNotContain(".", gate, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 🔴 The finish is rendered FROM THE PLAYER'S frame (GS:671-697 → DIR:580-598 → Layout3998.js:133-136 → GL:224-258):
    /// the clock, the dice, the winning gates, the per-gate returns in hundredths, every winner in hundredths, and the
    /// player's own return in WHOLE coins (GL:244-245 shows wam as it comes).
    /// </summary>
    [Fact]
    public void The_finish_frame_is_the_players_own_and_carries_the_whole_result()
    {
        var player = SicboDragonFrames.Player(new SicboDragonPlayer
        {
            PlayerId = Me.PlayerId,
            Version = 9,
            GameNumber = 31_768,
            Phase = 4,
            Me = Me,
            Stakes = new Dictionary<int, long> { [3] = 20_000 },
            PhaseStartsMilliseconds = 1_700_000_050_000,
            PhaseEndMilliseconds = 1_700_000_058_000,
            Result = new SicboDragonResult(5, 3, 6, 3),
            WinningGates = [3, 36],
            GateReturns = new Dictionary<int, long> { [3] = 40_000 },
            TableReturns = new Dictionary<long, long> { [994_158] = 40_000, [994_200] = 6_000 },
            Won = 40_000,
        });
        Assert.Equal(4, player["cs"]!.GetValue<int>());
        Assert.Equal(1_700_000_050_000, player["st"]!.GetValue<long>());
        Assert.Equal(1_700_000_058_000, player["nt"]!.GetValue<long>());
        Assert.Equal("5,3,6:14:3", player["dr"]!.GetValue<string>());
        Assert.Equal("3,36", player["gwrs"]!.GetValue<string>());
        Assert.Equal("3:400", player["brs"]!.GetValue<string>());
        Assert.Equal("994158:400,994200:60", player["pwrs"]!.GetValue<string>());
        Assert.Equal(40_000, player["wam"]!.GetValue<long>());
    }

    /// <summary>
    /// The player's <c>gn</c> must be the table's to the character: GS:547-549, GS:683-685 drop a private frame whose
    /// <c>gn</c> differs, so a player would sit through a round seeing nothing of its own.
    /// </summary>
    [Fact]
    public void The_player_and_the_table_name_the_round_the_same_way()
    {
        var table = SicboDragonFrames.Table(ATable());
        var player = SicboDragonFrames.Player(new SicboDragonPlayer
        {
            PlayerId = Me.PlayerId,
            Version = 1,
            GameNumber = 31_768,
            Phase = 1,
            Me = Me,
        });
        Assert.Equal(table["gn"]!.GetValue<string>(), player["gn"]!.GetValue<string>());
    }

    /// <summary>A builder, so each test names only the fields it is about.</summary>
    private sealed class SicboDragonTableBuilder
    {
        public IReadOnlyList<SicboDragonSeat> Seated { get; set; } = [Me];

        public SicboDragonPaytable? Paytable { get; set; }

        public SicboDragonCommitment? Commitment { get; set; }

        public IReadOnlyList<SicboDragonBets>? NewBets { get; set; }

        public IReadOnlyList<int>? WinningGates { get; set; }

        public IReadOnlyDictionary<int, string>? TopBettors { get; set; }

        public IReadOnlyList<int>? ResultHistory { get; set; }

        public SicboDragonResult? LastShownResult { get; set; }

        public SicboDragonResult? Result { get; set; }

        public SicboDragonTable Build() => new()
        {
            TableId = SicboDragonWire.TableId(1),
            Version = 12,
            GameNumber = 31_768,
            Phase = 1,
            PhaseStartsMilliseconds = 1_700_000_000_000,
            PhaseEndMilliseconds = 1_700_000_035_000,
            Seated = Seated,
            PlayerCount = 140,
            Paytable = Paytable,
            Commitment = Commitment,
            NewBets = NewBets,
            WinningGates = WinningGates,
            TopBettors = TopBettors,
            ResultHistory = ResultHistory,
            LastShownResult = LastShownResult,
            Result = Result,
        };
    }
}
