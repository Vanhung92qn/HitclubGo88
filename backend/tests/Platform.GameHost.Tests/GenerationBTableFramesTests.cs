using System.Text.Json.Nodes;
using Games.SamLoc;
using Games.TienLen;
using Platform.GameHost.Realtime;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol.Poker;
using Platform.Protocol.SamLoc;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;

namespace Platform.GameHost.Tests;

/// <summary>
/// The card tables' frames on the generation-B wire (docs/cong/go88/HOP-DONG-BAN-CHOI.md §2-§4, §9.1), beside Sunwin's of the same
/// table, character for character: what the generation-B client needs — <c>As</c>, <c>pi</c> and <c>a:""</c> on every row, <c>gS</c> 4
/// for a round on, <c>re:true</c>, words shown at index 2 = 2, <c>dn</c> on a chat line, the payer of a chop — and Sunwin's frames
/// without any of it. The table of gids: the client's 2 is Sâm 2002, never Sunwin's 2.
/// </summary>
public sealed class GenerationBTableFramesTests
{
    private static readonly TableSnapshot Table = new(
        Stake: 1_000,
        TablePhase.Playing,
        Seats: 2,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, Seat: 0, "p1", 500_000, IsOwner: true, "/a/03.png", IsReady: false, Dealt: true),
            new TableSeat(1002, Seat: 1, "p2", 300_000, IsOwner: false, "/a/07.png", IsReady: true),
        ]);

    [Fact]
    public void A_snapshot_that_names_no_wire_is_drawn_as_sunwins()
    {
        Assert.Equal(TableWireKind.Sunwin, Table.Wire);
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":3,"rmT":0,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"/a/03.png","r":false},{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"/a/07.png","r":true}]}]""",
            TableFrames.Snapshot(Table).ToJsonString());
    }

    [Fact]
    public void On_the_generation_b_wire_every_row_carries_As_pi_and_an_empty_avatar_and_a_running_round_is_gS_4()
    {
        Assert.Equal(
            """[5,{"cmd":202,"b":1000,"gS":4,"rmT":0,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"p1","m":500000,"C":true,"a":"","r":false,"As":{},"pi":true},{"uid":"1002","sit":1,"dn":"p2","m":300000,"C":false,"a":"","r":true,"As":{},"pi":false}]}]""",
            TableFrames.Snapshot(Table with { Wire = TableWireKind.GenerationB }).ToJsonString());

        // A waiting table is 1 on both wires; a game's own number other than the coarse one is the game's (Sâm's 3 while it asks).
        Assert.Equal(1L, (long)TableFrames.Snapshot(Table with { Phase = TablePhase.Waiting, Wire = TableWireKind.GenerationB })[1]!["gS"]!);
        Assert.Equal(7L, (long)TableFrames.Snapshot(Table with { Wire = TableWireKind.GenerationB }, gameState: 7, extras: null)[1]!["gS"]!);
    }

    [Fact]
    public void A_resume_is_marked_true_on_the_generation_b_wire_and_1_on_sunwins()
    {
        Assert.Equal("1", TableFrames.ResumeMark(Table).ToJsonString());
        Assert.Equal("true", TableFrames.ResumeMark(Table with { Wire = TableWireKind.GenerationB }).ToJsonString());
    }

    [Fact]
    public void A_seat_taken_with_words_is_shown_at_index_2_2_on_the_generation_b_wire_only()
    {
        Assert.Equal("""[4,true,0,0,0,"words"]""", TableFrames.SeatTaken("words").ToJsonString());
        Assert.Equal("""[4,true,0,0,0,"words"]""", TableFrames.SeatTaken("words", TableWireKind.Sunwin).ToJsonString());
        Assert.Equal("""[4,true,2,0,0,"words"]""", TableFrames.SeatTaken("words", TableWireKind.GenerationB).ToJsonString());
    }

    [Fact]
    public void A_chat_line_names_its_writer_on_the_generation_b_wire_only()
    {
        Assert.Equal("""[5,{"cmd":102,"uid":"1001","mgs":"hi"}]""", TableFrames.Chat(1001, "hi", "p1", TableWireKind.Sunwin).ToJsonString());
        Assert.Equal("""[5,{"cmd":102,"uid":"1001","mgs":"hi","dn":"p1"}]""", TableFrames.Chat(1001, "hi", "p1", TableWireKind.GenerationB).ToJsonString());
    }

    [Fact]
    public void The_stakes_of_a_new_table_are_listed_ascending_and_an_empty_list_is_still_a_list()
    {
        Assert.Equal("""[5,{"cmd":311,"b":[100,500,1000]}]""", TableFrames.StakesToCreate([100, 500, 1_000]).ToJsonString());
        Assert.Equal("""[5,{"cmd":311,"b":[]}]""", TableFrames.StakesToCreate([]).ToJsonString());
        Assert.Throws<ArgumentException>(() => TableFrames.StakesToCreate([500, 100]));
        Assert.Throws<ArgumentException>(() => TableFrames.StakesToCreate([100, 100]));
        Assert.Throws<ArgumentException>(() => TableFrames.StakesToCreate([0]));
    }

    [Fact]
    public void A_chop_names_who_pays_it_and_how_much_on_the_generation_b_wire_and_sunwins_703_is_as_it_was()
    {
        int[] quads = [24, 25, 26, 27];
        var sunwin = SamLocFrames.Played(1002, quads, 1001, 20_000, choppedPlayerId: 1001, TableWireKind.Sunwin);
        Assert.Equal(SamLocFrames.Played(1002, quads, 1001, 20_000).ToJsonString(), sunwin.ToJsonString());
        var sunwinPlay = (JsonObject)sunwin[1]!["fP"]!;
        Assert.Equal(20_000L, (long)sunwinPlay["mX"]!);
        Assert.False(sunwinPlay.ContainsKey("puid") || sunwinPlay.ContainsKey("lm"));

        // The generation-B 703: Sunwin's, and who pays the chop — the seat chopped — with what it loses.
        var genB = SamLocFrames.Played(1002, quads, 1001, 20_000, choppedPlayerId: 1001, TableWireKind.GenerationB);
        var genBPlay = (JsonObject)genB[1]!["fP"]!;
        Assert.Equal(("1001", -20_000L), ((string)genBPlay["puid"]!, (long)genBPlay["lm"]!));
        genBPlay.Remove("puid");
        genBPlay.Remove("lm");
        Assert.Equal(sunwin.ToJsonString(), genB.ToJsonString());

        // No chop, no payer; a chop with nobody to pay it, or paid by its own chopper, is no frame.
        var plain = (JsonObject)SamLocFrames.Played(1002, quads, 1001, chopAmount: null, choppedPlayerId: null, TableWireKind.GenerationB)[1]!["fP"]!;
        Assert.False(plain.ContainsKey("mX") || plain.ContainsKey("puid") || plain.ContainsKey("lm"));
        Assert.Throws<ArgumentNullException>(() => SamLocFrames.Played(1002, quads, 1001, 20_000, choppedPlayerId: null, TableWireKind.GenerationB));
        Assert.Throws<ArgumentException>(() => SamLocFrames.Played(1002, quads, 1001, 20_000, choppedPlayerId: 1002, TableWireKind.GenerationB));
    }

    [Fact]
    public void The_generation_b_wire_names_sam_2002_by_the_clients_2_and_never_takes_2_for_sunwins_sam()
    {
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(TableWireKind.GenerationB, genB.Kind);
        Assert.Equal(SamLocVariants.PairStraightsGameId, genB.CanonicalOf(2));
        Assert.Null(genB.CanonicalOf(SamLocVariants.PairStraightsGameId));
        Assert.Equal(2, genB.ClientOf(SamLocVariants.PairStraightsGameId));
        Assert.Null(genB.ClientOf(SamLocVariants.FoursOnlyGameId));
        Assert.Null(genB.CanonicalOf(0));
        Assert.Null(genB.CanonicalOf(long.MaxValue));

        // Sunwin's: every game by its own id; 2002 is no game of its wire.
        var sunwin = SocketDialects.SunwinTables;
        Assert.Equal(TableWireKind.Sunwin, sunwin.Kind);
        Assert.All(sunwin.Games, game => Assert.Equal(game.ClientGameId, game.GameId));
        Assert.Equal(SamLocVariants.FoursOnlyGameId, sunwin.CanonicalOf(2));
        Assert.Null(sunwin.CanonicalOf(SamLocVariants.PairStraightsGameId));
        Assert.Null(sunwin.ClientOf(SamLocVariants.PairStraightsGameId));
    }

    [Fact]
    public void A_tien_len_251_says_the_next_seat_is_to_act_and_a_chop_names_who_pays_it_on_the_generation_b_wire_and_sunwins_is_as_it_was()
    {
        int[] nines = [24, 25, 26, 27];

        // Sunwin's 251s, byte for byte as before: no pS on tP, no payer on a chop.
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":1,"dCs":[24,25,26,27],"mX":20000},"tP":{"uid":"1001"}}]""",
            TienLenFrames.Played(1002, nines, 1001, 20_000, choppedPlayerId: 1001, TableWireKind.Sunwin).ToJsonString());
        Assert.Equal(TienLenFrames.Played(1002, nines, 1001, 20_000).ToJsonString(), TienLenFrames.Played(1002, nines, 1001, 20_000, 1001, TableWireKind.Sunwin).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1001"}}]""",
            TienLenFrames.Passed(1002, 1001, TableWireKind.Sunwin).ToJsonString());
        Assert.Equal(TienLenFrames.Passed(1002, 1001).ToJsonString(), TienLenFrames.Passed(1002, 1001, TableWireKind.Sunwin).ToJsonString());

        // The generation-B 251s (TLDLController.ts:585-597 at Go88): tP.pS 3; a chop names its payer, the seat chopped, and its loss.
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":1,"dCs":[24,25,26,27],"mX":20000,"puid":"1001","lm":-20000},"tP":{"uid":"1001","pS":3}}]""",
            TienLenFrames.Played(1002, nines, 1001, 20_000, choppedPlayerId: 1001, TableWireKind.GenerationB).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":1,"dCs":[24,25,26,27]},"tP":{"uid":"1001","pS":3}}]""",
            TienLenFrames.Played(1002, nines, 1001, chopAmount: null, choppedPlayerId: null, TableWireKind.GenerationB).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":2},"tP":{"uid":"1001","pS":3}}]""",
            TienLenFrames.Passed(1002, 1001, TableWireKind.GenerationB).ToJsonString());

        // A chop with nobody to pay it, or paid by its own chopper, is no frame.
        Assert.Throws<ArgumentNullException>(() => TienLenFrames.Played(1002, nines, 1001, 20_000, choppedPlayerId: null, TableWireKind.GenerationB));
        Assert.Throws<ArgumentException>(() => TienLenFrames.Played(1002, nines, 1001, 20_000, choppedPlayerId: 1002, TableWireKind.GenerationB));
    }

    [Fact]
    public void The_generation_b_wire_names_dem_la_2001_by_the_clients_1_and_mien_nam_3001_by_its_11_and_never_takes_1_for_sunwins_tien_len()
    {
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(TienLenVariants.HeavyBombsGameId, genB.CanonicalOf(TienLenWire.GameId));
        Assert.Null(genB.CanonicalOf(TienLenVariants.HeavyBombsGameId));
        Assert.Equal(TienLenWire.GameId, genB.ClientOf(TienLenVariants.HeavyBombsGameId));
        Assert.Null(genB.ClientOf(TienLenVariants.LightBombsGameId));

        // Miền Nam: the client's 11 (TLMN = 11, T642/MessageCardGameHandler.ts:91 at Go88) both ways.
        Assert.Equal(11, StakeMultiplesWire.GameId);
        Assert.Equal(TienLenVariants.StakeMultiplesGameId, genB.CanonicalOf(StakeMultiplesWire.GameId));
        Assert.Equal(StakeMultiplesWire.GameId, genB.ClientOf(TienLenVariants.StakeMultiplesGameId));
        Assert.Null(genB.CanonicalOf(TienLenVariants.StakeMultiplesGameId));

        // Sunwin's: its Tiến Lên under 1; 2001 and 3001 are no games of its wire, nor 11.
        var sunwin = SocketDialects.SunwinTables;
        Assert.Equal(TienLenVariants.LightBombsGameId, sunwin.CanonicalOf(TienLenWire.GameId));
        Assert.Null(sunwin.ClientOf(TienLenVariants.HeavyBombsGameId));
        Assert.Null(sunwin.ClientOf(TienLenVariants.StakeMultiplesGameId));
        Assert.Null(sunwin.CanonicalOf(StakeMultiplesWire.GameId));
    }

    [Fact]
    public void The_generation_b_wire_names_poker_6_by_the_clients_6_whose_rules_are_sunwins()
    {
        // Poker's pictures and Sunwin's rules match (docs/cong/SO-LUAT-NHOM-A.md §15): the client's 6 (GAME.POKER, MessageCardGameHandler.ts:86
        // at Go88) is the canonical 6 both ways — the same game as Sunwin's 6, on its own wire.
        var genB = SocketDialects.SimmsJsonTables;
        Assert.Equal(PokerWire.GameId, genB.CanonicalOf(6));
        Assert.Equal(6, genB.ClientOf(PokerWire.GameId));
        Assert.Equal(6, PokerWire.GameId);
        Assert.Equal(PokerWire.GameId, SocketDialects.SunwinTables.CanonicalOf(6));
    }

    [Fact]
    public void A_table_of_gids_takes_no_gid_or_game_twice()
    {
        Assert.Throws<ArgumentException>(() => new TableWireTable(TableWireKind.GenerationB, [new(2, 2002), new(2, 2001)]));
        Assert.Throws<ArgumentException>(() => new TableWireTable(TableWireKind.GenerationB, [new(1, 2002), new(2, 2002)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TableWireTable(TableWireKind.GenerationB, [new(0, 2002)]));
    }

    [Fact]
    public void The_card_socket_of_a_generation_b_host_with_tables_is_its_slots_path_and_never_follows_a_server_id()
    {
        var withTables = new SimmsJsonSocketDialect(cardSlot: 2, SocketDialects.SimmsJsonTables);
        Assert.Equal(2, withTables.SlotOf("card"));
        Assert.Null(withTables.SlotOf("mini"));
        Assert.Null(SimmsJsonSocketDialect.Instance.SlotOf("card"));
        Assert.False(withTables.FollowsServerId);
        Assert.False(withTables.TellsNotices);
        Assert.True(SunwinSocketDialect.Instance.FollowsServerId);
        Assert.True(SunwinSocketDialect.Instance.TellsNotices);
    }
}
