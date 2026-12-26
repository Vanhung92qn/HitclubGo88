using System.Text;
using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.House;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.SevenGates;

namespace Platform.GameHost.Tests;

/// <summary>
/// The generation-B Xóc Đĩa's frames (docs/cong/go88/HOP-DONG-XOC-DIA.md §4–§11): every name the Hitclub and Go88 client reads,
/// character for character in JSON — the only codec of that wire. The expected text is written out from the contract, not produced
/// by the code under test.
/// </summary>
public sealed class XocDiaSevenGatesFramesTests
{
    private static readonly long FirstRoom = HouseRoomId.Of(2009, 0);

    [Fact]
    public void Quick_play_and_a_new_table_answer_the_clients_gid_9_and_a_room_of_2009s_range()
    {
        Assert.Equal(2_120_090_000, FirstRoom);
        Assert.Equal(
            """[5,{"cmd":307,"ri":{"rid":2120090000,"sid":1,"gid":9,"b":100,"Mu":9}}]""",
            Json(XocDiaSevenGatesFrames.TableFound(TableWire.QuickPlay, FirstRoom, 100, seats: 9, serverId: 1)));
        Assert.Equal(
            """[5,{"cmd":308,"ri":{"rid":2120090005,"sid":2,"gid":9,"b":100000,"Mu":9}}]""",
            Json(XocDiaSevenGatesFrames.TableFound(TableWire.CreateTable, FirstRoom + 5, 100_000, seats: 9, serverId: 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.TableFound(TableWire.QuickPlayWithBet, FirstRoom, 100, 9, 0));
        // Mu is a table's nine or a house room's 1001 to 1004: anything else would turn the client's "bàn chung" on or off unasked.
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.TableFound(TableWire.QuickPlay, FirstRoom, 100, 1_000, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.TableFound(TableWire.QuickPlay, FirstRoom, 100, 1_005, 1));
    }

    [Fact]
    public void A_table_while_betting_spells_every_name_the_join_reads_and_no_open_bowl()
    {
        var frame = XocDiaSevenGatesFrames.JoinTableInfo(new XocDiaSevenGatesTable(
            XocDiaSevenGatesPhase.Betting,
            RemainingMilliseconds: 14_250,
            Stake: 1_000,
            GateTotals: [10_000, 0, 25_000, 0, 0, 5_000, 2_000],
            Players:
            [
                new(new(42, "fakeshow", 1_250_000, "https://lab.example/a/42.png"), [new(0, 10_000), new(6, 2_000)]),
                new(new(44, "othershow", 9_000_000, "https://lab.example/a/44.png"), [new(2, 25_000)]),
            ],
            People: 11,
            Chips: [1_000, 5_000, 10_000, 50_000, 100_000],
            Results: [0, 4, 2, 1, 3],
            Opened: null,
            Seats: 1_001));

        Assert.Equal(
            """[5,{"cmd":202,"ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":25000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":5000},{"eid":6,"v":2000}],"gS":4,"rmT":14250,"Mu":1001,"ps":["""
            + """{"uid":"42","dn":"fakeshow","m":1250000,"a":"https://lab.example/a/42.png","b":[{"eid":0,"v":10000},{"eid":6,"v":2000}]},"""
            + """{"uid":"44","dn":"othershow","m":9000000,"a":"https://lab.example/a/44.png","b":[{"eid":2,"v":25000}]}],"b":1000,"tTU":11,"coins":[1000,5000,10000,50000,100000],"tr":"""
            + """[true,true,true,false,false],"trd":[0,4,2,1,3]}]""",
            Json(frame));
    }

    [Fact]
    public void The_soi_cau_is_booleans_an_even_result_true_its_white_coins_beside_them()
    {
        // XocDiaController.ts:1216-1223: the client writes rt % 2 == 0 as true (Chẵn); rt 0 — four red — is even, never "falsy".
        var frame = Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting(results: [0, 1, 2, 3, 4])));

        Assert.Equal("[true,false,true,false,true]", frame["tr"]!.ToJsonString());
        Assert.Equal("[0,1,2,3,4]", frame["trd"]!.ToJsonString());
    }

    [Fact]
    public void A_table_before_any_result_still_carries_every_list_the_client_reads_unchecked()
    {
        Assert.Equal(
            """[5,{"cmd":202,"ets":[{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0},{"eid":6,"v":0}],"gS":0,"rmT":0,"Mu":9,"ps":[],"b":100,"tTU":0,"coins":[100,500,1000],"tr":[],"trd":[]}]""",
            Json(XocDiaSevenGatesFrames.JoinTableInfo(Waiting())));
    }

    [Fact]
    public void The_bowl_shows_open_between_its_907_and_the_next_904_never_while_a_round_counts()
    {
        Assert.Equal(3L, Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 3)))["rsB"]!.GetValue<long>());
        Assert.False(Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting()))!.ContainsKey("rsB"));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 2) with { Phase = XocDiaSevenGatesPhase.Betting }));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 5)));
    }

    [Fact]
    public void A_md5_room_shows_its_rounds_md5_and_what_hashes_to_it_only_with_the_bowl_open()
    {
        // §4.1: XDC:377 shows the MD5 box for a md5 not empty, XDC:417 writes it while the round counts, XDC:434 the reveal once it is
        // open; XDC:568 the 904's, XDC:1231-1233 the 907's rsmd5.
        const string md5 = "0123456789abcdef0123456789abcdef";
        const string reveal = "1-0-1-1|ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef";
        var betting = Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Phase = XocDiaSevenGatesPhase.Betting, Seats = 1_002, Md5 = md5 }));
        Assert.Equal((md5, 1_002L), ((string)betting["md5"]!, (long)betting["Mu"]!));
        Assert.False(betting.ContainsKey("rs"));
        var open = Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 3) with { Seats = 1_004, Md5 = md5, Reveal = reveal }));
        Assert.Equal((md5, reveal, 3L), ((string)open["md5"]!, (string)open["rs"]!, (long)open["rsB"]!));

        // 🔴 No reveal before the 907: never while the round counts, never without the bowl open, never without its md5.
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Seats = 1_002, Md5 = md5, Reveal = reveal }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 1) with { Seats = 1_002, Reveal = reveal }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 1) with { Phase = XocDiaSevenGatesPhase.Betting, Seats = 1_002, Md5 = md5, Reveal = reveal }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Seats = 1_002, Md5 = "0123456789ABCDEF0123456789ABCDEF" }));

        Assert.Equal($$"""[5,{"cmd":904,"md5":"{{md5}}"}]""", Json(XocDiaSevenGatesFrames.StartGame(md5)));
        Assert.Equal(
            $$"""[5,{"cmd":907,"rt":3,"ps":[],"ew":[{"eid":3},{"eid":5}],"rsmd5":"{{reveal}}"}]""",
            Json(XocDiaSevenGatesFrames.FinishGame(3, [], [3, 5], reveal)));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.StartGame("abc"));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.FinishGame(3, [], [3, 5], ""));
    }

    [Fact]
    public void A_table_takes_seven_totals_and_rising_chips_and_32_results_at_most()
    {
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { GateTotals = [0, 0, 0, 0, 0, 0] }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Chips = [] }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Chips = [500, 100] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(results: [.. Enumerable.Repeat(1, 33)])));
        Assert.Equal(32, Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting(results: [.. Enumerable.Repeat(1, 32)])))["tr"]!.AsArray().Count);
    }

    [Fact]
    public void A_bet_and_a_rebet_answer_their_bettor_the_rebet_every_gate_at_once()
    {
        Assert.Equal("""[5,{"cmd":900,"eid":6,"b":1000,"m":49000,"teb":0}]""", Json(XocDiaSevenGatesFrames.SelfBet(6, 1_000, 49_000)));
        Assert.Equal(
            """[5,{"cmd":909,"m":38000,"ets":[{"eid":2,"b":10000,"teb":0},{"eid":6,"b":2000,"teb":0}]}]""",
            Json(XocDiaSevenGatesFrames.Rebet(38_000, [new(2, 10_000), new(6, 2_000)])));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.Rebet(0, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.SelfBet(7, 1_000, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.SelfBet(0, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.SelfBet(0, 9_007_199_254_740_992, 0));
    }

    [Fact]
    public void Others_bets_are_told_by_uid_with_the_seven_totals_and_the_rooms_count_and_no_crowd_row()
    {
        Assert.Equal(
            """[5,{"cmd":901,"ets":[{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":30000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0},{"eid":6,"v":1000}],"ps":[{"uid":"44","m":7000,"b":[{"eid":2,"v":30000},{"eid":6,"v":1000}]}],"tTU":3}]""",
            Json(XocDiaSevenGatesFrames.OthersBet([0, 0, 30_000, 0, 0, 0, 1_000], [new(44, 7_000, [new(2, 30_000), new(6, 1_000)])], people: 3)));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.OthersBet([0, 0, 0, 0, 0, 0], [], 0));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.OthersBet([0, 0, 0, 0, 0, 0, 0], [new(44, 0, [])], 0));
    }

    [Fact]
    public void The_result_pays_by_uid_and_lists_every_winning_gate_without_its_winners()
    {
        // XocDiaController.ts:610-640: a payee is found by uid — a row without one pays nobody on screen.
        Assert.Equal(
            """[5,{"cmd":907,"rt":2,"ps":[{"uid":"42","m":52640,"wm":2640},{"uid":"44","m":0,"wm":0}],"ew":[{"eid":2},{"eid":6}]}]""",
            Json(XocDiaSevenGatesFrames.FinishGame(2, [new(42, 52_640, 2_640), new(44, 0, 0)], [2, 6])));
        Assert.Equal("""[5,{"cmd":907,"rt":0,"ps":[],"ew":[{"eid":0},{"eid":2}]}]""", Json(XocDiaSevenGatesFrames.FinishGame(0, [], [0, 2])));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.FinishGame(5, [], []));
    }

    [Fact]
    public void The_players_list_a_page_and_its_total_the_room_count_and_the_comings_and_goings()
    {
        Assert.Equal(
            """[5,{"cmd":915,"ps":[{"uid":"42","dn":"fakeshow","m":100,"a":"https://lab.example/a/42.png"}],"tC":9}]""",
            Json(XocDiaSevenGatesFrames.Players([new(42, "fakeshow", 100, "https://lab.example/a/42.png")], total: 9)));
        Assert.Equal("""[5,{"cmd":915,"ps":[],"tC":9}]""", Json(XocDiaSevenGatesFrames.Players([], total: 9)));
        Assert.Equal("""[5,{"cmd":206,"ps":[],"tTU":12}]""", Json(XocDiaSevenGatesFrames.PeopleCounted(12)));
        Assert.Equal(
            """[5,{"cmd":200,"t":1,"p":{"uid":"44","dn":"othershow","m":5,"a":"https://lab.example/a/44.png"}}]""",
            Json(XocDiaSevenGatesFrames.PlayerJoined(new(44, "othershow", 5, "https://lab.example/a/44.png"))));
        Assert.Equal("""[5,{"cmd":200,"t":2,"p":{"uid":"44"}}]""", Json(XocDiaSevenGatesFrames.PlayerLeft(44)));
    }

    [Fact]
    public void The_game_closed_is_910_never_sunwins_7_and_the_round_frames_are_bare()
    {
        // On this client cmd 7 is SERVER_MESSAGE, t 3 a mail notice (docs/cong/go88/HOP-DONG-XOC-DIA.md §10).
        Assert.Equal("""[5,{"cmd":910}]""", Json(XocDiaSevenGatesFrames.TableClosed()));
        Assert.Equal("""[5,{"cmd":904}]""", Json(XocDiaSevenGatesFrames.StartGame()));
        Assert.Equal("""[5,{"cmd":102,"uid":"42","mgs":"emo_7","dn":"xdseven42"}]""", Json(XocDiaSevenGatesFrames.Chat(42, "emo_7", "xdseven42")));
        Assert.Equal("""[5,{"cmd":102,"uid":"42","mgs":"emo_7","dn":""}]""", Json(XocDiaSevenGatesFrames.Chat(42, "emo_7", "")));
        Assert.Equal("""[5,{"cmd":1,"mgs":"x"}]""", Json(XocDiaSevenGatesFrames.Error("x")));
    }

    [Fact]
    public void The_202_lists_the_rooms_last_lines_as_the_clients_chat_box_reads_them()
    {
        // ChatController.ts:201-307 reads uid, mgs and fu of each line; no line, no cH: GameController.ts:352-359 then empties the box.
        var at = DateTimeOffset.FromUnixTimeMilliseconds(1_798_000_000_123);
        var shown = Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with
        {
            Chat = [new(42, "anna", "chẵn nha", at), new(43, "", "nameless", at), new(44, "binh", ":6", at.AddSeconds(1))],
        }));
        var lines = shown["cH"]!.AsArray();
        Assert.All(lines, line => Assert.Equal(["uid", "tst", "mgs", "fu"], line!.AsObject().Select(name => name.Key)));
        Assert.Equal(
            [("42", 1_798_000_000_123L, "chẵn nha", "anna"), ("44", 1_798_000_001_123L, ":6", "binh")],
            lines.Select(line => ((string)line!["uid"]!, (long)line["tst"]!, (string)line["mgs"]!, (string)line["fu"]!)));
        Assert.False(Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting())).ContainsKey("cH"));
        Assert.False(Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Chat = [] })).ContainsKey("cH"));
    }

    [Fact]
    public void Phung_s_jackpot_spells_every_name_the_client_reads_and_never_a_cell_before_the_907()
    {
        // "Hũ Phụng": XDC:377 shows the jackpot by the 202's iJPG and jpa; XDC:437-446 sets the reels by jSRs with the bowl open.
        var betting = Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Phase = XocDiaSevenGatesPhase.Betting, Jackpot = 50_000_000 }));
        Assert.Equal((true, 50_000_000L), ((bool)betting["iJPG"]!, (long)betting["jpa"]!));
        Assert.False(betting.ContainsKey("jSRs"));
        var open = Payload(XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 4) with { Jackpot = 0, Cells = [4, 4, 1, 4] }));
        Assert.Equal((true, 0L, "[4,4,1,4]"), ((bool)open["iJPG"]!, (long)open["jpa"]!, open["jSRs"]!.ToJsonString()));

        // 🔴 No cell before the 907: never while the round counts, never without the bowl open, never where no jackpot shows.
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting() with { Jackpot = 1, Cells = [4, 4, 1, 4] }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 4) with { Cells = [4, 4, 1, 4] }));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.JoinTableInfo(Waiting(opened: 4) with { Jackpot = 1, Cells = [4, 4, 1] }));

        // 907 (XDC:641-662): the four cells always, jPRId −1 without a pop; with one, its gate, iJP and each payee's share (XDC:627-637).
        Assert.Equal(
            """[5,{"cmd":907,"rt":3,"ps":[],"ew":[{"eid":3},{"eid":5}],"jSRs":[3,0,1,2],"jPRId":-1}]""",
            Json(XocDiaSevenGatesFrames.FinishGame(3, [], [3, 5], slot: new XocDiaSevenGatesSlotShown([3, 0, 1, 2], null))));
        const string reveal = "1-1-1-1|ABCDEFGHIJKLMNOPQRSTUVWXYZabcdef";
        Assert.Equal(
            $$"""[5,{"cmd":907,"rt":4,"ps":[{"uid":"42","m":60015845,"wm":15840,"jpa":50000005},{"uid":"44","m":7,"wm":0}],"ew":[{"eid":2},{"eid":4}],"rsmd5":"{{reveal}}","jSRs":[4,4,1,4],"jPRId":4,"iJP":true}]""",
            Json(XocDiaSevenGatesFrames.FinishGame(
                4, [new(42, 60_015_845, 15_840, 50_000_005), new(44, 7, 0)], [2, 4], reveal, new XocDiaSevenGatesSlotShown([4, 4, 1, 4], 4))));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.FinishGame(4, [new(42, 1, 0, 5)], [2, 4], slot: new XocDiaSevenGatesSlotShown([4, 4, 1, 0], null)));
        Assert.Throws<ArgumentException>(() => XocDiaSevenGatesFrames.FinishGame(4, [new(42, 1, 0, 5)], [2, 4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.FinishGame(2, [], [2, 6], slot: new XocDiaSevenGatesSlotShown([2, 2, 2, 0], 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.FinishGame(2, [], [2, 6], slot: new XocDiaSevenGatesSlotShown([2, 2, 5, 0], null)));

        // 917 (XDC:220-230) the meter; 916 (XDC:232-233, TableCellLSHXocDia.ts:33-75) the pops, an array always.
        Assert.Equal("""[5,{"cmd":917,"jpa":50000000}]""", Json(XocDiaSevenGatesFrames.JackpotUpdated(50_000_000)));
        Assert.Equal("""[5,{"cmd":916,"jpl":[]}]""", Json(XocDiaSevenGatesFrames.JackpotHistory([])));
        Assert.Equal(
            """[5,{"cmd":916,"jpl":[{"jpName":"#123","eid":4,"jpa":50000005,"tfeg":"18/12/2026 21:05:09","ps":[{"dn":"anna","jpa":50000005}]}]}]""",
            Json(XocDiaSevenGatesFrames.JackpotHistory([new(123, 4, 50_000_005, new DateTime(2026, 12, 18, 21, 5, 9), [new("anna", 50_000_005)])])));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.JackpotHistory([new(1, 5, 1, new DateTime(2026, 12, 18), [])]));
        Assert.Throws<ArgumentOutOfRangeException>(() => XocDiaSevenGatesFrames.JackpotHistory(
            [.. Enumerable.Range(0, XocDiaSevenGatesWire.PopsShown + 1).Select(n => new XocDiaSevenGatesPop(n, 4, 1, new DateTime(2026, 12, 18), []))]));
    }

    [Fact]
    public void No_frame_carries_a_name_the_contract_never_sends()
    {
        // §0 item 8, §12: no MD5 where the room does not show it (Long and the six tables), no jackpot where none shows, no hidden
        // count, no winners per gate; a round's frames before its 907 carry no rt.
        JsonArray[] frames =
        [
            XocDiaSevenGatesFrames.JoinTableInfo(Waiting(results: [1, 2], opened: 2)),
            XocDiaSevenGatesFrames.StartGame(),
            XocDiaSevenGatesFrames.OthersBet([0, 0, 0, 0, 0, 0, 0], [new(44, 1, [new(1, 1)])], 1),
            XocDiaSevenGatesFrames.Rebet(1, [new(1, 1)]),
            XocDiaSevenGatesFrames.FinishGame(1, [new(44, 1, 0)], [1, 5]),
            XocDiaSevenGatesFrames.Players([], 0),
        ];
        string[] never = ["\"md5\"", "\"rs\"", "\"rsmd5\"", "\"iJPG\"", "\"iJP\"", "\"jpa\"", "\"jSRs\"", "\"jPRId\"", "\"ruc\"", "\"wns\"", "\"cmd\":1105", "\"cmd\":7,"];
        foreach (var frame in frames)
        {
            var json = Json(frame);
            Assert.All(never, name => Assert.DoesNotContain(name, json, StringComparison.Ordinal));
        }

        Assert.DoesNotContain("\"rt\"", Json(frames[1]), StringComparison.Ordinal);
        Assert.DoesNotContain("\"rt\"", Json(frames[2]), StringComparison.Ordinal);
        Assert.DoesNotContain("\"rt\"", Json(frames[3]), StringComparison.Ordinal);
    }

    private static XocDiaSevenGatesTable Waiting(IReadOnlyList<int>? results = null, int? opened = null) =>
        new(XocDiaSevenGatesPhase.Waiting, 0, 100, [0, 0, 0, 0, 0, 0, 0], [], 0, [100, 500, 1_000], results ?? [], opened, Seats: 9);

    private static JsonObject Payload(JsonArray frame) => frame[1]!.AsObject();

    private static string Json(JsonArray frame) => Encoding.UTF8.GetString(WireCodec.EncodeJson(frame));
}
