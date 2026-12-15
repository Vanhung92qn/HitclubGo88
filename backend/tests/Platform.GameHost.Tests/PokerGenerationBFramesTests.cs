using Platform.Protocol.Poker;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Tests;

/// <summary>
/// Poker's frames on the generation-B wire (Hitclub, Go88; docs/cong/go88/HOP-DONG-POKER.md §4-§9), character for character in JSON — the
/// only codec of its client —, beside Sunwin's of the same round: the pots counted from 1; <c>{uid:""}</c> where Sunwin's leaves out a
/// <c>tP</c> or an <c>fP</c> (a deal nobody can act on, the streets a board runs out on, a round that ran out to its end); <c>iw</c> on every
/// result row; a 202 of a running round with a board array and no row dealt in without its cards; no avatar. Every other byte is Sunwin's,
/// and the overloads without a wire are Sunwin's (PokerFramesTests pins those in both codecs).
/// </summary>
public sealed class PokerGenerationBFramesTests
{
    private const TableWireKind GenerationB = TableWireKind.GenerationB;

    private static readonly TableSnapshot Playing = new(
        Stake: 100,
        TablePhase.Playing,
        Seats: 5,
        ResultMilliseconds: 7_000,
        [
            new TableSeat(1001, 0, "p1", 990_000, IsOwner: true, "/a/1.png", IsReady: false, 10_000, Dealt: true),
            new TableSeat(1002, 1, "p2", 995_000, IsOwner: false, "/a/2.png", IsReady: false, 5_000, Dealt: true),
            new TableSeat(1003, 2, "p3", 1_000_000, IsOwner: false, "/a/3.png", IsReady: true, 0, Dealt: false),
        ]);

    // 1001 raised to 200 on the flop, 1002 is to act; the pot of the street before is 400.
    private static readonly PokerRoundOnTable Flop = new(
        MaxBet: 200,
        Board: [2, 50, 27],
        DealerId: 1002,
        SmallBlindId: 1002,
        BigBlindId: 1001,
        Pots: [400],
        Seats: [new PokerSeatInRound(1001, PokerSeatStatus.Raise, 200, 9_600), new PokerSeatInRound(1002, PokerSeatStatus.ToAct, 0, 4_800)]);

    [Fact]
    public void A_deal_names_who_acts_first_as_sunwins_does_and_nobody_as_an_empty_uid()
    {
        var first = PokerFrames.Deal([0, 3], [1001, 1002, 1003], dealerId: 1001, smallBlindId: 1002, bigBlindId: 1003, firstPlayerId: 1001, GenerationB);
        Assert.Equal(PokerFrames.Deal([0, 3], [1001, 1002, 1003], 1001, 1002, 1003, 1001).ToJsonString(), first.ToJsonString());

        // Sunwin's leaves tP out; the generation-B page reads tP.uid unchecked (PokerController.ts:299) and finds no seat by "".
        Assert.Equal(
            """[5,{"cmd":750,"cs":[],"lpi":["1001","1002"],"tP":{"uid":""},"D":"1002","sb":{"uid":"1002"},"bb":{"uid":"1001"}}]""",
            PokerFrames.Deal([], [1001, 1002], dealerId: 1002, smallBlindId: 1002, bigBlindId: 1001, firstPlayerId: null, GenerationB).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":750,"cs":[],"lpi":["1001","1002"],"D":"1002","sb":{"uid":"1002"},"bb":{"uid":"1001"}}]""",
            PokerFrames.Deal([], [1001, 1002], 1002, 1002, 1001, null, TableWireKind.Sunwin).ToJsonString());
    }

    [Fact]
    public void A_new_street_counts_its_pots_from_1_and_a_street_the_board_runs_out_on_names_nobody()
    {
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":"1003","pS":1,"cb":200,"m":2800},"tP":{"uid":"1002"},"cmc":[2,50,27],"pots":[{"id":1,"m":1200}],"mb":0}]""",
            PokerFrames.Street(new PokerMove(1003, PokerSeatStatus.Fold, 200, 2_800), nextPlayerId: 1002, [2, 50, 27], [1_200], GenerationB).ToJsonString());

        // The first street of a run-out: the move that closed the street before, and nobody to act.
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":"1002","pS":2,"cb":2800,"m":0},"tP":{"uid":""},"cmc":[2,50,27],"pots":[{"id":1,"m":1200},{"id":2,"m":400}],"mb":0}]""",
            PokerFrames.Street(new PokerMove(1002, PokerSeatStatus.Call, 2_800, 0), nextPlayerId: null, [2, 50, 27], [1_200, 400], GenerationB).ToJsonString());

        // Every street after it: no move, nobody to act — where Sunwin's frame has neither.
        Assert.Equal(
            """[5,{"cmd":753,"fP":{"uid":""},"tP":{"uid":""},"cmc":[5,26,32,43],"pots":[{"id":1,"m":1200},{"id":2,"m":400}],"mb":0}]""",
            PokerFrames.Street(closing: null, nextPlayerId: null, [5, 26, 32, 43], [1_200, 400], GenerationB).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":753,"cmc":[5,26,32,43],"pots":[{"id":0,"m":1200},{"id":1,"m":400}],"mb":0}]""",
            PokerFrames.Street(null, null, [5, 26, 32, 43], [1_200, 400], TableWireKind.Sunwin).ToJsonString());
    }

    [Fact]
    public void A_result_marks_each_row_won_when_its_net_is_above_0_and_counts_its_pots_from_1()
    {
        var frame = PokerFrames.Finished(
            new PokerLastMove(PokerSeatStatus.Call, StreetBet: 400, new PokerSeatResult(1001, Chips: 10_294, RealMoney: 20_294, Net: 294, new PokerShownHand(2, [1, 46], [1, 48, 51, 25, 26]))),
            [
                new PokerSeatResult(1002, Chips: 5_294, RealMoney: 12_294, Net: 294, new PokerShownHand(2, [3, 41], [3, 48, 51, 25, 26])),
                new PokerSeatResult(1003, Chips: 0, RealMoney: 900, Net: -600, new PokerShownHand(2, [32, 28], [32, 48, 51, 25, 26])),
            ],
            [48, 51, 25, 26, 4],
            [new PokerPot(1_800, [1001, 1002]), new PokerPot(800, [1001, 1002])],
            GenerationB);
        Assert.Equal(
            """[5,{"cmd":752,"fP":{"uid":"1001","pS":2,"cb":400,"m":10294,"mX":294,"iw":true,"rM":20294,"rh":2,"cs":[1,46],"ph":[1,48,51,25,26]},"ps":"""
            + """[{"uid":"1002","m":5294,"mX":294,"iw":true,"rM":12294,"rh":2,"cs":[3,41],"ph":[3,48,51,25,26]},{"uid":"1003","m":0,"mX":-600,"iw":false,"rM":900,"rh":2,"cs":[32,28],"ph":[32,48,51,25,26]}],"cmc":"""
            + """[48,51,25,26,4],"pots":[{"id":1,"m":1800,"wns":["1001","1002"]},{"id":2,"m":800,"wns":["1001","1002"]}]}]""",
            frame.ToJsonString());
    }

    [Fact]
    public void A_round_the_board_ran_out_to_its_end_names_no_last_move_and_a_net_of_0_is_no_win()
    {
        // 1001 and 1002 all in before the river, the board run out to 2♠ 3♠ 4♠ 5♠ 6♠: both play the board and split the pot — a net of 0.
        Assert.Equal(
            """[5,{"cmd":752,"fP":{"uid":""},"ps":[{"uid":"1001","m":2000,"mX":0,"iw":false,"rM":1002000,"rh":8,"cs":[1,2],"ph":[4,8,12,16,20]},"""
            + """{"uid":"1002","m":2000,"mX":0,"iw":false,"rM":1002000,"rh":8,"cs":[3,41],"ph":[4,8,12,16,20]}],"cmc":[4,8,12,16,20],"pots":[{"id":1,"m":4000,"wns":["1001","1002"]}]}]""",
            PokerFrames.Finished(
                last: null,
                [
                    new PokerSeatResult(1001, 2_000, 1_002_000, 0, new PokerShownHand(8, [1, 2], [4, 8, 12, 16, 20])),
                    new PokerSeatResult(1002, 2_000, 1_002_000, 0, new PokerShownHand(8, [3, 41], [4, 8, 12, 16, 20])),
                ],
                [4, 8, 12, 16, 20],
                [new PokerPot(4_000, [1001, 1002])],
                GenerationB).ToJsonString());
    }

    [Fact]
    public void A_202_that_tells_no_round_draws_nobody_dealt_in_and_no_board_and_no_row_of_it_carries_an_avatar()
    {
        var genB = PokerFrames.Snapshot(Playing with { Wire = GenerationB }, 4_000, 20_000);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":0,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":10000,"C":true,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":5000,"C":false,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":0,"C":false,"a":"","r":true,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false}],"mMBI":4000,"MMBI":20000,"cmc":[]}]""",
            genB.ToJsonString());

        // Sunwin's: the seats dealt in marked, the avatars, no board.
        var sunwin = PokerFrames.Snapshot(Playing, 4_000, 20_000).ToJsonString();
        Assert.Equal(
            sunwin.Replace("\"/a/1.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/2.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/3.png\"", "\"\"", StringComparison.Ordinal)
                .Replace("\"pi\":true", "\"pi\":false", StringComparison.Ordinal).Replace("\"MMBI\":20000}", "\"MMBI\":20000,\"cmc\":[]}", StringComparison.Ordinal),
            genB.ToJsonString());
        Assert.Contains("\"pi\":true", sunwin, StringComparison.Ordinal);

        // A waiting table: gS 1, no board — the page reads none (PokerController.ts:179-206).
        var waiting = PokerFrames.Snapshot(Playing with { Phase = TablePhase.Waiting, Wire = GenerationB }, 4_000, 20_000)[1]!;
        Assert.Equal(1L, (long)waiting["gS"]!);
        Assert.Null(waiting["cmc"]);
        Assert.All(waiting["ps"]!.AsArray(), row => Assert.Equal(("", false), ((string)row!["a"]!, (bool)row["pi"]!)));
    }

    [Fact]
    public void A_resume_counts_its_pots_from_1_keeps_re_1_and_shows_the_receivers_own_cards_alone()
    {
        var resume = new PokerResume(1002, [48, 51], 15_000);
        var genB = PokerFrames.ResumeSnapshot(Playing with { Wire = GenerationB }, 4_000, 20_000, Flop, resume).ToJsonString();
        var sunwin = PokerFrames.ResumeSnapshot(Playing, 4_000, 20_000, Flop, resume).ToJsonString();
        Assert.Equal(
            sunwin.Replace("\"/a/1.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/2.png\"", "\"\"", StringComparison.Ordinal).Replace("\"/a/3.png\"", "\"\"", StringComparison.Ordinal)
                .Replace("\"pots\":[{\"id\":0,", "\"pots\":[{\"id\":1,", StringComparison.Ordinal),
            genB);
        Assert.Equal(
            """[5,{"cmd":202,"b":100,"gS":4,"rmT":15000,"aid":1,"Mu":5,"hpwd":false,"tfeg":7000,"ps":["""
            + """{"uid":"1001","sit":0,"dn":"p1","m":9600,"C":true,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":4,"cb":200,"pi":true},"""
            + """{"uid":"1002","sit":1,"dn":"p2","m":4800,"C":false,"a":"","r":false,"pid":0,"As":{},"rM":1000000,"pS":6,"cb":0,"pi":true,"cs":[48,51]},"""
            + """{"uid":"1003","sit":2,"dn":"p3","m":0,"C":false,"a":"","r":true,"pid":0,"As":{},"rM":1000000,"pS":0,"cb":0,"pi":false}],"mMBI":4000,"MMBI":20000,"cmc":"""
            + """[2,50,27],"D":"1002","sb":"1002","bb":"1001","mb":200,"pots":[{"id":1,"m":400}],"re":1}]""",
            genB);

        // A seat that only watches: the same with no re and no card on any row.
        var watch = PokerFrames.WatchSnapshot(Playing with { Wire = GenerationB }, 4_000, 20_000, Flop, 15_000).ToJsonString();
        Assert.Equal(genB.Replace(",\"cs\":[48,51]", "", StringComparison.Ordinal).Replace(",\"re\":1", "", StringComparison.Ordinal), watch);
    }

    [Fact]
    public void A_wire_that_is_neither_is_no_frame()
    {
        const TableWireKind Neither = (TableWireKind)7;
        Assert.Throws<ArgumentOutOfRangeException>(() => PokerFrames.Deal([], [1001, 1002], 1002, 1002, 1001, null, Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => PokerFrames.Street(null, null, [5, 26, 32], [100], Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => PokerFrames.Finished(null, [new PokerSeatResult(1001, 1, 1, 0, null), new PokerSeatResult(1002, 1, 1, 0, null)], [], [new PokerPot(2, [1001])], Neither));
        Assert.Throws<ArgumentOutOfRangeException>(() => PokerFrames.Snapshot(Playing with { Wire = Neither }, 4_000, 20_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => PokerFrames.WatchSnapshot(Playing with { Wire = Neither }, 4_000, 20_000, Flop, 0));
    }
}
