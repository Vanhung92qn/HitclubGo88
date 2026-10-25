using static Games.Phom.Tests.TestCards;

namespace Games.Phom.Tests;

public sealed class MeldTests
{
    [Fact]
    public void A_card_has_the_clients_code_and_counts_its_face()
    {
        // GameCard.decodeCard (MauBinh_CardLib.ts:46-52): S = code % 4 + 1 (B, T, R, C), N = floor(code / 4) + 1.
        Assert.Equal(0, C("As").Code);
        Assert.Equal(4, C("2s").Code);
        Assert.Equal(51, C("Kh").Code);
        Assert.Equal(Suit.Diamonds, new Card(42).Suit);
        Assert.Equal(11, new Card(42).Face);
        Assert.Equal(1, C("Ac").Points);
        Assert.Equal(13, C("Kd").Points);
        Assert.Equal(1 + 10 + 13, S("Ah 10s Kc").Points);
    }

    [Theory]
    [InlineData("5s 5c 5d", MeldKind.Set)]
    [InlineData("5s 5c 5d 5h", MeldKind.Set)]
    [InlineData("As 2s 3s", MeldKind.Run)]
    [InlineData("Jh Qh Kh", MeldKind.Run)]
    [InlineData("3d 4d 5d 6d 7d 8d", MeldKind.Run)]
    public void Sets_and_runs_are_melds(string cards, MeldKind kind)
    {
        Assert.Equal(kind, Meld.Classify(S(cards))?.Kind);
    }

    [Theory]
    [InlineData("5s 5c")]
    [InlineData("Qh Kh Ah")]
    [InlineData("Kh Ah 2h")]
    [InlineData("3d 4d 5c")]
    [InlineData("3d 4d 6d")]
    [InlineData("5s 5c 6c")]
    public void Anything_else_is_no_meld(string cards)
    {
        // The ace is low: it starts a run and never follows the king; a run never goes around.
        Assert.Null(Meld.Classify(S(cards)));
    }

    [Fact]
    public void A_set_takes_its_fourth_card_and_a_run_a_card_at_either_end()
    {
        var set = Meld.Classify(S("9s 9c 9d"))!;
        Assert.Equal(S("9s 9c 9d 9h"), set.Extend(C("9h"))?.Cards);
        Assert.Null(set.Extend(C("10h")));
        Assert.Null(set.Extend(C("9h"))!.Extend(C("9s")));

        var run = Meld.Classify(S("3d 4d 5d"))!;
        Assert.Equal(S("2d 3d 4d 5d"), run.Extend(C("2d"))?.Cards);
        Assert.Equal(S("3d 4d 5d 6d"), run.Extend(C("6d"))?.Cards);
        Assert.Null(run.Extend(C("6h")));
        Assert.Null(run.Extend(C("7d")));
        Assert.Null(Meld.Classify(S("Jd Qd Kd"))!.Extend(C("Ad")));
    }

    [Fact]
    public void Every_meld_of_a_hand_is_found()
    {
        // Four of a face: the four and each three of them; the row 2♥…7♥ of six: four of three, three of four, two of
        // five, one of six.
        var melds = Meld.AllIn(S("7s 7c 7d 7h 2h 3h 4h 5h 6h"));
        Assert.Equal(5, melds.Count(m => m.Kind == MeldKind.Set));
        Assert.Equal(10, melds.Count(m => m.Kind == MeldKind.Run));
        Assert.All(melds, meld => Assert.Equal(meld, Meld.Classify(meld.Cards)));
    }
}
