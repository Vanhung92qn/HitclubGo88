using Games.MauBinh.FlatScoops;
using static Games.MauBinh.Tests.TestCards;

namespace Games.MauBinh.Tests;

public sealed class RowTests
{
    [Theory]
    [InlineData("As 2c 3d 4h 5s", 277, RowKind.Straight)] // the ace low: the lowest straight
    [InlineData("2s 3c 4d 5h 6s", 278, RowKind.Straight)]
    [InlineData("Ts Jc Qd Kh As", 286, RowKind.Straight)] // the ace high: the highest
    [InlineData("9s Tc Jd Qh Ks", 285, RowKind.Straight)]
    [InlineData("As 2s 3s 4s 5s", 558, RowKind.StraightFlush)] // client quirk: the ace counts 14 here
    [InlineData("9h Th Jh Qh Kh", 557, RowKind.StraightFlush)]
    [InlineData("7s 7c 7d 7h 2s", 483, RowKind.FourOfAKind)]
    [InlineData("3s 3c 9d 9h 9s", 417, RowKind.FullHouse)] // by the three
    [InlineData("2d 5d 9d Jd Kd", 353, RowKind.Flush)]
    [InlineData("8s 8c 8d Kh 2s", 212, RowKind.Triple)]
    [InlineData("4s 4c Jd Jh As", 147, RowKind.TwoPair)] // by the higher pair
    [InlineData("Qs Qc 3d 7h 9s", 80, RowKind.Pair)]
    [InlineData("As Kc 9d 7h 2s", 0, RowKind.HighCard)] // every high card is 0
    [InlineData("Ks Kc 4d", 81, RowKind.Pair)]
    [InlineData("As Ac Ad", 218, RowKind.Triple)]
    [InlineData("Qs Kc Ad", 0, RowKind.HighCard)] // three cards are never a straight
    public void A_row_scores_as_the_client_scores_it(string row, int mark, RowKind kind)
    {
        Assert.Equal(mark, RowMark.Of(Row(row)));
        Assert.Equal(kind, RowMark.KindOf(mark));
    }

    /// <summary>The client's own table (getSpecialCard, BV:3629-3636), chosen by the owner (L1).</summary>
    [Theory]
    [InlineData("8s 8c 8d", RowPosition.Front, 3)]
    [InlineData("8s 8c 2d", RowPosition.Front, 1)]
    [InlineData("3s 3c 9d 9h 9s", RowPosition.Middle, 2)]
    [InlineData("7s 7c 7d 7h 2s", RowPosition.Middle, 7)]
    [InlineData("9h Th Jh Qh Kh", RowPosition.Middle, 9)]
    [InlineData("2d 5d 9d Jd Kd", RowPosition.Middle, 1)]
    [InlineData("3s 3c 9d 9h 9s", RowPosition.Back, 1)]
    [InlineData("7s 7c 7d 7h 2s", RowPosition.Back, 4)]
    [InlineData("9h Th Jh Qh Kh", RowPosition.Back, 5)]
    [InlineData("8s 8c 8d Kh 2s", RowPosition.Back, 1)]
    public void A_row_wins_the_chi_of_the_client_table(string row, RowPosition position, int chi) =>
        Assert.Equal(chi, FlatScoopsRules.Rules.RowMultiplier(RowMark.Of(Row(row)), position));

    [Theory]
    [InlineData("Ks Qc 9d 5h 3s", "Kc Qd 8d 6h 4s", 1)] // the client's own comparison calls this a tie
    [InlineData("As Kc 9d 7h 2s", "Ac Kd 9h 7c 3s", -1)]
    [InlineData("As Kc 9d 7h 2s", "Ac Kd 9h 7c 2d", 0)]
    [InlineData("Qs Qc 3d 7h 9s", "Qd Qh 3c 7d Ts", -1)] // same pair: kickers
    [InlineData("4s 4c Jd Jh As", "4d 4h Js Jc Kd", 1)] // same two pair: kicker
    [InlineData("5s 5c Jd Jh As", "4d 4h Js Jc Ad", 1)] // the lower pair
    [InlineData("2d 5d 9d Jd Kd", "2h 5h 9h Th Kh", 1)] // same top: the next card
    [InlineData("As 2s 3s 4s 5s", "Th Jh Qh Kh Ah", -1)] // both 558: the royal is higher
    [InlineData("As 2c 3d 4h 5s", "Ac 2d 3h 4s 5c", 0)]
    [InlineData("Ks 9c 3d", "Kc 9d 2h", 1)]
    [InlineData("Ks Kc 4d", "Kd Kh 3s", 1)]
    public void Two_players_rows_break_ties_the_standard_way(string a, string b, int expected)
    {
        Assert.Equal(expected, RowContest.Compare(Row(a), Row(b), FlatScoopsRules.Rules));
        Assert.Equal(-expected, RowContest.Compare(Row(b), Row(a), FlatScoopsRules.Rules));
    }

    [Fact]
    public void A_higher_score_always_wins_whatever_the_cards() =>
        // Ace-high flush (353 band) beats a straight to the ace (286) though its cards look lower.
        Assert.Equal(1, RowContest.Compare(Row("2d 3d 4d 5d 7d"), Row("Ts Jc Qd Kh As"), FlatScoopsRules.Rules));
}
