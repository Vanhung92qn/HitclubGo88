using Platform.Protocol.Blackjack;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Blackjack's golden frames (docs/HOP-DONG-BLACKJACK.md): character for character in JSON and byte for byte in MessagePack — the bytes
/// computed with the e2e stubs' own codec (e2e/stub/msgpack.mjs), never with the encoder under test. Cards are codes 0 to 51
/// (<c>(rank − 1) × 4 + suit</c>).
/// </summary>
public sealed class BlackjackFramesTests
{
    [Fact]
    public void A_table_found_is_the_card_tables_ticket_on_the_asking_sockets_server() =>
        FrameAssert.Golden(
            """[5,{"cmd":308,"ri":{"rid":2100130003,"sid":0,"gid":13,"b":2000,"Mu":5}}]""",
            "92-05-82-A3-63-6D-64-CD-01-34-A2-72-69-85-A3-72-69-64-CE-7D-2D-70-D3-A3-73-69-64-00-A3-67-69-64-0D-A1-62-CD-07-D0-A2-4D-75-05",
            BlackjackFrames.TableFound(TableWire.CreateTable, 3, 2_000, 0));

    [Fact]
    public void A_join_between_rounds_lists_the_seats_and_the_table() =>
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":100,"gS":1,"rmT":0,"aid":1,"Mu":5,"MB":10000,"tft":15000,"ps":[{"C":false,"m":5000,"pS":0,"sit":0,"dn":"An","uid":"7","r":false,"pi":false,"pid":0,"As":{},"a":"a.png","id":7}]}]""",
            "92-05-89-A3-63-6D-64-CC-CA-A1-62-64-A2-67-53-01-A3-72-6D-54-00-A3-61-69-64-01-A2-4D-75-05-A2-4D-42-CD-27-10-A3-74-66-74-CD-3A-98-A2-70-73-91-8C-A1-43-C2-A1-6D-CD-13-88-A2-70-53-00-A3-73-69-74-00-A2-64-6E-A2-41-6E-A3-75-69-64-A1-37-A1-72-C2-A2-70-69-C2-A3-70-69-64-00-A2-41-73-80-A1-61-A5-61-2E-70-6E-67-A2-69-64-07",
            BlackjackFrames.JoinTableInfo(new BlackjackTableView(100, BlackjackPhase.Waiting, 0, 10_000, 15_000, false, null, [new BlackjackSeatView(7, "An", "a.png", 5_000, 0, BlackjackPlayerState.None, false, null, null, 0, [])])));

    [Fact]
    public void A_resume_shows_the_dealers_up_card_alone_and_the_seats_hands() =>
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":100,"gS":6,"rmT":9000,"aid":1,"Mu":5,"MB":10000,"tft":15000,"ps":[{"C":true,"uid":"0","hand":{"cs":[51]}},{"C":false,"m":4000,"pS":1,"sit":1,"dn":"An","uid":"7","r":true,"pi":true,"pid":0,"As":{},"a":"a.png","id":7,"hand":{"cs":[39,5],"bH":200,"iSt":false},"2hand":{"cs":[36,10],"bH":200,"iSt":true},"insrc":100,"bpes":[{"uid":"8","m":100}]}],"re":1}]""",
            "92-05-8A-A3-63-6D-64-CC-CA-A1-62-64-A2-67-53-06-A3-72-6D-54-CD-23-28-A3-61-69-64-01-A2-4D-75-05-A2-4D-42-CD-27-10-A3-74-66-74-CD-3A-98-A2-70-73-92-83-A1-43-C3-A3-75-69-64-A1-30-A4-68-61-6E-64-81-A2-63-73-91-33-DE-00-10-A1-43-C2-A1-6D-CD-0F-A0-A2-70-53-01-A3-73-69-74-01-A2-64-6E-A2-41-6E-A3-75-69-64-A1-37-A1-72-C3-A2-70-69-C3-A3-70-69-64-00-A2-41-73-80-A1-61-A5-61-2E-70-6E-67-A2-69-64-07-A4-68-61-6E-64-83-A2-63-73-92-27-05-A2-62-48-CC-C8-A3-69-53-74-C2-A5-32-68-61-6E-64-83-A2-63-73-92-24-0A-A2-62-48-CC-C8-A3-69-53-74-C3-A5-69-6E-73-72-63-64-A4-62-70-65-73-91-82-A3-75-69-64-A1-38-A1-6D-64-A2-72-65-01",
            BlackjackFrames.JoinTableInfo(new BlackjackTableView(100, BlackjackPhase.Playing, 9_000, 10_000, 15_000, true, 51, [new BlackjackSeatView(7, "An", "a.png", 4_000, 1, BlackjackPlayerState.InTurn, true, new BlackjackHandView([39, 5], 200, false), new BlackjackHandView([36, 10], 200, true), 100, [new BlackjackPairView(8, 100)])])));

    [Fact]
    public void A_player_come_is_told_with_its_place_and_gold() =>
        FrameAssert.Golden(
            """[5,{"cmd":200,"t":1,"p":{"C":false,"a":"a.png","m":5000,"sit":2,"dn":"An","uid":"7","pid":0,"r":false,"As":{},"id":7}}]""",
            "92-05-83-A3-63-6D-64-CC-C8-A1-74-01-A1-70-8A-A1-43-C2-A1-61-A5-61-2E-70-6E-67-A1-6D-CD-13-88-A3-73-69-74-02-A2-64-6E-A2-41-6E-A3-75-69-64-A1-37-A3-70-69-64-00-A1-72-C2-A2-41-73-80-A2-69-64-07",
            BlackjackFrames.PlayerJoined(7, "An", "a.png", 5_000, 2));

    [Fact]
    public void A_player_gone_is_told_by_uid() =>
        FrameAssert.Golden(
            """[5,{"cmd":200,"t":2,"p":{"uid":"7"}}]""",
            "92-05-83-A3-63-6D-64-CC-C8-A1-74-02-A1-70-81-A3-75-69-64-A1-37",
            BlackjackFrames.PlayerLeft(7));

    [Fact]
    public void Betting_opens_with_its_milliseconds() =>
        FrameAssert.Golden(
            """[5,{"cmd":1000,"tfb":10000}]""",
            "92-05-82-A3-63-6D-64-CD-03-E8-A3-74-66-62-CD-27-10",
            BlackjackFrames.BettingOpened(10_000));

    [Fact]
    public void A_bet_tells_the_total_and_the_gold() =>
        FrameAssert.Golden(
            """[5,{"cmd":1001,"uid":"7","tb":300,"m":4700}]""",
            "92-05-84-A3-63-6D-64-CD-03-E9-A3-75-69-64-A1-37-A2-74-62-CD-01-2C-A1-6D-CD-12-5C",
            BlackjackFrames.BetPlaced(7, 300, 4_700));

    [Fact]
    public void A_pair_bet_tells_the_chip_and_the_seats_total() =>
        FrameAssert.Golden(
            """[5,{"cmd":1002,"uid":"7","tar":{"uid":"8","tbP":300},"m":4600,"b":100}]""",
            "92-05-85-A3-63-6D-64-CD-03-EA-A3-75-69-64-A1-37-A3-74-61-72-82-A3-75-69-64-A1-38-A3-74-62-50-CD-01-2C-A1-6D-CD-11-F8-A1-62-64",
            BlackjackFrames.PairPlaced(7, 8, 300, 4_600, 100));

    [Fact]
    public void A_deal_gives_the_dealer_its_up_card_alone_first() =>
        FrameAssert.Golden(
            """[5,{"cmd":1003,"ps":[{"uid":"0","hand":{"cs":[51]}},{"uid":"7","hand":{"cs":[39,5],"bH":200,"iSt":false}},{"uid":"8","hand":{"cs":[20,21],"bH":100,"iSt":false},"m":6100,"wbpe":[{"uid":"8"}],"wbpm":1100}],"tfch":7000}]""",
            "92-05-83-A3-63-6D-64-CD-03-EB-A2-70-73-93-82-A3-75-69-64-A1-30-A4-68-61-6E-64-81-A2-63-73-91-33-82-A3-75-69-64-A1-37-A4-68-61-6E-64-83-A2-63-73-92-27-05-A2-62-48-CC-C8-A3-69-53-74-C2-85-A3-75-69-64-A1-38-A4-68-61-6E-64-83-A2-63-73-92-14-15-A2-62-48-64-A3-69-53-74-C2-A1-6D-CD-17-D4-A4-77-62-70-65-91-81-A3-75-69-64-A1-38-A4-77-62-70-6D-CD-04-4C-A4-74-66-63-68-CD-1B-58",
            BlackjackFrames.Dealt(51, [new BlackjackEntry(7) { Hand = new BlackjackHandView([39, 5], 200, false) }, new BlackjackEntry(8) { Hand = new BlackjackHandView([20, 21], 100, false), Gold = 6_100, WonPairsOn = [8], PairWinnings = 1_100 }], 7_000));

    [Fact]
    public void A_change_of_turn_alone_names_the_seat() =>
        FrameAssert.Golden(
            """[5,{"cmd":1004,"tP":{"uid":"8"}}]""",
            "92-05-82-A3-63-6D-64-CD-03-EC-A2-74-50-81-A3-75-69-64-A1-38",
            BlackjackFrames.TurnChanged(null, 8));

    [Fact]
    public void A_change_of_turn_tells_what_the_seat_before_did() =>
        FrameAssert.Golden(
            """[5,{"cmd":1004,"fP":{"uid":"7","pS":3,"hand":{"cs":[39,5],"bH":200,"iSt":true}},"tP":{"uid":"8"}}]""",
            "92-05-83-A3-63-6D-64-CD-03-EC-A2-66-50-83-A3-75-69-64-A1-37-A2-70-53-03-A4-68-61-6E-64-83-A2-63-73-92-27-05-A2-62-48-CC-C8-A3-69-53-74-C3-A2-74-50-81-A3-75-69-64-A1-38",
            BlackjackFrames.TurnChanged(new BlackjackEntry(7) { State = BlackjackPlayerState.Stand, Hand = new BlackjackHandView([39, 5], 200, true) }, 8));

    [Fact]
    public void Even_money_tells_the_gold_and_the_win() =>
        FrameAssert.Golden(
            """[5,{"cmd":1005,"uid":"7","m":5200,"mX":200}]""",
            "92-05-84-A3-63-6D-64-CD-03-ED-A3-75-69-64-A1-37-A1-6D-CD-14-50-A2-6D-58-CC-C8",
            BlackjackFrames.EvenMoney(7, 5_200, 200));

    [Fact]
    public void An_insurance_tells_its_price_and_the_gold() =>
        FrameAssert.Golden(
            """[5,{"cmd":1006,"uid":"7","insrc":100,"m":4800}]""",
            "92-05-84-A3-63-6D-64-CD-03-EE-A3-75-69-64-A1-37-A5-69-6E-73-72-63-64-A1-6D-CD-12-C0",
            BlackjackFrames.InsuranceBought(7, 100, 4_800));

    [Fact]
    public void A_surrender_tells_what_came_back_and_the_net() =>
        FrameAssert.Golden(
            """[5,{"cmd":1007,"uid":"7","pS":8,"mX":100,"dpa":-100,"pr":-1,"m":4900}]""",
            "92-05-87-A3-63-6D-64-CD-03-EF-A3-75-69-64-A1-37-A2-70-53-08-A2-6D-58-64-A3-64-70-61-D0-9C-A2-70-72-FF-A1-6D-CD-13-24",
            BlackjackFrames.Surrendered(7, 100, -100, 4_900));

    [Fact]
    public void A_hit_tells_the_hands_whole() =>
        FrameAssert.Golden(
            """[5,{"cmd":1008,"uid":"7","pS":2,"hand":{"cs":[39,5,9],"bH":200,"iSt":false}}]""",
            "92-05-84-A3-63-6D-64-CD-03-F0-A3-75-69-64-A1-37-A2-70-53-02-A4-68-61-6E-64-83-A2-63-73-93-27-05-09-A2-62-48-CC-C8-A3-69-53-74-C2",
            BlackjackFrames.Hit(new BlackjackEntry(7) { State = BlackjackPlayerState.Hit, Hand = new BlackjackHandView([39, 5, 9], 200, false) }));

    [Fact]
    public void A_stand_of_a_first_hand_needs_no_cards() =>
        FrameAssert.Golden(
            """[5,{"cmd":1009,"uid":"7","pS":3}]""",
            "92-05-83-A3-63-6D-64-CD-03-F1-A3-75-69-64-A1-37-A2-70-53-03",
            BlackjackFrames.StoodFirstHand(7));

    [Fact]
    public void A_split_tells_both_hands_and_the_gold() =>
        FrameAssert.Golden(
            """[5,{"cmd":1010,"uid":"7","hand":{"cs":[51,5],"bH":200,"iSt":false},"2hand":{"cs":[36,9],"bH":200,"iSt":false},"m":4600}]""",
            "92-05-85-A3-63-6D-64-CD-03-F2-A3-75-69-64-A1-37-A4-68-61-6E-64-83-A2-63-73-92-33-05-A2-62-48-CC-C8-A3-69-53-74-C2-A5-32-68-61-6E-64-83-A2-63-73-92-24-09-A2-62-48-CC-C8-A3-69-53-74-C2-A1-6D-CD-11-F8",
            BlackjackFrames.Split(new BlackjackEntry(7) { Hand = new BlackjackHandView([51, 5], 200, false), SecondHand = new BlackjackHandView([36, 9], 200, false), Gold = 4_600 }));

    [Fact]
    public void A_double_tells_the_hand_doubled_and_the_gold() =>
        FrameAssert.Golden(
            """[5,{"cmd":1011,"uid":"7","hand":{"cs":[39,5,9],"bH":400,"iSt":true},"m":4400}]""",
            "92-05-84-A3-63-6D-64-CD-03-F3-A3-75-69-64-A1-37-A4-68-61-6E-64-83-A2-63-73-93-27-05-09-A2-62-48-CD-01-90-A3-69-53-74-C3-A1-6D-CD-11-30",
            BlackjackFrames.Doubled(new BlackjackEntry(7) { Hand = new BlackjackHandView([39, 5, 9], 400, true), Gold = 4_400 }));

    [Fact]
    public void The_finish_shows_all_the_dealers_cards_and_every_result() =>
        FrameAssert.Golden(
            """[5,{"cmd":1012,"ps":[{"uid":"0","hand":{"cs":[51,20,9]}},{"uid":"8","m":5100,"mX":200,"dpa":100,"pr":1}],"fP":{"uid":"7","pS":3,"hand":{"cs":[39,5],"bH":200,"iSt":true},"m":4600,"mX":0,"dpa":-200,"pr":-1}}]""",
            "92-05-83-A3-63-6D-64-CD-03-F4-A2-70-73-92-82-A3-75-69-64-A1-30-A4-68-61-6E-64-81-A2-63-73-93-33-14-09-85-A3-75-69-64-A1-38-A1-6D-CD-13-EC-A2-6D-58-CC-C8-A3-64-70-61-64-A2-70-72-01-A2-66-50-87-A3-75-69-64-A1-37-A2-70-53-03-A4-68-61-6E-64-83-A2-63-73-92-27-05-A2-62-48-CC-C8-A3-69-53-74-C3-A1-6D-CD-11-F8-A2-6D-58-00-A3-64-70-61-D1-FF-38-A2-70-72-FF",
            BlackjackFrames.Finished([51, 20, 9], [new BlackjackEntry(8) { Gold = 5_100, Returned = 200, Net = 100, Result = 1 }], new BlackjackEntry(7) { State = BlackjackPlayerState.Stand, Hand = new BlackjackHandView([39, 5], 200, true), Gold = 4_600, Returned = 0, Net = -200, Result = -1 }));

    [Fact]
    public void A_finish_without_a_last_move_sends_an_empty_fP() =>
        FrameAssert.Golden(
            """[5,{"cmd":1012,"ps":[{"uid":"0","hand":{"cs":[51,0]}}],"fP":{}}]""",
            "92-05-83-A3-63-6D-64-CD-03-F4-A2-70-73-91-82-A3-75-69-64-A1-30-A4-68-61-6E-64-81-A2-63-73-92-33-00-A2-66-50-80",
            BlackjackFrames.Finished([51, 0], [], null));

    [Fact]
    public void A_dismissal_is_a_message_of_type_3() =>
        FrameAssert.Golden(
            """[5,{"cmd":7,"message":"M","t":3}]""",
            "92-05-83-A3-63-6D-64-07-A7-6D-65-73-73-61-67-65-A1-4D-A1-74-03",
            BlackjackFrames.Dismissed("M"));

    [Fact]
    public void A_seat_without_a_hand_is_no_entry_of_a_deal() =>
        Assert.Throws<ArgumentException>(() => BlackjackFrames.Dealt(51, [new BlackjackEntry(7)], 7_000));

    [Fact]
    public void The_last_moves_player_is_never_paid_twice() =>
        Assert.Throws<ArgumentException>(() => BlackjackFrames.Finished([51, 0], [new BlackjackEntry(7)], new BlackjackEntry(7)));

    [Fact]
    public void A_card_outside_the_deck_or_money_past_javascript_never_reaches_the_wire()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BlackjackFrames.Dealt(52, [], 7_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => BlackjackFrames.BetPlaced(7, 1L << 53, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => BlackjackFrames.BetPlaced(7, 100, -1));
    }

    [Fact]
    public void The_rids_are_game_13s_range() => Assert.Equal(2_100_130_011, BlackjackWire.RoomOf(11));
}
