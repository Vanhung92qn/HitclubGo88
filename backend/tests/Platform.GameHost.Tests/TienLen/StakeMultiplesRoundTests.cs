using System.Text.Json;
using System.Text.Json.Nodes;
using Games.TienLen;
using Platform.GameHost.Games.TienLen;
using Platform.GameHost.Tables;
using Platform.Protocol.Tables;
using Platform.Protocol.TienLen;
using static Platform.GameHost.Tests.TienLen.TestCards;
using static Platform.GameHost.Tests.TienLen.TestTables;

namespace Platform.GameHost.Tests.TienLen;

/// <summary>
/// A round of Tiến Lên Miền Nam (StakeMultiples, 3001) as its host tells it on the generation-B wire (docs/cong/go88/THIET-KE-BAN-CHOI.md,
/// B5; docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.3), with no table and no database: a table of four played until every place is taken —
/// a seat goes out and the round goes on, its last play chopped and paid; a seat that never played knocked out —, every 251 after
/// which a free trick is led marked <c>nR</c> and no other, and a 252 with the play that ended the round, a place and a mark on every
/// row. Four pair-straights led are refused in the words of the rule sheet; an instant win marks its losers by the thối they paid.
/// </summary>
public sealed class StakeMultiplesRoundTests
{
    private const long Stake = 1_000;

    private static readonly TienLenGame Game = new(TienLenVariants.StakeMultiplesGameId, TableWireKind.GenerationB);

    // A (seat 0) leads every trick to its 2♥ and goes out first; B (seat 1) chops that 2♥ with four sixes and goes out second on a
    // pair of aces, which ends the round; C (seat 2) plays its 5♣ once and is left with twelve, the 2♣ among them; D (seat 3) never
    // plays — knocked out when A goes out — and holds the 2♠ and the 2♦. No hand is an instant win (no dragon, no six pairs, one four
    // of a kind, no colour alone).
    private const string AHand = "3s 5d 5h 7s 8s 9s 10s Js Qs Kc Kh Ah 2h";
    private const string BHand = "4c 6s 6c 6d 6h 8c 9d 10d Jd Qd Kd As Ad";
    private const string CHand = "3c 4s 4d 5c 7c 8d 9c 10c Jc Qc Ks Ac 2c";
    private const string DHand = "3d 3h 4h 5s 7d 7h 8h 9h 10h Jh Qh 2s 2d";

    /// <summary>
    /// "D bét, C ba", and the last play of a seat that went out chopped: A first, B second — its pair of aces ends the round and is
    /// <c>fP</c> —, C third, D knocked out below them. D pays A two stakes and its two twos (2 + 1 + ½ stake = 3½), C pays B one stake,
    /// A pays B its chopped 2♥ (one stake); the rake is 2 % of what A and B are paid at the end. C holds a two and is marked with
    /// nothing: at a table with a seat knocked out nobody else pays thối.
    /// </summary>
    [Fact]
    public void A_table_of_four_is_told_seat_by_seat_until_every_place_is_taken()
    {
        var step = Begun(DealOf(firstSeat: 0, AHand, BHand, CHand, DHand));
        var moves = new List<JsonArray>();
        foreach (var (seat, cards) in new (int, string?)[]
        {
            (0, "3s"), (1, "4c"), (2, "5c"), (3, null), (0, "Ah"), (1, null), (2, null),
            (0, "7s 8s 9s 10s Js Qs"), (1, null), (2, null), (3, null),
            (0, "5d 5h"), (1, null), (2, null), (3, null),
            (0, "Kc Kh"), (1, null), (2, null), (3, null),
            (0, "2h"),
            (1, "6s 6c 6d 6h"), (2, null),
            (1, "8c 9d 10d Jd Qd Kd"), (2, null),
        })
        {
            step = Moved(step, seat, cards);
            Assert.Null(step.Finished);
            moves.Add(Assert.Single(Frames(step)));
        }

        // Every 251 says whether a free trick follows it. One is led after six of them — the three passes that end a trick, the fourth
        // seat's or, once D is knocked out and A is out, the third's — and after no other: nR true on those, nR false on the rest (on A's
        // last card too, which B may still beat: a 251 without nR would leave the patched client to open a trick there).
        Assert.All(moves, move => Assert.Contains(move[1]!["nR"]?.GetValueKind(), new JsonValueKind?[] { JsonValueKind.True, JsonValueKind.False }));
        Assert.Equal(
            [6, 10, 14, 18, 21, 23],
            moves.Select((move, index) => (move, index)).Where(each => (bool)each.move[1]!["nR"]!).Select(each => each.index));

        // A goes out on the 2♥: an ordinary 251 of its one card, B to act. B's four sixes name A as the seat that pays one stake.
        Assert.Equal(
            $$$"""[5,{"cmd":251,"fP":{"uid":"{{{Uid(0)}}}","pS":1,"dCs":{{{Wire("2h")}}}},"tP":{"uid":"{{{Uid(1)}}}","pS":3},"nR":false}]""",
            moves[19].ToJsonString());
        Assert.Equal(
            (Uid(0), 1_000L, -1_000L, Uid(2)),
            ((string)moves[20][1]!["fP"]!["puid"]!, (long)moves[20][1]!["fP"]!["mX"]!, (long)moves[20][1]!["fP"]!["lm"]!, (string)moves[20][1]!["tP"]!["uid"]!));

        // B's pair of aces ends it: the 252 alone.
        var end = Moved(step, 1, "As Ad");
        Assert.Empty(end.Tell);
        var finished = end.Finished ?? throw new Xunit.Sdk.XunitException("B went out second and only C still plays: the round is over.");
        Assert.Equal([2_430L, 1_980L, -1_000L, -3_500L], finished.Seats.OrderBy(seat => seat.Seat).Select(seat => seat.Net));
        Assert.Equal((4_500L, 90L), (finished.Collected, finished.Rake));

        Assert.Equal(
            $$"""[5,{"cmd":252,"fP":{"uid":"{{Uid(1)}}","dCs":{{Wire("As Ad")}},"m":501980,"mX":1980,"wI":2,"lT":0},"ps":["""
            + $$"""{"uid":"{{Uid(0)}}","m":502430,"mX":2430,"cs":[],"wI":1,"lT":0,"dCs":[]},"""
            + $$"""{"uid":"{{Uid(2)}}","m":499000,"mX":-1000,"cs":{{Wire("3c 4s 4d 7c 8d 9c 10c Jc Qc Ks Ac 2c")}},"wI":3,"lT":0},"""
            + $$"""{"uid":"{{Uid(3)}}","m":496500,"mX":-3500,"cs":{{Wire(DHand)}},"wI":4,"lT":1}]}]""",
            finished.Result.Tell(Paid(finished)).ToWire().ToJsonString());
    }

    /// <summary>"Lưu ý: 4 Đôi Thông không vô vòng tự do": refused in the sheet's own words, and nothing is told.</summary>
    [Fact]
    public void Four_pair_straights_led_are_refused_in_the_words_of_the_rule_sheet()
    {
        var begun = Begun(DealOf(firstSeat: 0, "5s 5c 6s 6c 7s 7c 8s 8c 4s 9d 10h Jc Qd", "3s 3c 4c 9s 10s Js Qs Ks As 2s 2h Kh Ad"));
        var refused = Assert.IsType<RoundStep.Refused>(begun.Next.Handle(0, TienLenWire.Play, Play("5s 5c 6s 6c 7s 7c 8s 8c")));
        Assert.Equal("4 Đôi Thông không vô vòng tự do.", refused.Words);
        Assert.Equal(TienLenWords.FourPairStraightMayNotLead, refused.Words);
    }

    /// <summary>
    /// A win at the deal: every row its thirteen and its mark — "thối" for a loser charged for a two or a bomb it held, nothing for one
    /// that held none, nothing for the winner. Never "cóng": nobody is knocked out at the deal.
    /// </summary>
    [Theory]
    [InlineData("4s 4c 5s 5c 6s 6d 2h 7s 8d 9s 10d Js Qd", 2L, -4_500L)]
    [InlineData("4s 5c 6d 7s 8c 9d 10s Jc Qd Ks Ac 4d 5h", 0L, -2_000L)]
    public void An_instant_win_marks_a_loser_by_the_thoi_it_paid(string loserHand, long mark, long loserNet)
    {
        var won = Begun(DealOf(firstSeat: 0, loserHand, "3s 3c 3d 3h 6h 7h 8h 9h 10h Jh Qh Kh Ad"));
        var finished = won.Finished ?? throw new Xunit.Sdk.XunitException("Four threes win at the deal.");
        var rows = finished.Result.Tell(Paid(finished)).ToWire()[1]!["ps"]!.AsArray().Select(row => row!.AsObject()).ToList();
        Assert.Equal(
            [(Uid(0), mark, loserNet, false), (Uid(1), 0L, -loserNet - (-loserNet / 50), true)],
            rows.Select(row => ((string)row["uid"]!, (long)row["lT"]!, (long)row["mX"]!, row.ContainsKey("whR"))));
    }

    private static RoundStep.Moved Begun(Deal deal) =>
        Assert.IsType<RoundStep.Moved>(Game.Deal(Request(deal, Stake), new DealingSource(deal)).Begin());

    private static RoundStep.Moved Moved(RoundStep.Moved from, int seat, string? cards) =>
        Assert.IsType<RoundStep.Moved>(cards is null ? from.Next.Handle(seat, TienLenWire.Pass, Pass()) : from.Next.Handle(seat, TienLenWire.Play, Play(cards)));

    private static List<JsonArray> Frames(RoundStep.Moved step) =>
        [.. step.Tell.Select(told => Assert.IsType<Narration.Public>(told).Frame.ToWire())];
}
