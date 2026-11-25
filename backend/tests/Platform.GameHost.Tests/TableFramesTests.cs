using System.Text;
using Platform.GameHost.Realtime;
using Platform.Protocol.House;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// The golden frames every card table sends (docs/THIET-KE-P6.md V3; contract: docs/HOP-DONG-TIEN-LEN.md): each name the
/// client reads, character for character in JSON and byte for byte in MessagePack. The values are chosen apart from one
/// another, so that two fields swapped, a number sent as text, a key dropped or renamed each fail a line here.
/// </summary>
public sealed class TableFramesTests
{
    private static readonly TableSeat Owner = new(1001, Seat: 0, "player01", 500_000, IsOwner: true, "/a/03.png", IsReady: false);

    [Fact]
    public void Joining_a_room_is_answered_with_the_tables_own_id_at_index_3_or_with_words_at_index_4()
    {
        FrameAssert.Golden(
            """[3,true,0,48211,""]""",
            "95-"  // array of 5
            + "03-"  // 3
            + "C3-"  // true
            + "00-"  // 0
            + "CD-BC-53-"  // 48211
            + "A0",  // ""
            TableFrames.JoinAccepted(48_211));
        FrameAssert.Golden(
            """[3,false,0,0,"full"]""",
            "95-"  // array of 5
            + "03-"  // 3
            + "C2-"  // false
            + "00-"  // 0
            + "00-"  // 0
            + "A4-66-75-6C-6C",  // "full"
            TableFrames.JoinRefused("full"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(TableWire.FirstPoolNumber)]
    public void A_join_is_never_accepted_under_a_pool_number_or_without_a_room(long roomId) =>
        // -1 is what the inherited server answered (Go88): this client would name every later room frame -1.
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.JoinAccepted(roomId));

    [Fact]
    public void Leaving_a_room_is_always_six_elements_with_the_reason_0_and_a_string_last()
    {
        FrameAssert.Golden(
            """[4,true,0,0,0,""]""",
            "96-"  // array of 6
            + "04-"  // 4
            + "C3-"  // true
            + "00-"  // 0
            + "00-"  // 0
            + "00-"  // 0
            + "A0",  // ""
            TableFrames.LeaveAccepted());
        FrameAssert.Golden(
            """[4,true,0,0,0,"gone"]""",
            "96-"  // array of 6
            + "04-"  // 4
            + "C3-"  // true
            + "00-"  // 0
            + "00-"  // 0
            + "00-"  // 0
            + "A4-67-6F-6E-65",  // "gone"
            TableFrames.SeatTaken("gone"));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.SeatTaken(""));
    }

    [Fact]
    public void The_refusal_to_leave_in_mid_game_is_the_clients_own_text_byte_for_byte()
    {
        // The 47 bytes of the literal the client compares index 5 with (TienLenFullScreenGameView.ts:540), copied out of its
        // file: one code point off - another spelling of the same diacritic is enough - and the client leaves a table at
        // which its seat is still dealt in.
        var clientLiteral = Convert.FromHexString(
            "42E1BAA16E206B68C3B46E67207468E1BB832072E1BB9D69207068C3B26E67206B686920C491616E67206368C6A169");

        Assert.Equal(clientLiteral, Encoding.UTF8.GetBytes(TableWire.CannotLeaveWhilePlaying));
        FrameAssert.Golden(
            """[4,false,0,0,0,"B\u1EA1n kh\u00F4ng th\u1EC3 r\u1EDDi ph\u00F2ng khi \u0111ang ch\u01A1i"]""",
            "96-"  // array of 6
            + "04-"  // 4
            + "C2-"  // false
            + "00-"  // 0
            + "00-"  // 0
            + "00-"  // 0
            + "D9-2F-42-E1-BA-A1-6E-20-6B-68-C3-B4-6E-67-20-74-68-E1-BB-83-20-72-E1-BB-9D-69-20-70-68-C3-B2-6E-67-20-6B-68-69-20-C4-91-61-6E-67-20-63-68-C6-A1-69",  // "B\u1EA1n kh\u00F4ng th\u1EC3 r\u1EDDi ph\u00F2ng khi \u0111ang ch\u01A1i"
            TableFrames.LeaveRefusedWhilePlaying());
    }

    [Fact]
    public void A_waiting_table_spells_every_name_of_a_snapshot_and_of_its_rows()
    {
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":1000,"gS":1,"rmT":0,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false},{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "89-"  // map of 9
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A2-67-53-01-"  // "gS":1
            + "A3-72-6D-54-00-"  // "rmT":0
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-02-"  // "Mu":2
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-92-"  // "ps": array of 2
            + "87-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A8-70-6C-61-79-65-72-30-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-"  // {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false}
            + "87-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A8-70-6C-61-79-65-72-30-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C3",  // {"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true}
            TableFrames.Snapshot(new TableSnapshot(Stake: 1_000, TablePhase.Waiting, Seats: 2, ResultMilliseconds: 5_000, [Owner, new TableSeat(1002, Seat: 1, "player02", 300_000, IsOwner: false, "/a/07.png", IsReady: true)])));
    }

    [Fact]
    public void A_viewers_snapshot_says_a_game_is_running_and_has_no_place_for_a_card()
    {
        var frame = TableFrames.Snapshot(new TableSnapshot(
            Stake: 2_000,
            TablePhase.Playing,
            Seats: 4,
            ResultMilliseconds: 5_000,
            [
                Owner,
                new TableSeat(1002, Seat: 2, "player02", 300_000, IsOwner: false, "/a/07.png", IsReady: false),
                new TableSeat(1003, Seat: 3, "player03", 250_000, IsOwner: false, "/a/09.png", IsReady: false),
            ]));

        FrameAssert.Golden(
            """[5,{"cmd":202,"b":2000,"gS":3,"rmT":0,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false},{"uid":"1002","sit":2,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false},{"uid":"1003","sit":3,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "89-"  // map of 9
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-07-D0-"  // "b":2000
            + "A2-67-53-03-"  // "gS":3
            + "A3-72-6D-54-00-"  // "rmT":0
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-04-"  // "Mu":4
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-93-"  // "ps": array of 3
            + "87-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A8-70-6C-61-79-65-72-30-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-"  // {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false}
            + "87-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-02-A2-64-6E-A8-70-6C-61-79-65-72-30-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-"  // {"uid":"1002","sit":2,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false}
            + "87-A3-75-69-64-A4-31-30-30-33-A3-73-69-74-03-A2-64-6E-A8-70-6C-61-79-65-72-30-33-A1-6D-CE-00-03-D0-90-A1-43-C2-A1-61-A9-2F-61-2F-30-39-2E-70-6E-67-A1-72-C2",  // {"uid":"1003","sit":3,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false}
            frame);
        // gS 3 without re: the client watches (TienLenFullScreenGameView.ts:669, 701) and draws no card at all.
        Assert.DoesNotContain(FrameAssert.Keys(frame), key => key is "re" or "ldc" or "ps.cs" or "ps.pS" or "ps.rmC");
    }

    [Fact]
    public void A_snapshot_refuses_a_seat_outside_the_table_a_seat_or_a_player_twice_and_a_phase_it_does_not_know()
    {
        TableSnapshot Table(TablePhase phase, params TableSeat[] players) => new(1_000, phase, Seats: 2, 5_000, players);

        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table(TablePhase.Waiting, Owner with { Seat = 2 })));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table(TablePhase.Waiting, Owner, Owner with { PlayerId = 1002 })));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table(TablePhase.Waiting, Owner, Owner with { Seat = 1 })));
        // 2 and 4 are not sent: the client would take 4 for "playing" (TienLenFullScreenGameView.ts:669).
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table((TablePhase)4, Owner)));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table(TablePhase.Waiting, Owner) with { ResultMilliseconds = 0 }));

        // A countdown runs at a waiting table only, and never below zero.
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table(TablePhase.Playing, Owner) with { CountdownMilliseconds = 4_200 }));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Snapshot(Table(TablePhase.Waiting, Owner) with { CountdownMilliseconds = -1 }));
    }

    [Fact]
    public void A_waiting_table_that_counts_down_says_what_is_left_of_it_in_rmT_and_nothing_else_changes()
    {
        // AloneBinhMessageManager.ts:103, AloneLiengMessageManager.ts:130: a waiting page restarts its countdown from rmT.
        var frame = TableFrames.Snapshot(new TableSnapshot(Stake: 1_000, TablePhase.Waiting, Seats: 2, ResultMilliseconds: 5_000, [Owner], CountdownMilliseconds: 4_200));
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":1000,"gS":1,"rmT":4200,"aid":1,"Mu":2,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "89-"  // map of 9
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A2-67-53-01-"  // "gS":1
            + "A3-72-6D-54-CD-10-68-"  // "rmT":4200
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-02-"  // "Mu":2
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-91-"  // "ps": array of 1
            + "87-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A8-70-6C-61-79-65-72-30-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2",  // {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false}
            frame);
    }

    [Fact]
    public void The_invitation_to_say_ready_and_a_countdown_in_milliseconds_spell_their_names()
    {
        // 204 carries nothing but its cmd (AloneBinhMessageManager.ts:136-141).
        FrameAssert.Golden(
            """[5,{"cmd":204}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "81-"  // map of 1
            + "A3-63-6D-64-CC-CC",  // "cmd":204
            TableFrames.ReadyInvite());

        // START_BETTING: T in MILLISECONDS (startBetting(T / 1000)) — Mậu Binh's 607 of 7 s, Liêng's 708 of 15 s.
        FrameAssert.Golden(
            """[5,{"cmd":607,"T":7000}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-02-5F-"  // "cmd":607
            + "A1-54-CD-1B-58",  // "T":7000
            TableFrames.Countdown(607, TimeSpan.FromSeconds(7)));
        FrameAssert.Golden(
            """[5,{"cmd":708,"T":15000}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-02-C4-"  // "cmd":708
            + "A1-54-CD-3A-98",  // "T":15000
            TableFrames.Countdown(708, TimeSpan.FromSeconds(15)));

        // What is left of a countdown is rounded UP: one that still runs never reads 0, which every page takes for "none".
        Assert.Equal(1L, TableFrames.Milliseconds(TimeSpan.FromTicks(1)));
        Assert.Equal(4_200L, TableFrames.Milliseconds(TimeSpan.FromMilliseconds(4_200)));
        Assert.Equal(0L, TableFrames.Milliseconds(TimeSpan.FromTicks(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.Countdown(607, TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.Countdown(0, TimeSpan.FromSeconds(7)));
    }

    [Fact]
    public void A_seat_taken_is_told_with_its_row_and_a_seat_emptied_with_its_uid_alone()
    {
        FrameAssert.Golden(
            """[5,{"cmd":200,"t":1,"p":{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-C8-"  // "cmd":200
            + "A1-74-01-"  // "t":1
            + "A1-70-87-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A8-70-6C-61-79-65-72-30-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C3",  // "p":{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":true}
            TableFrames.SeatJoined(new TableSeat(1002, Seat: 1, "player02", 300_000, IsOwner: false, "/a/07.png", IsReady: true)));
        FrameAssert.Golden(
            """[5,{"cmd":200,"t":2,"p":{"uid":"1002"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CC-C8-"  // "cmd":200
            + "A1-74-02-"  // "t":2
            + "A1-70-81-A3-75-69-64-A4-31-30-30-32",  // "p":{"uid":"1002"}
            TableFrames.SeatLeft(1002));
    }

    [Fact]
    public void A_new_owner_a_ready_seat_a_chat_line_a_report_and_words_spell_their_names()
    {
        FrameAssert.Golden(
            """[5,{"cmd":203,"uid":"1002"}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CC-CB-"  // "cmd":203
            + "A3-75-69-64-A4-31-30-30-32",  // "uid":"1002"
            TableFrames.OwnerChanged(1002));
        FrameAssert.Golden(
            """[5,{"cmd":5,"uid":"1002"}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-05-"  // "cmd":5
            + "A3-75-69-64-A4-31-30-30-32",  // "uid":"1002"
            TableFrames.Ready(1002));
        FrameAssert.Golden(
            """[5,{"cmd":102,"uid":"1002","mgs":"emo_7"}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-66-"  // "cmd":102
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A3-6D-67-73-A5-65-6D-6F-5F-37",  // "mgs":"emo_7"
            TableFrames.Chat(1002, "emo_7"));
        FrameAssert.Golden(
            """[5,{"cmd":106,"mgs":"ok"}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-6A-"  // "cmd":106
            + "A3-6D-67-73-A2-6F-6B",  // "mgs":"ok"
            TableFrames.ReportAnswer("ok"));
        FrameAssert.Golden(
            """[5,{"cmd":1,"mgs":"x"}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-01-"  // "cmd":1
            + "A3-6D-67-73-A1-78",  // "mgs":"x"
            TableFrames.Error("x"));
    }

    [Fact]
    public void Words_are_never_empty_and_a_uid_is_the_text_of_a_positive_id()
    {
        // cmd 1 without mgs is a TypeError in all three scenes (TienLenFullScreenGameView.ts:791-792).
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Error(""));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.ReportAnswer(""));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.Chat(1002, ""));
        Assert.ThrowsAny<ArgumentException>(() => TableFrames.JoinRefused(""));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.Ready(0));
        // The same text cmd 100 carries: the client finds its own seat by comparing the two.
        Assert.Equal((string?)ServerFrames.UserInfo(1002, "player02", 0, 0, "/a/03.png")[1]!["uid"], TableWire.Uid(1002));
    }

    [Fact]
    public void A_room_found_names_room_server_game_stake_and_seats_under_the_command_that_asked()
    {
        FrameAssert.Golden(
            """[5,{"cmd":313,"ri":{"rid":2000001002,"sid":2,"gid":1,"b":1000,"Mu":4}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-01-39-"  // "cmd":313
            + "A2-72-69-85-A3-72-69-64-CE-77-35-97-EA-A3-73-69-64-02-A3-67-69-64-01-A1-62-CD-03-E8-A2-4D-75-04",  // "ri":{"rid":2000001002,"sid":2,"gid":1,"b":1000,"Mu":4}
            TableFrames.TableFound(TableWire.QuickPlayWithBet, new TableTicket(RoomId: 2_000_001_002, ServerId: 2, GameId: 1, Stake: 1_000, Seats: 4)));
        FrameAssert.Golden(
            """[5,{"cmd":308,"ri":{"rid":48211,"sid":1,"gid":1,"b":5000,"Mu":2}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-01-34-"  // "cmd":308
            + "A2-72-69-85-A3-72-69-64-CD-BC-53-A3-73-69-64-01-A3-67-69-64-01-A1-62-CD-13-88-A2-4D-75-02",  // "ri":{"rid":48211,"sid":1,"gid":1,"b":5000,"Mu":2}
            TableFrames.TableFound(TableWire.CreateTable, new TableTicket(RoomId: 48_211, ServerId: 1, GameId: 1, Stake: 5_000, Seats: 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.TableFound(TableWire.TableList, new TableTicket(1, 1, 1, 1, 2)));

        // A game that buys in (Liêng): ri carries the least and the most a sitting buys — its page books the room with
        // min(MMBI, its balance) before it joins (TableViewController.ts:425-433).
        FrameAssert.Golden(
            """[5,{"cmd":313,"ri":{"rid":2000001002,"sid":2,"gid":5,"b":1000,"Mu":5,"mMBI":10000,"MMBI":100000}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-01-39-"  // "cmd":313
            + "A2-72-69-87-A3-72-69-64-CE-77-35-97-EA-A3-73-69-64-02-A3-67-69-64-05-A1-62-CD-03-E8-A2-4D-75-05-A4-6D-4D-42-49-CD-27-10-A4-4D-4D-42-49-CE-00-01-86-A0",  // "ri":{"rid":2000001002,"sid":2,"gid":5,"b":1000,"Mu":5,"mMBI":10000,"MMBI":100000}
            TableFrames.TableFound(TableWire.QuickPlayWithBet, new TableTicket(RoomId: 2_000_001_002, ServerId: 2, GameId: 5, Stake: 1_000, Seats: 5, LeastBuyIn: 10_000, MostBuyIn: 100_000)));
    }

    [Fact]
    public void A_booking_names_the_tables_own_id_its_time_in_milliseconds_and_the_least_and_the_most_a_sitting_buys()
    {
        // 315 (TableViewController.ts:446-460): showBookRoom(tfb / 1000, rid, sid, mMBI, MMBI, b, hpwd) — rid the table's
        // OWN id, which "VÀO BÀN" joins (AloneBookRoomView.ts:96-160).
        FrameAssert.Golden(
            """[5,{"cmd":315,"tfb":15000,"rid":48211,"b":1000,"MMBI":100000,"mMBI":10000,"sid":2,"hpwd":false}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "88-"  // map of 8
            + "A3-63-6D-64-CD-01-3B-"  // "cmd":315
            + "A3-74-66-62-CD-3A-98-"  // "tfb":15000
            + "A3-72-69-64-CD-BC-53-"  // "rid":48211
            + "A1-62-CD-03-E8-"  // "b":1000
            + "A4-4D-4D-42-49-CE-00-01-86-A0-"  // "MMBI":100000
            + "A4-6D-4D-42-49-CD-27-10-"  // "mMBI":10000
            + "A3-73-69-64-02-"  // "sid":2
            + "A4-68-70-77-64-C2",  // "hpwd":false
            TableFrames.Booked(new TableTicket(RoomId: 48_211, ServerId: 2, GameId: 5, Stake: 1_000, Seats: 5, LeastBuyIn: 10_000, MostBuyIn: 100_000), TimeSpan.FromSeconds(15)));

        // A pool's number is never what a booking names, and a game that does not buy in is never booked.
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.Booked(new TableTicket(TableWire.FirstPoolNumber, 2, 5, 1_000, 5, 10_000, 100_000), TimeSpan.FromSeconds(15)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.Booked(new TableTicket(48_211, 2, 1, 1_000, 4), TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public void A_buy_in_tells_the_seats_chips_after_it_never_the_amount_bought()
    {
        // 699 to the table (docs/HOP-DONG-LIENG.md §6): m the seat's chips AFTER the buy-in, absolute (_money = m, BBG:742-747).
        FrameAssert.Golden(
            """[5,{"cmd":699,"uid":"1002","m":20000}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-02-BB-"  // "cmd":699
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A1-6D-CD-4E-20",  // "m":20000
            TableFrames.BoughtIn(1002, 20_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.BoughtIn(1002, -1));
    }

    [Fact]
    public void Nobody_to_invite_still_carries_the_list()
    {
        FrameAssert.Golden(
            """[5,{"cmd":303,"us":[]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-01-2F-"  // "cmd":303
            + "A2-75-73-90",  // "us":[]
            TableFrames.NobodyToInvite());
    }

    [Fact]
    public void User_info_names_the_last_room_last_with_its_server_and_only_when_there_is_one()
    {
        FrameAssert.Golden(
            """[5,{"cmd":100,"As":{"gold":400000,"safe":25},"id":1002,"dn":"player02","uid":"1002","ph":"","em":"","a":"/a/03.png","vba":0,"lr":{"rid":48211,"sid":2,"gid":1}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "8A-"  // map of 10
            + "A3-63-6D-64-64-"  // "cmd":100
            + "A2-41-73-82-A4-67-6F-6C-64-CE-00-06-1A-80-A4-73-61-66-65-19-"  // "As":{"gold":400000,"safe":25}
            + "A2-69-64-CD-03-EA-"  // "id":1002
            + "A2-64-6E-A8-70-6C-61-79-65-72-30-32-"  // "dn":"player02"
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A2-70-68-A0-"  // "ph":""
            + "A2-65-6D-A0-"  // "em":"" (client patch #64)
            + "A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-"  // "a":"/a/03.png"
            + "A3-76-62-61-00-"  // "vba":0
            + "A2-6C-72-83-A3-72-69-64-CD-BC-53-A3-73-69-64-02-A3-67-69-64-01",  // "lr":{"rid":48211,"sid":2,"gid":1}
            ServerFrames.UserInfo(1002, "player02", gold: 400_000, safe: 25, "/a/03.png", new TableLastRoom(RoomId: 48_211, ServerId: 2, GameId: 1)));
        // Without a seat: no lr - and never lg - or the client joins a room (LobbyViewController.ts:2179-2217).
        Assert.DoesNotContain(FrameAssert.Keys(ServerFrames.UserInfo(1002, "player02", 400_000, 25, "/a/03.png")), key => key is "lr" or "lg");
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.LastRoom(new TableLastRoom(TableWire.FirstPoolNumber, 2, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => TableFrames.LastRoom(new TableLastRoom(HouseRoomId.First - 1, 2, 9)));
        // A house room its page lost the socket at (IHouseRoomGame.AwayRoom): its own id, above the pool numbers.
        Assert.Equal(
            """{"rid":2100090001,"sid":2,"gid":9}""",
            TableFrames.LastRoom(new TableLastRoom(HouseRoomId.Of(9, 1), 2, 9)).ToJsonString());
    }

    [Fact]
    public void A_pool_of_the_table_list_is_a_row_of_the_game_asked_for_with_its_pool_number_and_its_hold()
    {
        // 300 for Tiến Lên (docs/THIET-KE-P6.md §5.8): one row a (stake, seats) with players, mM the hold, no buy-in.
        FrameAssert.Golden(
            """[5,{"cmd":300,"rs":[{"inc":0,"gid":1,"rid":2000001002,"b":1000,"sid":2,"Mu":4,"uC":6,"mM":100000,"mMBI":0,"MMBI":0,"hpwd":false,"hg":false}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-01-2C-"  // "cmd":300
            + "A2-72-73-91-"  // "rs": array of 1
            + "8C-A3-69-6E-63-00-A3-67-69-64-01-A3-72-69-64-CE-77-35-97-EA-A1-62-CD-03-E8-A3-73-69-64-02-A2-4D-75-04-A2-75-43-06-A2-6D-4D-CE-00-01-86-A0-A4-6D-4D-42-49-00-A4-4D-4D-42-49-00-A4-68-70-77-64-C2-A2-68-67-C2",  // {"inc":0,"gid":1,"rid":2000001002,"b":1000,"sid":2,"Mu":4,"uC":6,"mM":100000,"mMBI":0,"MMBI":...
            ServerFrames.TableList([new TableRow(Inc: 0, GameId: 1, RoomId: 2_000_001_002, Bet: 1_000, ServerId: 2, MaxUsers: 4, UserCount: 6, MinMoney: 100_000, MinBuyIn: 0, MaxBuyIn: 0, HasPassword: false, IsBigTable: false, ChanModes: null)]));
    }

    [Fact]
    public void A_table_of_the_table_list_of_a_game_that_buys_in_is_a_row_with_its_own_id_and_what_a_sitting_buys_there()
    {
        // 300 for Liêng (docs/HOP-DONG-LIENG.md §2.2): a row a TABLE, rid its own id, sid its table server; mMBI / MMBI the
        // slider's ends, above 0 (TableItemView.ts:121 shows "mMBI/MMBI"), mM the least.
        FrameAssert.Golden(
            """[5,{"cmd":300,"rs":[{"inc":0,"gid":5,"rid":48211,"b":1000,"sid":2,"Mu":5,"uC":3,"mM":10000,"mMBI":10000,"MMBI":100000,"hpwd":false,"hg":false}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "82-"  // map of 2
            + "A3-63-6D-64-CD-01-2C-"  // "cmd":300
            + "A2-72-73-91-"  // "rs": array of 1
            + "8C-A3-69-6E-63-00-A3-67-69-64-05-A3-72-69-64-CD-BC-53-A1-62-CD-03-E8-A3-73-69-64-02-A2-4D-75-05-A2-75-43-03-A2-6D-4D-CD-27-10-A4-6D-4D-42-49-CD-27-10-A4-4D-4D-42-49-CE-00-01-86-A0-A4-68-70-77-64-C2-A2-68-67-C2",  // {"inc":0,"gid":5,"rid":48211,"b":1000,"sid":2,"Mu":5,"uC":3,"mM":10000,"mMBI":10000,"MMBI":100000,"hpwd":false,"hg":false}
            ServerFrames.TableList([new TableRow(Inc: 0, GameId: 5, RoomId: 48_211, Bet: 1_000, ServerId: 2, MaxUsers: 5, UserCount: 3, MinMoney: 10_000, MinBuyIn: 10_000, MaxBuyIn: 100_000, HasPassword: false, IsBigTable: false, ChanModes: null)]));
    }
}
