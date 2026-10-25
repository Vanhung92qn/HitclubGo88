using System.Text.Json.Nodes;
using Platform.Protocol;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Tests;

/// <summary>
/// The golden frames of Xóc Đĩa Tứ Linh (docs/HOP-DONG-XOC-DIA.md §5): each name the client reads, character for character.
/// JSON only, as the Dual client speaks it (DualSocket sends JSON.stringify, and the gateway answers in the LogIn's frame
/// type); MessagePack is held to the same frame by a round trip. The values are chosen apart from one another, so that two
/// fields swapped, a number sent as text, or a key dropped or renamed each fail a line here.
/// </summary>
public sealed class XocDiaTuLinhFramesTests
{
    [Fact]
    public void The_table_list_names_each_room_with_its_count_and_jackpot()
    {
        Golden(
            """[5,{"cmd":1950,"plugins":[{"pN":"SD_HoangKimLongPlugin","rmC":3,"jA":50010000},{"pN":"SD_HoaChuTuocPlugin","rmC":12,"jA":0}],"gid":14}]""",
            XocDiaTuLinhFrames.TableList([new("SD_HoangKimLongPlugin", 3, 50_010_000), new("SD_HoaChuTuocPlugin", 12, 0)]));
    }

    [Fact]
    public void Joining_a_room_is_answered_without_plugins()
    {
        Golden("""[5,{"cmd":1950,"gid":14}]""", XocDiaTuLinhFrames.Joined());
    }

    /// <summary>
    /// 100 after the table list, as the lobby's USER_INFO (ServerFrames.UserInfo): both balances under As, the id, the name, the
    /// uid as text, the avatar — never lr nor lg, either of which closes the game (GV:630-632).
    /// </summary>
    [Fact]
    public void The_player_is_told_after_the_table_list_as_the_lobby_tells_it_and_never_with_lr_or_lg()
    {
        var info = XocDiaTuLinhFrames.UserInfo(1001, "anh ba", 970_000, 25_000, "/rs/static/avatar/avatar_02.png");

        Golden(
            """[5,{"cmd":100,"As":{"gold":970000,"safe":25000},"id":1001,"dn":"anh ba","uid":"1001","ph":"","a":"/rs/static/avatar/avatar_02.png","vba":0,"gid":14}]""",
            info);
        Assert.False(info[1]!.AsObject().ContainsKey("lr") || info[1]!.AsObject().ContainsKey("lg"));
    }

    /// <summary>
    /// 200: someone comes into the room's list — uid, name, money, avatar, which the client sorts in by money — or leaves it by
    /// uid (GV:824-866); 1105: the room's people not in the list (GV:267-270).
    /// </summary>
    [Fact]
    public void Someone_comes_into_the_list_or_leaves_it_and_the_hidden_users_are_told()
    {
        Golden(
            """[5,{"cmd":200,"t":1,"p":{"uid":"42","dn":"anh ba","m":1234000,"a":"avatar_3.png"},"gid":14}]""",
            XocDiaTuLinhFrames.PlayerJoined(new XocDiaTuLinhShownPlayer("42", "anh ba", 1_234_000, "avatar_3.png", [])));
        Golden("""[5,{"cmd":200,"t":2,"p":{"uid":"42"},"gid":14}]""", XocDiaTuLinhFrames.PlayerLeft("42"));
        Golden("""[5,{"cmd":1105,"ruc":917,"gid":14}]""", XocDiaTuLinhFrames.HiddenUsers(917));
    }

    /// <summary>The client finds the writer's seat by uid and reads the words as mgs (GV:553-561).</summary>
    [Fact]
    public void A_chat_line_names_its_writer_by_uid()
    {
        Golden("""[5,{"cmd":102,"uid":"42","mgs":"xin chào","gid":14}]""", XocDiaTuLinhFrames.Chat("42", "xin chào"));
    }

    [Fact]
    public void A_snapshot_in_play_carries_the_countdown_the_commitment_and_each_listed_players_chips()
    {
        Golden(
            """[5,{"cmd":202,"ets":[{"eid":0,"v":0},{"eid":1,"v":5000},{"eid":2,"v":30000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":20000},{"eid":6,"v":1000}],"md5":"0f3a","gS":4,"rmT":12345,"gr":[2,1,4],"ps":[{"uid":"1001","dn":"me","m":970000,"a":"/rs/static/avatar/avatar_02.png","b":[{"eid":2,"v":30000}]},{"uid":"1002","dn":"other","m":55000,"a":"/rs/static/avatar/avatar_03.png","b":[]}],"ruc":4,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"gid":14}]""",
            XocDiaTuLinhFrames.TableInfo(new(
                [0, 5_000, 30_000, 0, 0, 20_000, 1_000],
                "0f3a",
                null,
                Playing: true,
                RemainingMilliseconds: 12_345,
                [2, 1, 4],
                [new("1001", "me", 970_000, "/rs/static/avatar/avatar_02.png", [new(2, 30_000)]), new("1002", "other", 55_000, "/rs/static/avatar/avatar_03.png", [])],
                HiddenUsers: 4)));
    }

    /// <summary>Once the plate is open: what was hashed and its title, never the commitment beside them; waiting, with no countdown.</summary>
    [Fact]
    public void A_snapshot_after_the_reveal_shows_what_was_hashed_and_waits()
    {
        Golden(
            """[5,{"cmd":202,"ets":[{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}],"rmd5":"1-0-1-0|abc","rs":"1-0-1-0","gS":0,"rmT":0,"gr":[],"ps":[],"ruc":0,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"gid":14}]""",
            XocDiaTuLinhFrames.TableInfo(new([0, 0, 0, 0, 0, 0], "ignored once revealed", ("1-0-1-0|abc", "1-0-1-0"), Playing: false, RemainingMilliseconds: 999, [], [], 0)));
    }

    [Fact]
    public void A_bettors_own_chip_is_answered_with_its_money_and_no_gate_total()
    {
        Golden("""[5,{"cmd":900,"eid":5,"b":10000,"m":990000,"teb":0,"gid":14}]""", XocDiaTuLinhFrames.SelfBet(5, 10_000, 990_000));
    }

    [Fact]
    public void A_rebet_is_answered_with_its_money_and_what_it_added_on_each_gate()
    {
        Golden(
            """[5,{"cmd":1953,"m":970000,"bs":[{"eid":2,"b":20000},{"eid":6,"b":10000}],"gid":14}]""",
            XocDiaTuLinhFrames.BetMulti(970_000, [new(2, 20_000), new(6, 10_000)]));
    }

    [Fact]
    public void The_rooms_new_chips_go_under_each_bettors_name_with_the_gates_totals()
    {
        Golden(
            """[5,{"cmd":901,"ps":[{"uid":"1002","dn":"other","m":45000,"b":[{"eid":0,"v":5000},{"eid":0,"v":5000}]}],"ets":[{"eid":0,"v":10000},{"eid":1,"v":0},{"eid":2,"v":30000},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":20000}],"gid":14}]""",
            XocDiaTuLinhFrames.OthersBet([new("1002", "other", 45_000, [new(0, 5_000), new(0, 5_000)])], [10_000, 0, 30_000, 0, 0, 20_000]));
    }

    [Fact]
    public void A_round_opens_with_its_commitment_only_where_md5_is_shown()
    {
        Golden("""[5,{"cmd":904,"md5":"9e107d9d372bb6826bd81d3542a419d6","gid":14}]""", XocDiaTuLinhFrames.StartGame("9e107d9d372bb6826bd81d3542a419d6"));
        Golden("""[5,{"cmd":904,"gid":14}]""", XocDiaTuLinhFrames.StartGame(null));
    }

    /// <summary>907 with no ps (GV:1023): the only frame that reveals the MD5; no dice where the jackpot does not run.</summary>
    [Fact]
    public void The_plate_opens_with_the_white_coins_and_where_md5_is_shown_what_was_hashed()
    {
        Golden("""[5,{"cmd":907,"rt":3,"rmd5":"1-1-1-0|key","rs":"1-1-1-0","gid":14}]""", XocDiaTuLinhFrames.FinishGame(3, ("1-1-1-0|key", "1-1-1-0")));
        Golden("""[5,{"cmd":907,"rt":0,"gid":14}]""", XocDiaTuLinhFrames.FinishGame(0, null));
    }

    /// <summary>
    /// Hoàng Kim Long's slot machine (the jackpot, LAB ONLY): 907 and a waiting 202 carry its four faces as d1–d4 (GV:797-803,
    /// 1015-1020); 207 the counter, 206 the pop with each share by uid as mX (GV:591-602).
    /// </summary>
    [Fact]
    public void The_jackpots_slot_machine_counter_and_pop_are_told_as_the_client_reads_them()
    {
        Golden("""[5,{"cmd":907,"rt":4,"dice":{"d1":6,"d2":6,"d3":6,"d4":6},"gid":14}]""", XocDiaTuLinhFrames.FinishGame(4, null, [6, 6, 6, 6]));
        Golden(
            """[5,{"cmd":202,"ets":[{"eid":0,"v":0},{"eid":1,"v":0},{"eid":2,"v":0},{"eid":3,"v":0},{"eid":4,"v":0},{"eid":5,"v":0}],"gS":0,"rmT":0,"gr":[2],"ps":[],"ruc":7,"coins":[1000,5000,10000,50000,100000,500000,1000000,5000000,10000000,20000000,50000000,100000000,500000000],"dice":{"d1":1,"d2":3,"d3":5,"d4":2},"gid":14}]""",
            XocDiaTuLinhFrames.TableInfo(new([0, 0, 0, 0, 0, 0], null, null, Playing: false, RemainingMilliseconds: 0, [2], [], 7, [1, 3, 5, 2])));
        Golden("""[5,{"cmd":207,"ba":51234567,"gid":14}]""", XocDiaTuLinhFrames.JackpotAmount(51_234_567));
        Golden(
            """[5,{"cmd":206,"ba":50000000,"wns":[{"uid":"7001","mX":37507500},{"uid":"7002","mX":12502500}],"gid":14}]""",
            XocDiaTuLinhFrames.JackpotPopped(50_000_000, [new(7001, 37_507_500), new(7002, 12_502_500)]));
        Assert.Throws<ArgumentException>(() => XocDiaTuLinhFrames.FinishGame(4, null, [6, 6, 6]));
        Assert.Throws<ArgumentException>(() => XocDiaTuLinhFrames.FinishGame(4, null, [6, 6, 6, 7]));
    }

    /// <summary>1963 (XocDiaTuLinhJackpotHistoryView.ts:105-140): each pop's winners, amount, time and the slot machine's faces.</summary>
    [Fact]
    public void A_page_of_the_jackpots_history_tells_each_pops_winners_amount_time_and_faces()
    {
        Golden(
            """[5,{"cmd":1963,"items":[{"winners":[{"jackpotWin":37507500,"displayName":"A","betAmount":300000},{"jackpotWin":12502500,"displayName":"B","betAmount":100000}],"jackpotAmount":50010000,"timestamp":1760500000123,"results":[6,6,6,6]}],"count":7,"gid":14}]""",
            XocDiaTuLinhFrames.JackpotHistory([new(50_010_000, 1_760_500_000_123, [6, 6, 6, 6], [new("A", 300_000, 37_507_500), new("B", 100_000, 12_502_500)])], 7));
    }

    [Fact]
    public void The_payout_names_each_player_by_display_name_and_each_winning_gates_winners_by_uid()
    {
        Golden(
            """[5,{"cmd":908,"rt":2,"ps":[{"dn":"me","m":1009800,"wm":9800},{"dn":"other","m":40000,"wm":0}],"ew":[{"eid":2,"wns":["1001"]},{"eid":6,"wns":[]}],"gid":14}]""",
            XocDiaTuLinhFrames.PayMoney(2, [new("me", 1_009_800, 9_800), new("other", 40_000, 0)], [new(2, ["1001"]), new(6, [])]));
    }

    /// <summary>A round in play shows "waiting" and carries no result; a refunded one "(Đã Huỷ)"; a settled one its result and net.</summary>
    [Fact]
    public void A_history_page_tells_the_result_only_of_a_settled_round()
    {
        Golden(
            """[5,{"cmd":1954,"items":[{"sid":12,"et":1760500000000,"bs":[{"eid":2,"v":10000}],"wm":0,"gS":0,"st":0},{"sid":11,"et":1760499960000,"bs":[{"eid":5,"v":5000}],"wm":0,"gS":2,"st":1},{"sid":10,"et":1760499920000,"bs":[{"eid":2,"v":10000},{"eid":5,"v":10000}],"wm":-200,"gS":0,"st":1,"rs":3}],"count":3,"gid":14}]""",
            XocDiaTuLinhFrames.BetHistory(
            [
                new(12, 1_760_500_000_000, [new(2, 10_000)], 0, Refunded: false, InPlay: true, Result: null),
                new(11, 1_760_499_960_000, [new(5, 5_000)], 0, Refunded: true, InPlay: false, Result: null),
                new(10, 1_760_499_920_000, [new(2, 10_000), new(5, 10_000)], -200, Refunded: false, InPlay: false, Result: 3),
            ]));
    }

    [Fact]
    public void The_ranking_numbers_its_rows_from_1_and_names_each_under_dN()
    {
        Golden(
            """[5,{"cmd":1960,"d":[{"r":1,"dN":"big","m":300000},{"r":2,"dN":"small","m":10000}],"gid":14}]""",
            XocDiaTuLinhFrames.Rank([("big", 300_000), ("small", 10_000)]));
    }

    [Fact]
    public void The_jackpot_history_and_the_invitations_are_answered_empty()
    {
        Golden("""[5,{"cmd":1963,"items":[],"count":0,"gid":14}]""", XocDiaTuLinhFrames.JackpotHistory());
        Golden("""[5,{"cmd":303,"us":[],"gid":14}]""", XocDiaTuLinhFrames.PlayersToInvite());
    }

    [Fact]
    public void A_page_of_the_rooms_players_tells_each_ones_money_name_uid_and_avatar()
    {
        Golden(
            """[5,{"cmd":1106,"ps":[{"m":77000,"dn":"other","uid":"1002","a":"/rs/static/avatar/avatar_03.png","id":"1002"}],"gid":14}]""",
            XocDiaTuLinhFrames.RoomPlayers([new("1002", "other", 77_000, "/rs/static/avatar/avatar_03.png", [])]));
    }

    [Fact]
    public void A_refusal_is_cmd_1_with_the_words_to_show()
    {
        Golden("""[5,{"cmd":1,"mgs":"Số dư không đủ.","gid":14}]""", XocDiaTuLinhFrames.Error("Số dư không đủ."));
    }

    private static readonly System.Text.Json.JsonSerializerOptions Unescaped =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static void Golden(string json, JsonArray frame)
    {
        Assert.Equal(json, frame.ToJsonString(Unescaped));
        Assert.Equal(json, WireCodec.DecodeMessagePack(WireCodec.EncodeMessagePack(frame), int.MaxValue)!.ToJsonString(Unescaped));
        Assert.Equal(json, WireCodec.DecodeJson(WireCodec.EncodeJson(frame), int.MaxValue)!.ToJsonString(Unescaped));
    }
}
