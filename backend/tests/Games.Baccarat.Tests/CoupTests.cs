using static Games.Baccarat.Tests.Deals;

namespace Games.Baccarat.Tests;

/// <summary>A coup: only what the tableau deals exists; who wins; the pairs by rank.</summary>
public sealed class CoupTests
{
    [Fact]
    public void Higher_points_win_and_equal_points_tie()
    {
        var player = Coup([9, 13], [3, 4]);
        Assert.Equal((9, 7), (player.PlayerPoints, player.BankerPoints));
        Assert.Equal(Winner.Player, player.Winner);
        Assert.True(player.IsNatural);

        var banker = Coup([2, 3, 13], [1, 2, 6]);
        Assert.Equal((5, 9), (banker.PlayerPoints, banker.BankerPoints));
        Assert.Equal(Winner.Banker, banker.Winner);
        Assert.False(banker.IsNatural);
        Assert.Equal(6, banker.CardCount);

        var tie = Coup([6, 1], [3, 4]);
        Assert.Equal(Winner.Tie, tie.Winner);
        Assert.Equal(4, tie.CardCount);
    }

    [Fact]
    public void A_pair_is_two_cards_of_the_same_rank_not_of_the_same_points()
    {
        var pairs = new Coup([C(7, Suit.Heart), C(7, Suit.Spade), C(2)], [C(13, Suit.Club), C(13, Suit.Diamond), C(2)]);
        Assert.True(pairs.PlayerPair);
        Assert.True(pairs.BankerPair);

        // A ten and a king both count 0 — the rules image's "giống điểm" read literally — but are not a pair (owner, §10.Q2).
        var none = new Coup([C(10), C(13), C(5)], [C(11), C(12), C(1)]);
        Assert.False(none.PlayerPair);
        Assert.False(none.BankerPair);

        // A pair is in the first two cards: a third card matching one of them makes none.
        Assert.False(Coup([2, 3, 2], [4, 3]).PlayerPair);
    }

    [Fact]
    public void A_coup_the_tableau_would_not_deal_cannot_exist()
    {
        // The Player on 5 must draw; on 6 must stand.
        Assert.Throws<ArgumentException>(() => Coup([2, 3], [10, 7]));
        Assert.Throws<ArgumentException>(() => Coup([3, 3, 1], [10, 7]));
        // A natural stops everyone.
        Assert.Throws<ArgumentException>(() => Coup([4, 4, 1], [1, 2]));
        Assert.Throws<ArgumentException>(() => Coup([1, 1, 1], [9, 13]));
        // The Banker on 3 draws unless the Player's third is an 8; on 6 only against a 6 or 7.
        Assert.Throws<ArgumentException>(() => Coup([1, 1, 8], [1, 2, 4]));
        Assert.Throws<ArgumentException>(() => Coup([1, 1, 6], [3, 3]));
        Assert.Throws<ArgumentException>(() => Coup([1, 1, 5], [3, 3, 1]));
        // Two or three cards a hand.
        Assert.Throws<ArgumentException>(() => Coup([1], [2, 3]));
        Assert.Throws<ArgumentException>(() => Coup([1, 1, 1, 1], [2, 3]));
        // What the tableau deals is fine: the Banker on 3 against an 8 stands; on 6 against a 6 draws.
        Assert.Equal(5, Coup([1, 1, 8], [1, 2]).CardCount);
        Assert.Equal(6, Coup([1, 1, 6], [3, 3, 1]).CardCount);
    }

    [Fact]
    public void The_deal_order_is_player_banker_player_banker_then_the_thirds()
    {
        var coup = new Coup([C(1), C(2), C(3)], [C(4), C(13, Suit.Club), C(6)]);
        Assert.Equal([C(1), C(4), C(2), C(13, Suit.Club), C(3), C(6)], coup.InDealOrder());
    }

    [Fact]
    public void Coups_are_equal_by_their_cards()
    {
        Assert.Equal(Coup([9, 13], [3, 4]), Coup([9, 13], [3, 4]));
        Assert.Equal(Coup([9, 13], [3, 4]).GetHashCode(), Coup([9, 13], [3, 4]).GetHashCode());
        Assert.NotEqual(Coup([9, 13], [3, 4]), Coup([13, 9], [3, 4]));
        Assert.NotEqual(Coup([9, 13], [3, 4]), Coup([9, 13], [4, 3]));
    }
}
