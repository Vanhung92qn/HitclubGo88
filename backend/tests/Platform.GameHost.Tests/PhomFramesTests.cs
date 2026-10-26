using System.Text.Json.Nodes;
using Platform.Protocol.Phom;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phỏm's golden frames (contract: docs/HOP-DONG-PHOM.md): 850 to 856 and the resume snapshot, character for character in
/// JSON and byte for byte in MessagePack — the bytes written out from the MessagePack specification by a writer that is not
/// the server's. Cards are codes 0 to 51 (<c>(face − 1) × 4 + suit</c>): 0 is A♠, 44 Q♠, 50 K♦, 51 K♥.
/// </summary>
public sealed class PhomFramesTests
{
    private static readonly int[] FirstHand = [0, 4, 8, 26, 29, 34, 41, 47, 50, 17];

    /// <summary>A four-seat table in mid-round: two seats dealt in, the third watching.</summary>
    private static readonly TableSnapshot Table = new(
        Stake: 2_000,
        TablePhase.Playing,
        Seats: 4,
        ResultMilliseconds: 5_000,
        [
            new TableSeat(1001, Seat: 0, "player01", 500_000, IsOwner: true, "/a/03.png", IsReady: false),
            new TableSeat(1002, Seat: 1, "player02", 300_000, IsOwner: false, "/a/07.png", IsReady: false),
            new TableSeat(1003, Seat: 2, "player03", 250_000, IsOwner: false, "/a/09.png", IsReady: false),
        ]);

    private static readonly PhomSeatProgress[] Progress =
    [
        new(1001, PhomSeatStatus.Waiting, CardsLeft: 9, Discards: [38, 14], Eaten: []),
        new(1002, PhomSeatStatus.ToTake, CardsLeft: 9, Discards: [13, 21, 43], Eaten: [44]),
        new(1003, PhomSeatStatus.NotDealt, CardsLeft: 0, Discards: [], Eaten: []),
    ];

    private static readonly PhomHints NoHints = new([], [], []);

    [Fact]
    public void A_deal_is_one_hand_of_nine_or_ten_who_plays_first_who_was_dealt_in_and_whether_the_hand_wins_already()
    {
        FrameAssert.Golden(
            """[5,{"cmd":850,"cs":[0,4,8,26,29,34,41,47,50,17],"tP":{"uid":"1001"},"lpi":["1001","1002"],"cfl":false}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "85-"  // map of 5
            + "A3-63-6D-64-CD-03-52-"  // "cmd":850
            + "A2-63-73-9A-00-04-08-1A-1D-22-29-2F-32-11-"  // "cs":[0,4,8,26,29,34,41,47,50,17]
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-31-"  // "tP":{"uid":"1001"}
            + "A3-6C-70-69-92-A4-31-30-30-31-A4-31-30-30-32-"  // "lpi":["1001","1002"]
            + "A3-63-66-6C-C2",  // "cfl":false
            PhomFrames.Deal(new PhomDeal(FirstHand, FirstPlayerId: 1001, DealtPlayerIds: [1001, 1002], MayDeclare: false)));

        // Eight cards or eleven, a first player not dealt in, one player alone, a card twice or no card: never on the wire.
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Deal(new PhomDeal(FirstHand[..8], 1001, [1001, 1002], false)));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Deal(new PhomDeal([.. FirstHand, 51], 1001, [1001, 1002], false)));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Deal(new PhomDeal(FirstHand, 1003, [1001, 1002], false)));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Deal(new PhomDeal(FirstHand, 1001, [1001], false)));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Deal(new PhomDeal([.. FirstHand[..9], 0], 1001, [1001, 1002], false)));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Deal(new PhomDeal([.. FirstHand[..9], 52], 1001, [1001, 1002], false)));
    }

    [Fact]
    public void A_discard_is_one_card_and_only_the_seat_to_act_hears_of_the_eat_button()
    {
        FrameAssert.Golden(
            """[5,{"cmd":851,"fP":{"uid":"1001","dCs":50},"tP":{"uid":"1002"},"ssc":true}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CD-03-53-"  // "cmd":851
            + "A2-66-50-82-A3-75-69-64-A4-31-30-30-31-A3-64-43-73-32-"  // "fP":{"uid":"1001","dCs":50}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32-"  // "tP":{"uid":"1002"}
            + "A3-73-73-63-C3",  // "ssc":true
            PhomFrames.Turn(1001, card: 50, nextPlayerId: 1002, mayEat: true));
        FrameAssert.Golden(
            """[5,{"cmd":851,"fP":{"uid":"1001","dCs":50},"tP":{"uid":"1002"}}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-03-53-"  // "cmd":851
            + "A2-66-50-82-A3-75-69-64-A4-31-30-30-31-A3-64-43-73-32-"  // "fP":{"uid":"1001","dCs":50}
            + "A2-74-50-81-A3-75-69-64-A4-31-30-30-32",  // "tP":{"uid":"1002"}
            PhomFrames.Turn(1001, card: 50, nextPlayerId: 1002));
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.Turn(1001, card: 52, nextPlayerId: 1002));
    }

    [Fact]
    public void A_draw_tells_its_card_to_the_drawer_alone()
    {
        FrameAssert.Golden(
            """[5,{"cmd":852,"uid":"1002","mom":false}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-03-54-"  // "cmd":852
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A3-6D-6F-6D-C2",  // "mom":false
            PhomFrames.Drawn(1002, noMeld: false));
        FrameAssert.Golden(
            """[5,{"cmd":852,"uid":"1002","cs":39,"mom":false,"sAC":[36,40,44,48,49,22,7,18,39,13]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "85-"  // map of 5
            + "A3-63-6D-64-CD-03-54-"  // "cmd":852
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A2-63-73-27-"  // "cs":39
            + "A3-6D-6F-6D-C2-"  // "mom":false
            + "A3-73-41-43-9A-24-28-2C-30-31-16-07-12-27-0D",  // "sAC":[36,40,44,48,49,22,7,18,39,13]
            PhomFrames.DrawnToDrawer(1002, card: 39, noMeld: false, new PhomHints([], [], [36, 40, 44, 48, 49, 22, 7, 18, 39, 13])));

        // The frame for everybody else has no field a card could go in.
        Assert.DoesNotContain("cs", FrameAssert.Keys(PhomFrames.Drawn(1002, noMeld: true)));
    }

    [Fact]
    public void An_eat_names_the_card_its_price_and_the_final_card_and_its_suggestions_go_to_the_eater_alone()
    {
        var eat = new PhomEat(EaterId: 1002, VictimId: 1001, Card: 44, Amount: 4_000, IsFinal: true);
        FrameAssert.Golden(
            """[5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":4000},"cs":44,"ic":true,"sMs":[36,40,44,48,49,50],"sAC":[36,40,44,48,49,50,22,7,18,13]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "86-"  // map of 6
            + "A3-63-6D-64-CD-03-55-"  // "cmd":853
            + "A2-66-50-83-A3-75-69-64-A4-31-30-30-32-A4-70-75-69-64-A4-31-30-30-31-A2-6D-58-CD-0F-A0-"  // "fP":{"uid":"1002","puid":"1001","mX":4000}
            + "A2-63-73-2C-"  // "cs":44
            + "A2-69-63-C3-"  // "ic":true
            + "A3-73-4D-73-96-24-28-2C-30-31-32-"  // "sMs":[36,40,44,48,49,50]
            + "A3-73-41-43-9A-24-28-2C-30-31-32-16-07-12-0D",  // "sAC":[36,40,44,48,49,50,22,7,18,13]
            PhomFrames.Eaten(eat, new PhomHints([36, 40, 44, 48, 49, 50], [], [36, 40, 44, 48, 49, 50, 22, 7, 18, 13])));
        FrameAssert.Golden(
            """[5,{"cmd":853,"fP":{"uid":"1002","puid":"1001","mX":4000},"cs":44,"ic":true}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "84-"  // map of 4
            + "A3-63-6D-64-CD-03-55-"  // "cmd":853
            + "A2-66-50-83-A3-75-69-64-A4-31-30-30-32-A4-70-75-69-64-A4-31-30-30-31-A2-6D-58-CD-0F-A0-"  // "fP":{"uid":"1002","puid":"1001","mX":4000}
            + "A2-63-73-2C-"  // "cs":44
            + "A2-69-63-C3",  // "ic":true
            PhomFrames.Eaten(eat));

        // No card is ever moved when one is eaten (the owner's rule): cmc is not a field of this frame.
        Assert.DoesNotContain("cmc", FrameAssert.Keys(PhomFrames.Eaten(eat, NoHints)));
        Assert.DoesNotContain("sMs", FrameAssert.Keys(PhomFrames.Eaten(eat, NoHints)));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Eaten(eat with { VictimId = 1002 }));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Eaten(eat with { Amount = 0 }));
    }

    [Fact]
    public void A_lay_numbers_its_melds_and_a_send_names_the_meld_of_each_card()
    {
        FrameAssert.Golden(
            """[5,{"cmd":854,"uid":"1002","mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-03-56-"  // "cmd":854
            + "A3-75-69-64-A4-31-30-30-32-"  // "uid":"1002"
            + "A3-6D-65-73-92-82-A4-6D-65-69-64-01-A2-63-73-93-24-28-2C-82-A4-6D-65-69-64-02-A2-63-73-93-30-31-32",  // "mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]
            PhomFrames.Laid(1002, [new PhomMeld(1, [36, 40, 44]), new PhomMeld(2, [48, 49, 50])]));
        FrameAssert.Golden(
            """[5,{"cmd":856,"uid":"1001","aMs":[{"meid":1,"cs":19}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-03-58-"  // "cmd":856
            + "A3-75-69-64-A4-31-30-30-31-"  // "uid":"1001"
            + "A3-61-4D-73-91-82-A4-6D-65-69-64-01-A2-63-73-13",  // "aMs":[{"meid":1,"cs":19}]
            PhomFrames.Sent(1001, [new PhomSent(MeldId: 1, Card: 19)]));

        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Laid(1002, []));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Laid(1002, [new PhomMeld(1, [36, 40])]));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Laid(1002, [new PhomMeld(1, [36, 40, 44]), new PhomMeld(1, [48, 49, 50])]));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Sent(1001, []));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Sent(1001, [new PhomSent(0, 19)]));
    }

    [Fact]
    public void A_round_played_out_ends_on_its_last_discard_and_a_win_on_its_melds()
    {
        FrameAssert.Golden(
            """[5,{"cmd":855,"fP":{"uid":"1001","pS":4,"cs":47},"ps":[{"uid":"1001","mX":-6000,"fT":2,"m":494000,"pt":47,"cs":[27,26,29,34,41,17],"mes":[{"meid":3,"cs":[0,4,8]}]},{"uid":"1002","mX":5980,"fT":11,"m":305980,"pt":13,"cs":[22,7,18],"mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-03-57-"  // "cmd":855
            + "A2-66-50-83-A3-75-69-64-A4-31-30-30-31-A2-70-53-04-A2-63-73-2F-"  // "fP":{"uid":"1001","pS":4,"cs":47}
            + "A2-70-73-92-"  // "ps": array of 2
            + "87-A3-75-69-64-A4-31-30-30-31-A2-6D-58-D1-E8-90-A2-66-54-02-A1-6D-CE-00-07-89-B0-A2-70-74-2F-A2-63-73-96-1B-1A-1D-22-29-11-A3-6D-65-73-91-82-A4-6D-65-69-64-03-A2-63-73-93-00-04-08-"  // {"uid":"1001","mX":-6000,"fT":2,"m":494000,"pt":47,"cs":[27,26,29,34,41,17],"mes":[{"meid":3,"cs":[0,4,8]}]}
            + "87-A3-75-69-64-A4-31-30-30-32-A2-6D-58-CD-17-5C-A2-66-54-0B-A1-6D-CE-00-04-AB-3C-A2-70-74-0D-A2-63-73-93-16-07-12-A3-6D-65-73-92-82-A4-6D-65-69-64-01-A2-63-73-93-24-28-2C-82-A4-6D-65-69-64-02-A2-63-73-93-30-31-32",  // {"uid":"1002","mX":5980,"fT":11,"m":305980,"pt":13,"cs":[22,7,18],"mes":[{"meid":1,"cs":[36,40,44]},{"meid":2,"cs":[48,49,50]}]}
            PhomFrames.LastDiscard(1001, card: 47,
            [
                new PhomResultRow(1001, Balance: 494_000, Net: -6_000, Place: 2, Points: 47, [27, 26, 29, 34, 41, 17], [new PhomMeld(3, [0, 4, 8])]),
                new PhomResultRow(1002, Balance: 305_980, Net: 5_980, Place: 11, Points: 13, [22, 7, 18], [new PhomMeld(1, [36, 40, 44]), new PhomMeld(2, [48, 49, 50])]),
            ]));
        FrameAssert.Golden(
            """[5,{"cmd":855,"fP":{"uid":"1001","pS":6,"lCs":[{"cs":[0,4,8]},{"cs":[13,14,15]},{"cs":[26,30,34]}]},"ps":[{"uid":"1001","mX":5000,"fT":10,"m":505000,"pt":13,"cs":[0,4,8,13,14,15,26,30,34,51]},{"uid":"1002","mX":-5000,"fT":0,"m":295000,"pt":75,"cs":[36,40,44,48,22,7,18,19,41]}]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-CD-03-57-"  // "cmd":855
            + "A2-66-50-83-A3-75-69-64-A4-31-30-30-31-A2-70-53-06-A3-6C-43-73-93-81-A2-63-73-93-00-04-08-81-A2-63-73-93-0D-0E-0F-81-A2-63-73-93-1A-1E-22-"  // "fP":{"uid":"1001","pS":6,"lCs":[{"cs":[0,4,8]},{"cs":[13,14,15]},{"cs":[26,30,34]}]}
            + "A2-70-73-92-"  // "ps": array of 2
            + "86-A3-75-69-64-A4-31-30-30-31-A2-6D-58-CD-13-88-A2-66-54-0A-A1-6D-CE-00-07-B4-A8-A2-70-74-0D-A2-63-73-9A-00-04-08-0D-0E-0F-1A-1E-22-33-"  // {"uid":"1001","mX":5000,"fT":10,"m":505000,"pt":13,"cs":[0,4,8,13,14,15,26,30,34,51]}
            + "86-A3-75-69-64-A4-31-30-30-32-A2-6D-58-D1-EC-78-A2-66-54-00-A1-6D-CE-00-04-80-58-A2-70-74-4B-A2-63-73-99-24-28-2C-30-16-07-12-13-29",  // {"uid":"1002","mX":-5000,"fT":0,"m":295000,"pt":75,"cs":[36,40,44,48,22,7,18,19,41]}
            PhomFrames.Declared(1001, [new PhomMeld(0, [0, 4, 8]), new PhomMeld(0, [13, 14, 15]), new PhomMeld(0, [26, 30, 34])],
            [
                new PhomResultRow(1001, Balance: 505_000, Net: 5_000, Place: 10, Points: 13, [0, 4, 8, 13, 14, 15, 26, 30, 34, 51], []),
                new PhomResultRow(1002, Balance: 295_000, Net: -5_000, Place: 0, Points: 75, [36, 40, 44, 48, 22, 7, 18, 19, 41], []),
            ]));
    }

    [Fact]
    public void A_result_never_shows_the_undecided_word_and_has_one_row_a_seat()
    {
        PhomResultRow Row(long player, int place) => new(player, 100, 0, place, 0, [], []);
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.LastDiscard(1001, 47, [Row(1001, 11), Row(1002, 13)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.LastDiscard(1001, 47, [Row(1001, 11), Row(1002, 1)]));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.LastDiscard(1001, 47, [Row(1001, 11), Row(1001, 2)]));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.LastDiscard(1003, 47, [Row(1001, 11), Row(1002, 2)]));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.LastDiscard(1001, 47, [Row(1001, 11)]));

        // A dry win has no melds to show; the frame still has lCs.
        Assert.Contains("fP.lCs", FrameAssert.Keys(PhomFrames.Declared(1001, [], [Row(1001, 6), Row(1002, 0)])));
    }

    [Fact]
    public void A_refusal_carries_the_code_the_client_has_words_for_and_the_words()
    {
        FrameAssert.Golden(
            """[5,{"cmd":1,"c":406,"mgs":"Ph\u1EA3i h\u1EA1 tr\u01B0\u1EDBc khi \u0111\u00E1nh b\u00E0i!"}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "83-"  // map of 3
            + "A3-63-6D-64-01-"  // "cmd":1
            + "A1-63-CD-01-96-"  // "c":406
            + "A3-6D-67-73-D9-25-50-68-E1-BA-A3-69-20-68-E1-BA-A1-20-74-72-C6-B0-E1-BB-9B-63-20-6B-68-69-20-C4-91-C3-A1-6E-68-20-62-C3-A0-69-21",  // "mgs":"Ph\u1EA3i h\u1EA1 tr\u01B0\u1EDBc khi \u0111\u00E1nh b\u00E0i!"
            PhomFrames.Refused(PhomRefusalCode.LayFirst, "Phải hạ trước khi đánh bài!"));
        Assert.Throws<ArgumentOutOfRangeException>(() => PhomFrames.Refused((PhomRefusalCode)404, "x"));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.Refused(PhomRefusalCode.Eat, ""));
    }

    [Fact]
    public void A_resume_snapshot_draws_every_dealt_seat_and_carries_one_hand_the_receivers()
    {
        var resume = new PhomResume(
            PlayerId: 1002,
            Hand: [44, 36, 40, 22, 7, 18, 19, 41, 12],
            TurnPlayerId: 1002,
            TurnMillisecondsLeft: 14_500,
            StockLeft: 5,
            Table: [],
            Progress,
            new PhomTurnHints(EatFromPlayerId: 1001, new PhomHints([], [], [36, 40, 44, 22, 7, 18, 19, 41, 12])));
        FrameAssert.Golden(
            """[5,{"cmd":202,"b":2000,"gS":3,"rmT":14500,"aid":1,"Mu":4,"hpwd":false,"tfeg":5000,"ps":[{"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pi":true,"pS":4,"rmC":9,"dCs":[38,14],"sCs":[]},{"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false,"pi":true,"pS":1,"rmC":9,"dCs":[13,21,43],"sCs":[44],"cs":[44,36,40,22,7,18,19,41,12],"ssc":true,"puid":"1001","sAC":[36,40,44,22,7,18,19,41,12]},{"uid":"1003","sit":2,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false,"pi":false,"pS":0}],"re":1,"cP":"1002","ns":5,"mes":[]}]""",
            "92-"  // array of 2
            + "05-"  // 5
            + "8D-"  // map of 13
            + "A3-63-6D-64-CC-CA-"  // "cmd":202
            + "A1-62-CD-07-D0-"  // "b":2000
            + "A2-67-53-03-"  // "gS":3
            + "A3-72-6D-54-CD-38-A4-"  // "rmT":14500
            + "A3-61-69-64-01-"  // "aid":1
            + "A2-4D-75-04-"  // "Mu":4
            + "A4-68-70-77-64-C2-"  // "hpwd":false
            + "A4-74-66-65-67-CD-13-88-"  // "tfeg":5000
            + "A2-70-73-93-"  // "ps": array of 3
            + "8C-A3-75-69-64-A4-31-30-30-31-A3-73-69-74-00-A2-64-6E-A8-70-6C-61-79-65-72-30-31-A1-6D-CE-00-07-A1-20-A1-43-C3-A1-61-A9-2F-61-2F-30-33-2E-70-6E-67-A1-72-C2-A2-70-69-C3-A2-70-53-04-A3-72-6D-43-09-A3-64-43-73-92-26-0E-A3-73-43-73-90-"  // {"uid":"1001","sit":0,"dn":"player01","m":500000,"C":true,"a":"/a/03.png","r":false,"pi":true,"pS":4,"rmC":9,"dCs":[38,14],"sCs":[]}
            + "DE-00-10-A3-75-69-64-A4-31-30-30-32-A3-73-69-74-01-A2-64-6E-A8-70-6C-61-79-65-72-30-32-A1-6D-CE-00-04-93-E0-A1-43-C2-A1-61-A9-2F-61-2F-30-37-2E-70-6E-67-A1-72-C2-A2-70-69-C3-A2-70-53-01-A3-72-6D-43-09-A3-64-43-73-93-0D-15-2B-A3-73-43-73-91-2C-A2-63-73-99-2C-24-28-16-07-12-13-29-0C-A3-73-73-63-C3-A4-70-75-69-64-A4-31-30-30-31-A3-73-41-43-99-24-28-2C-16-07-12-13-29-0C-"  // {"uid":"1002","sit":1,"dn":"player02","m":300000,"C":false,"a":"/a/07.png","r":false,"pi":true,"pS":1,"rmC":9,"dCs":[13,21,43],"sCs":[44],"cs":[44,36,40,22,7,18,19,41,12],"ssc":true,"puid":"1001","sAC":[36,40,44,22,7,18,19,41,12]}
            + "89-A3-75-69-64-A4-31-30-30-33-A3-73-69-74-02-A2-64-6E-A8-70-6C-61-79-65-72-30-33-A1-6D-CE-00-03-D0-90-A1-43-C2-A1-61-A9-2F-61-2F-30-39-2E-70-6E-67-A1-72-C2-A2-70-69-C2-A2-70-53-00-"  // {"uid":"1003","sit":2,"dn":"player03","m":250000,"C":false,"a":"/a/09.png","r":false,"pi":false,"pS":0}
            + "A2-72-65-01-"  // "re":1
            + "A2-63-50-A4-31-30-30-32-"  // "cP":"1002"
            + "A2-6E-73-05-"  // "ns":5
            + "A3-6D-65-73-90",  // "mes":[]
            PhomFrames.ResumeSnapshot(Table, resume));

        // The bar the client draws is 20 s at the most; a seat not to act gets no suggestion; the hand is the receiver's.
        var late = PhomFrames.ResumeSnapshot(Table, resume with { TurnMillisecondsLeft = 23_500 });
        Assert.Equal(20_000, ((JsonObject)late[1]!)["rmT"]!.GetValue<long>());
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.ResumeSnapshot(Table, resume with { PlayerId = 1001 }));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.ResumeSnapshot(Table, resume with { PlayerId = 1003, Turn = null }));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.ResumeSnapshot(Table, resume with { Seats = Progress[..2] }));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.ResumeSnapshot(Table, resume with { Table = [new PhomTableMeld(1003, 1, [48, 49, 50])] }));
        Assert.ThrowsAny<ArgumentException>(() => PhomFrames.ResumeSnapshot(Table with { Phase = TablePhase.Waiting }, resume));

        // Exactly one row has cs, and it is the receiver's.
        var rows = (JsonArray)((JsonObject)PhomFrames.ResumeSnapshot(Table, resume with { Turn = null })[1]!)["ps"]!;
        Assert.Equal(["1002"], rows.Select(row => (JsonObject)row!).Where(row => row.ContainsKey("cs")).Select(row => row["uid"]!.GetValue<string>()));
        Assert.DoesNotContain(rows.Select(row => (JsonObject)row!), row => row.ContainsKey("ssc") || row.ContainsKey("sAC"));
    }
}
