using System.Text.Json.Nodes;
using Platform.Protocol.TienLen;
using Platform.Protocol.TienLen.StakeMultiples;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tiến Lên Miền Nam's own frames on the generation-B wire (3001; docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.3), character for character in
/// JSON, the wire's one codec: the 252 of a round played until every place is taken — <c>fP</c> the play that ended it, a place and a
/// loss mark on every row —, the 252 of an instant win with its marks, and the mark of a free trick on a 251 (<c>nR</c>). Cards are
/// codes 0 to 51 (<c>(face − 1) × 4 + suit</c>): 0 and 2 are A♠ and A♦, 9 is 3♣, 5 is 2♣.
/// </summary>
public sealed class StakeMultiplesFramesTests
{
    // D's thirteen, never played: 3♦ 3♥ 4♥ 5♠ 7♦ 7♥ 8♥ 9♥ 10♥ J♥ Q♥ 2♠ 2♦.
    private static readonly int[] NeverPlayedHand = [10, 11, 15, 16, 26, 27, 31, 35, 39, 43, 47, 4, 6];

    /// <summary>
    /// "D bét, C ba": A went out first, D never played and was knocked out, B went out second on A♠ A♦ and ended the round, C was
    /// left holding 3♣ 2♣. The 252 tells B's play in <c>fP</c> with B's place; A's row has no cards and an empty <c>dCs</c>; C is third
    /// and marked with nothing, its two notwithstanding (a table with a seat knocked out charges no other seat thối); D is fourth and
    /// marked "cóng". No row for B.
    /// </summary>
    [Fact]
    public void A_252_tells_the_play_that_ended_the_round_and_a_place_and_a_mark_on_every_row()
    {
        var frame = StakeMultiplesFrames.Finished(
            new StakeMultiplesEnder(1002, [0, 2], Place: 2, Balance: 501_980, Net: 1_980),
            [
                new StakeMultiplesSeatResult(1001, Place: 1, [], LossMark.None, Balance: 502_430, Net: 2_430),
                new StakeMultiplesSeatResult(1003, Place: 3, [9, 5], LossMark.None, Balance: 499_000, Net: -1_000),
                new StakeMultiplesSeatResult(1004, Place: 4, NeverPlayedHand, LossMark.NeverPlayed, Balance: 496_500, Net: -3_500),
            ]);

        Assert.Equal(
            """[5,{"cmd":252,"fP":{"uid":"1002","dCs":[0,2],"m":501980,"mX":1980,"wI":2,"lT":0},"ps":["""
            + """{"uid":"1001","m":502430,"mX":2430,"cs":[],"wI":1,"lT":0,"dCs":[]},"""
            + """{"uid":"1003","m":499000,"mX":-1000,"cs":[9,5],"wI":3,"lT":0},"""
            + """{"uid":"1004","m":496500,"mX":-3500,"cs":[10,11,15,16,26,27,31,35,39,43,47,4,6],"wI":4,"lT":1}]}]""",
            frame.ToJsonString());

        // What the client reads of it (TLMN:1048-1199): lT on fP and on every row, cs on every row, dCs beside every empty cs.
        var payload = (JsonObject)frame[1]!;
        Assert.True(((JsonObject)payload["fP"]!).ContainsKey("lT"));
        Assert.All(payload["ps"]!.AsArray().Select(row => (JsonObject)row!), row =>
        {
            Assert.True(row.ContainsKey("lT") && row["cs"] is JsonArray);
            Assert.Equal(row["cs"]!.AsArray().Count == 0, row.ContainsKey("dCs"));
        });
    }

    [Fact]
    public void A_252_of_places_that_do_not_hold_together_never_reaches_the_wire()
    {
        var ender = new StakeMultiplesEnder(1002, [0, 2], Place: 2, Balance: 0, Net: 0);
        StakeMultiplesSeatResult Row(long player, int place, int[] cards, LossMark loss = LossMark.None) => new(player, place, cards, loss, 0, 0);

        // Two seats in one place; a place beyond the table; a row for the seat of fP; a seat out with a mark; a seat knocked out
        // with fewer than thirteen; no other seat; no play.
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender, [Row(1001, 1, []), Row(1003, 1, [9])]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender, [Row(1001, 1, []), Row(1003, 4, [9])]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender, [Row(1001, 1, []), Row(1002, 3, [9])]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender, [Row(1001, 1, [], LossMark.Held), Row(1003, 3, [9])]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender, [Row(1001, 1, []), Row(1003, 3, [9], LossMark.NeverPlayed)]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender, []));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.Finished(ender with { LastPlay = [] }, [Row(1001, 1, [])]));

        // Two seats: the first out ends it, the other is last.
        Assert.Equal(
            """[5,{"cmd":252,"fP":{"uid":"1002","dCs":[0,2],"m":0,"mX":0,"wI":1,"lT":0},"ps":[{"uid":"1001","m":0,"mX":0,"cs":[9],"wI":2,"lT":2}]}]""",
            StakeMultiplesFrames.Finished(ender with { Place = 1 }, [Row(1001, 2, [9], LossMark.Held)]).ToJsonString());
    }

    /// <summary>
    /// An instant win: Tiến Lên's 252 without <c>fP</c> — every row its thirteen, the winner's <c>whR</c> — and <c>lT</c> on every row: the
    /// client deals every hand again before it shows the result (TLMN:543) and would mark each loser "cóng" for its thirteen cards.
    /// </summary>
    [Fact]
    public void An_instant_win_marks_every_row_and_a_loser_with_thoi_held()
    {
        int[] fourThrees = [8, 9, 10, 11, 23, 27, 31, 35, 39, 43, 47, 51, 2];
        int[] withATwo = [12, 13, 16, 17, 20, 22, 7, 24, 30, 32, 38, 40, 46];
        var frame = StakeMultiplesFrames.InstantWin(
            [new TienLenInstantWinRow(1001, 495_500, -4_500, withATwo, null), new TienLenInstantWinRow(1002, 504_410, 4_410, fourThrees, 1)],
            [LossMark.Held, LossMark.None]);
        Assert.Equal(
            """[5,{"cmd":252,"ps":[{"uid":"1001","m":495500,"mX":-4500,"cs":[12,13,16,17,20,22,7,24,30,32,38,40,46],"lT":2},"""
            + """{"uid":"1002","m":504410,"mX":4410,"cs":[8,9,10,11,23,27,31,35,39,43,47,51,2],"whR":1,"lT":0}]}]""",
            frame.ToJsonString());

        // Nobody is knocked out at the deal, the winner pays nothing, and every row has its mark.
        TienLenInstantWinRow[] rows = [new(1001, 0, 0, withATwo, null), new(1002, 0, 0, fourThrees, 1)];
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.InstantWin(rows, [LossMark.NeverPlayed, LossMark.None]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.InstantWin(rows, [LossMark.None, LossMark.Held]));
        Assert.ThrowsAny<ArgumentException>(() => StakeMultiplesFrames.InstantWin(rows, [LossMark.None]));
    }

    /// <summary>
    /// Every 251 says whether the seat of its <c>tP</c> leads a free trick after it (client patch V1): <c>nR: true</c> when it does,
    /// <c>nR: false</c> when it does not — a 251 without <c>nR</c> leaves the patched client to guess as it did. A play's or a pass's,
    /// once, and on no other frame. The 251 is otherwise the generation-B wire's, byte for byte.
    /// </summary>
    [Fact]
    public void Every_251_says_whether_a_free_trick_follows_it_and_no_other_frame_does()
    {
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1003","pS":2},"tP":{"uid":"1002","pS":3},"nR":true}]""",
            StakeMultiplesFrames.MarkTrick(TienLenFrames.Passed(1003, 1002, Platform.Protocol.Tables.TableWireKind.GenerationB), freeTrick: true).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":1,"dCs":[0,2]},"tP":{"uid":"1002","pS":3},"nR":true}]""",
            StakeMultiplesFrames.MarkTrick(TienLenFrames.Played(1002, [0, 2], 1002, null, null, Platform.Protocol.Tables.TableWireKind.GenerationB), freeTrick: true).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1003","pS":2},"tP":{"uid":"1001","pS":3},"nR":false}]""",
            StakeMultiplesFrames.MarkTrick(TienLenFrames.Passed(1003, 1001, Platform.Protocol.Tables.TableWireKind.GenerationB), freeTrick: false).ToJsonString());
        Assert.Equal(
            """[5,{"cmd":251,"fP":{"uid":"1002","pS":1,"dCs":[0,2]},"tP":{"uid":"1003","pS":3},"nR":false}]""",
            StakeMultiplesFrames.MarkTrick(TienLenFrames.Played(1002, [0, 2], 1003, null, null, Platform.Protocol.Tables.TableWireKind.GenerationB), freeTrick: false).ToJsonString());

        var marked = StakeMultiplesFrames.MarkTrick(TienLenFrames.Passed(1003, 1002, Platform.Protocol.Tables.TableWireKind.GenerationB), freeTrick: false);
        Assert.Throws<ArgumentException>(() => StakeMultiplesFrames.MarkTrick(marked, freeTrick: true));
        Assert.Throws<ArgumentException>(() => StakeMultiplesFrames.MarkTrick(TienLenFrames.Deal(new TienLenDeal([8, 13, 18, 23, 24, 29, 34, 39, 40, 45, 50, 3, 4], 1001, [1001, 1002])), freeTrick: false));
    }
}
