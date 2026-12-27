using System.Text.Json.Nodes;
using Games.BauCua;
using Games.BauCua.Mini;
using Platform.Protocol.BauCua.Mini;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Mini's frames (4012, the Ktek bundle <c>ktmn_5998</c>; docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md): every name the
/// client reads, character for character, and the cell↔gate table written out here apart from the code under test — from the
/// three sources of the contract §5 that agree, not from the fourth that is dead.
/// </summary>
public sealed class BauCuaMiniFramesTests
{
    /// <summary>
    /// The client's cells 1 to 6 as the family's animals, written from the prefab's <c>symbolArray</c> and <c>IconFrames</c>
    /// (objects 403 and 492 of <c>_frompack/c98e5dbb/baucua.prefab</c>) and from the history's own words (HIS:250-268): Bầu,
    /// Cua, Tôm, Cá, Gà, Nai. Index 0 is unused, so a cell indexes it straight.
    /// </summary>
    private static readonly Animal?[] AnimalOfCell =
        [null, Animal.Gourd, Animal.Crab, Animal.Shrimp, Animal.Fish, Animal.Rooster, Animal.Deer];

    /// <summary>The names <c>history/getUserHistory</c> gives, by cell (HIS:250-268); index 0 unused.</summary>
    private static readonly string?[] NameOfCell = [null, "BAU", "CUA", "TOM", "CA", "GA", "NAI"];

    private static readonly BauCuaMiniCellBets[] EmptyBoard =
        [.. Enumerable.Repeat(new BauCuaMiniCellBets(0, 0), BauCuaMiniWire.Gates)];

    private static readonly long[] NoBets = new long[BauCuaMiniWire.Gates];

    [Fact]
    public void The_cell_table_is_the_clients_board_both_ways()
    {
        for (var cell = 1; cell <= BauCuaMiniWire.Gates; cell++)
        {
            Assert.Equal((int)AnimalOfCell[cell]!.Value, BauCuaMiniGates.GateOf(cell));
            Assert.Equal(cell, BauCuaMiniGates.CellOf((int)AnimalOfCell[cell]!.Value));
            Assert.Equal(NameOfCell[cell], BauCuaMiniGates.NameOfGate((int)AnimalOfCell[cell]!.Value));
            Assert.Equal(cell, BauCuaMiniGates.CellOfName[NameOfCell[cell]!]);
            Assert.True(BauCuaMiniGates.IsCell(cell));
        }

        Assert.Equal([1, 2, 3, 4, 5, 6], BauCuaMiniGates.Cells);
        Assert.False(BauCuaMiniGates.IsCell(0));
        Assert.False(BauCuaMiniGates.IsCell(BauCuaMiniWire.Gates + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniGates.GateOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniGates.CellOf(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniGates.CellOf(BauCuaMiniWire.Gates));
    }

    /// <summary>Six cells, six gates, nothing shared and nothing left over — a swap of two rows would show here.</summary>
    [Fact]
    public void Every_gate_has_exactly_one_cell()
    {
        var cells = BauCuaMiniGates.Cells.Select(BauCuaMiniGates.GateOf).ToArray();
        Assert.Equal(BauCuaMiniWire.Gates, cells.Distinct().Count());
        Assert.Equal(Enumerable.Range(0, BauCuaMiniWire.Gates), cells.Order());
        Assert.Equal(Gates.Count, BauCuaMiniWire.Gates);
    }

    [Fact]
    public void The_board_names_every_cell_with_its_coins_and_its_people()
    {
        var board = new BauCuaMiniCellBets[]
        {
            new(0, 0), new(1_000, 1), new(0, 0), new(250_000, 3), new(0, 0), new(5_000, 2),
        };
        Assert.Equal("1:0:0,2:1000:1,3:0:0,4:250000:3,5:0:0,6:5000:2", BauCuaMiniFrames.TableBets(board));
        Assert.Equal("1:0:0,2:0:0,3:0:0,4:0:0,5:0:0,6:0:0", BauCuaMiniFrames.TableBets(EmptyBoard));
        Assert.Throws<ArgumentException>(() => BauCuaMiniFrames.TableBets([new(0, 0)]));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => BauCuaMiniFrames.TableBets([new(-1, 0), new(0, 0), new(0, 0), new(0, 0), new(0, 0), new(0, 0)]));
    }

    [Fact]
    public void A_players_cells_carry_coins_alone()
    {
        Assert.Equal("1:0,2:2000,3:0,4:0,5:0,6:10000", BauCuaMiniFrames.PlayerBets([0, 2_000, 0, 0, 0, 10_000]));
        Assert.Equal("1:0,2:0,3:0,4:0,5:0,6:0", BauCuaMiniFrames.PlayerBets(NoBets));
        Assert.Throws<ArgumentException>(() => BauCuaMiniFrames.PlayerBets([0, 0, 0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniFrames.PlayerBets([-1, 0, 0, 0, 0, 0]));
    }

    [Fact]
    public void The_dice_are_three_cells_joined_by_a_comma()
    {
        Assert.Equal("1,1,6", BauCuaMiniFrames.Dice([1, 1, 6]));
        Assert.Equal(3, BauCuaMiniGates.DiceInARound);
        Assert.Throws<ArgumentException>(() => BauCuaMiniFrames.Dice([1, 2]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniFrames.Dice([0, 1, 2]));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniFrames.Dice([1, 2, 7]));
    }

    [Fact]
    public void The_chips_are_the_clients_ten_joined_by_a_comma()
    {
        // CFG:20-25, character for character: the client compares the string it is sent with this one.
        Assert.Equal(
            "1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,50000000",
            BauCuaMiniFrames.Chips(BauCuaMiniWire.Chips));
    }

    /// <summary>
    /// DIR:171-180 reads <c>le.nt</c> whether or not the frame answers a reconnection: a table frame without <c>le</c> throws
    /// inside the client, and one whose <c>le</c> disagrees with the top level restarts the round on the wrong clock.
    /// </summary>
    [Fact]
    public void Every_table_frame_carries_an_le_that_repeats_the_round_and_its_clock()
    {
        foreach (var phase in Phases)
        {
            var json = BauCuaMiniFrames.Table(Round(phase));
            var le = Assert.IsType<JsonObject>(json["le"]);
            Assert.Equal(json["st"]!.GetValue<long>(), le["st"]!.GetValue<long>());
            Assert.Equal(json["nt"]!.GetValue<long>(), le["nt"]!.GetValue<long>());
            Assert.Equal(json["gn"]!.GetValue<string>(), le["gn"]!.GetValue<string>());
            Assert.Equal(["st", "nt", "gn"], le.Select(field => field.Key));
        }
    }

    [Fact]
    public void A_table_frame_carries_the_names_the_client_reads_and_no_others()
    {
        var json = BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseBetting));
        Assert.Equal(["cs", "version", "csi", "gn", "st", "nt", "svt", "rob", "bds", "le"], json.Select(field => field.Key));
        Assert.Equal("bt", json["cs"]!.GetValue<string>());
        Assert.Equal(7L, json["version"]!.GetValue<long>());
        Assert.Equal(41L, json["csi"]!.GetValue<long>());
        Assert.Equal("#900", json["gn"]!.GetValue<string>());
        Assert.Equal(1_000L, json["st"]!.GetValue<long>());
        Assert.Equal(21_000L, json["nt"]!.GetValue<long>());
        Assert.Equal(1_500L, json["svt"]!.GetValue<long>());
    }

    [Fact]
    public void The_dice_the_pop_and_the_maintenance_board_are_told_only_when_there_are_some()
    {
        var running = BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseBetting));
        Assert.False(running.ContainsKey("dr"));
        Assert.False(running.ContainsKey("jpwin"));
        Assert.False(running.ContainsKey("gmt"));

        var shown = BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseShowResult) with { Dice = [2, 2, 5] });
        Assert.Equal("2,2,5", shown["dr"]!.GetValue<string>());

        var over = BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseFinish) with
        {
            Dice = [2, 2, 5],
            Maintenance = true,
            Pop = new BauCuaMiniPop("Tư Mập", 12_345_000, 42),
        });
        Assert.True(over["gmt"]!.GetValue<bool>());
        Assert.Equal("DAILOC|12345000|Tư Mập|42", over["jpwin"]!.GetValue<string>());
    }

    /// <summary>
    /// MAIN:754-768 reads the third field as the name and the fourth as the lucky number: a name holding "|" would shift both,
    /// so the separators come out of it.
    /// </summary>
    [Fact]
    public void A_name_cannot_shift_the_fields_after_it()
    {
        var pop = BauCuaMiniFrames.Pop(new BauCuaMiniPop("a|b,c:d", 1, 7));
        Assert.Equal("DAILOC|1|abcd|7", pop);
        Assert.Equal(4, pop.Split('|').Length);
        Assert.Equal("abcd", pop.Split('|')[2]);
        Assert.Equal("7", pop.Split('|')[3]);
    }

    [Fact]
    public void A_lucky_number_runs_to_six_digits()
    {
        Assert.Equal("0|0", BauCuaMiniFrames.Win(new BauCuaMiniWin(0, 0)));
        Assert.Equal("5|999999", BauCuaMiniFrames.Win(new BauCuaMiniWin(5, BauCuaMiniWire.MostLuckyNumber)));
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniFrames.Win(new BauCuaMiniWin(5, -1)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => BauCuaMiniFrames.Win(new BauCuaMiniWin(5, BauCuaMiniWire.MostLuckyNumber + 1)));
    }

    /// <summary>
    /// DIR:136-159 reads a pushed player frame out of <c>le</c> and DIR:245-260 reads a resumed one off the top level: the
    /// same fields must be in both, or one of the two paths draws nothing.
    /// </summary>
    [Fact]
    public void A_player_frame_says_the_same_thing_twice()
    {
        var json = BauCuaMiniFrames.Player(new BauCuaMiniPlayerFrame(
            BauCuaMiniWire.PhaseFinish,
            Version: 11,
            Round: 900,
            EndsAt: 30_000,
            ServerTime: 24_000,
            Returned: [0, 2_000, 0, 0, 0, 0],
            Won: 6_000,
            Pop: new BauCuaMiniWin(12_345_000, 42)));

        var le = Assert.IsType<JsonObject>(json["le"]);
        Assert.Equal(["nt", "svt", "brs", "wam", "jpdliw", "jpdlam"], le.Select(field => field.Key));
        foreach (var field in le)
        {
            Assert.Equal(field.Value!.ToJsonString(), json[field.Key]!.ToJsonString());
        }

        Assert.Equal("1:0,2:2000,3:0,4:0,5:0,6:0", le["brs"]!.GetValue<string>());
        Assert.Equal(6_000L, le["wam"]!.GetValue<long>());
        Assert.True(le["jpdliw"]!.GetValue<bool>());
        Assert.Equal("12345000|42", le["jpdlam"]!.GetValue<string>());
        Assert.Equal("f", json["cs"]!.GetValue<string>());
        Assert.Equal(11L, json["version"]!.GetValue<long>());
        Assert.Equal("#900", json["gn"]!.GetValue<string>());
    }

    /// <summary>
    /// GS:412-420 fills <c>le.bds</c> from the top level and DIR:138-141 reads any frame carrying <c>bds</c> as a bet that went
    /// through: a frame that told both the bets and the return would draw the finished round as a live one.
    /// </summary>
    [Fact]
    public void What_a_round_returned_never_travels_with_the_bets()
    {
        var running = BauCuaMiniFrames.Player(Bet([0, 2_000, 0, 0, 0, 0]));
        Assert.Equal("1:0,2:2000,3:0,4:0,5:0,6:0", running["bds"]!.GetValue<string>());
        Assert.False(running.ContainsKey("brs"));
        Assert.False(running.ContainsKey("wam"));

        Assert.Throws<ArgumentException>(() => BauCuaMiniFrames.Player(Bet(NoBets) with { Won = 1 }));
        Assert.Throws<ArgumentException>(() => BauCuaMiniFrames.Player(Bet(NoBets) with { Returned = NoBets }));
        Assert.Throws<ArgumentException>(
            () => BauCuaMiniFrames.Player(Bet(NoBets) with { Pop = new BauCuaMiniWin(1, 1) }));
    }

    /// <summary>A player who holds nothing says so by sending no <c>bds</c>, not by sending six zeros.</summary>
    [Fact]
    public void A_frame_that_tells_nothing_tells_only_the_clock()
    {
        var json = BauCuaMiniFrames.Player(Bet(null));
        Assert.Equal(["cs", "version", "gn", "nt", "svt", "le"], json.Select(field => field.Key));
        Assert.Equal(["nt", "svt"], Assert.IsType<JsonObject>(json["le"]).Select(field => field.Key));
    }

    /// <summary>GS:390-425 reads a pushed state out of <c>data[serviceId].data</c>: two levels, not one and not three.</summary>
    [Fact]
    public void A_pushed_state_is_nested_twice_under_the_service_id()
    {
        var json = BauCuaMiniFrames.Pushed(BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseBetting)));
        Assert.Equal(["5998"], json.Select(field => field.Key));
        var inner = Assert.IsType<JsonObject>(json["5998"]);
        Assert.Equal(["data"], inner.Select(field => field.Key));
        Assert.Equal("bt", inner["data"]!["cs"]!.GetValue<string>());
    }

    /// <summary>GS:823-830 looks for the command it sent inside <c>data[serviceId].data.commandId</c>.</summary>
    [Fact]
    public void An_answer_names_the_command_inside_the_frame()
    {
        var json = BauCuaMiniFrames.Answer(BauCuaMiniFrames.Player(Bet([1_000, 0, 0, 0, 0, 0])), "c-7");
        Assert.Equal("c-7", json["5998"]!["data"]!["commandId"]!.GetValue<string>());
    }

    /// <summary>GS:309-320 reads the join's answer out of <c>data[key]</c>: one level, unlike every state after it.</summary>
    [Fact]
    public void The_joins_answer_is_nested_once_and_holds_both_frames()
    {
        var table = BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseBetting));
        var player = BauCuaMiniFrames.Player(Bet([1_000, 0, 0, 0, 0, 0]));
        var json = BauCuaMiniFrames.JoinGameResult("90210", table, player, "b|1", 51_234_567, "c-1");

        Assert.Equal(["5998", "extendData", "jackpot", "90210", "commandId"], json.Select(field => field.Key));
        Assert.Equal("bt", json["5998"]!["cs"]!.GetValue<string>());
        Assert.Equal("1:1000,2:0,3:0,4:0,5:0,6:0", json["90210"]!["bds"]!.GetValue<string>());
        Assert.Equal("b1", json["extendData"]!["gv"]!.GetValue<string>());
        Assert.Equal(51_234_567L, json["jackpot"]!["5998-JP-DAILOC"]!.GetValue<long>());
        Assert.Equal("c-1", json["commandId"]!.GetValue<string>());

        // A frame goes into one answer and no other: JsonObject keeps the parent it was given.
        var alone = BauCuaMiniFrames.JoinGameResult(
            "90210",
            BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseBetting)),
            player: null,
            "b",
            0,
            commandId: null);
        Assert.Equal(["5998", "extendData", "jackpot"], alone.Select(field => field.Key));
        Assert.Throws<ArgumentException>(() => BauCuaMiniFrames.JoinGameResult(
            "5998",
            BauCuaMiniFrames.Table(Round(BauCuaMiniWire.PhaseBetting)),
            BauCuaMiniFrames.Player(Bet(NoBets)),
            "b",
            0,
            null));
    }

    /// <summary>
    /// GS <c>_emitJackpotUpdate</c> floors both keys on their way in and MAIN:740-746 draws the first alone. The game keeps no
    /// second pool (the lead, 2026-12-27), so the second key is told as 0 — told, because a number the client does not get is a
    /// number it keeps from the frame before.
    /// </summary>
    [Fact]
    public void Both_pool_keys_are_always_told_and_the_second_is_zero()
    {
        var json = BauCuaMiniFrames.Jackpot(51_234_567);
        Assert.Equal(["5998-JP-DAILOC", "5998-JP-DAICAT"], json.Select(field => field.Key));
        Assert.Equal(51_234_567L, json["5998-JP-DAILOC"]!.GetValue<long>());
        Assert.Equal(0L, json["5998-JP-DAICAT"]!.GetValue<long>());
        Assert.Throws<ArgumentOutOfRangeException>(() => BauCuaMiniFrames.Jackpot(-1));
    }

    [Fact]
    public void A_chat_line_names_its_group_and_its_writer()
    {
        var json = BauCuaMiniFrames.Chat("90210", "Tư Mập", "ăn con cua");
        Assert.Equal("90210", json["sender"]!.GetValue<string>());
        Assert.Equal("Tư Mập", json["senderName"]!.GetValue<string>());
        Assert.Equal("ăn con cua", json["content"]!.GetValue<string>());
        Assert.Equal("5998", json["groupId"]!.GetValue<string>());
        Assert.Equal("5998", json["chatServiceId"]!.GetValue<string>());
    }

    /// <summary>
    /// The names of this wire, character for character — the client reads them by their spelling, and a lower-cased one reads
    /// as undefined without a word of complaint (CLAUDE.md §2).
    /// </summary>
    [Fact]
    public void The_wires_own_names_are_the_clients()
    {
        Assert.Equal("5998", BauCuaMiniWire.ServiceId);
        Assert.Equal("ktmn_5998", BauCuaMiniWire.LobbyGameId);
        Assert.Equal("presence-5998", BauCuaMiniWire.Channel);
        Assert.Equal("action/5998/getTopWinnersInfo", BauCuaMiniWire.TopWinnersPath);
        Assert.Equal("client-bettingX2-request", BauCuaMiniWire.BetX2);
        Assert.Equal("client-join-game-result", BauCuaMiniWire.JoinGameResult);
        Assert.Equal("state-updated", BauCuaMiniWire.StateUpdated);
        Assert.Equal("error-pushed", BauCuaMiniWire.Error);
        Assert.Equal(["sg", "bt", "ebt", "sr", "f"], Phases);
        Assert.Equal("5998-JP-DAILOC", BauCuaMiniWire.JackpotKey);
        Assert.Equal("5998-JP-DAICAT", BauCuaMiniWire.SecondJackpotKey);
        Assert.Equal((short)4012, BauCuaMiniWire.GameId);

        // The gid and the pop's gate live once in each layer, because neither project sees the other: here they are read together.
        Assert.Equal(BauCuaMiniGame.GameId, BauCuaMiniWire.GameId);
        Assert.Equal(BauCuaMiniGame.JackpotGate, BauCuaMiniWire.JackpotGate);
        Assert.Equal(BauCuaMiniTickets.Most, BauCuaMiniWire.MostLuckyNumber);
        Assert.Equal(1_000L, BauCuaMiniWire.LeastStake);
        Assert.Equal(1_000_000_000L, BauCuaMiniWire.MostPerRound);
        Assert.Equal(0, BauCuaMiniWire.JackpotGate);
    }

    private static readonly string[] Phases =
    [
        BauCuaMiniWire.PhaseStart,
        BauCuaMiniWire.PhaseBetting,
        BauCuaMiniWire.PhaseEndBetting,
        BauCuaMiniWire.PhaseShowResult,
        BauCuaMiniWire.PhaseFinish,
    ];

    private static BauCuaMiniTableFrame Round(string phase) => new(
        phase,
        Version: 7,
        StateIndex: 41,
        Round: 900,
        StartsAt: 1_000,
        EndsAt: 21_000,
        ServerTime: 1_500,
        Bets: EmptyBoard);

    private static BauCuaMiniPlayerFrame Bet(IReadOnlyList<long>? cells) => new(
        BauCuaMiniWire.PhaseBetting,
        Version: 3,
        Round: 900,
        EndsAt: 21_000,
        ServerTime: 1_500,
        Bets: cells);
}
