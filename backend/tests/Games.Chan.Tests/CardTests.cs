namespace Games.Chan.Tests;

public sealed class CardTests
{
    /// <summary>The client names a card by <c>Utils7992.getCardNameByID</c> (Utils7992.ts:14-57): face id/4, rank face%8+2, suit ceil((id+1)/32).</summary>
    [Fact]
    public void Every_id_maps_as_the_client_names_it()
    {
        Assert.Equal(100, Card.Deck.Count);
        foreach (var card in Card.Deck)
        {
            var face = card.Id / 4;
            Assert.Equal(face, card.Face.Value);
            if (face == 24)
            {
                Assert.True(card.Face.IsChiChi);
                Assert.Null(card.Face.Suit);
                continue;
            }

            Assert.Equal((face % 8) + 2, card.Face.Rank);
            var clientSuit = (int)Math.Ceiling((card.Id + 1) / 32.0);
            Assert.Equal(clientSuit - 1, (int)card.Face.Suit!.Value);
        }
    }

    [Fact]
    public void The_red_faces_are_the_clients_red_cards()
    {
        int[] red = [6, 7, 22, 23, 24];
        for (var face = 0; face < Face.Count; face++)
        {
            Assert.Equal(red.Contains(face), new Face(face).IsRed);
        }
    }

    [Fact]
    public void Faces_are_built_from_rank_and_suit()
    {
        Assert.Equal(0, Face.Of(2, Suit.Myriads).Value);
        Assert.Equal(7, Face.Of(9, Suit.Myriads).Value);
        Assert.Equal(13, Face.Of(7, Suit.Coins).Value);
        Assert.Equal(23, Face.Of(9, Suit.Strings).Value);
        Assert.Equal(new Card(53), Card.Of(new Face(13), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Face.Of(1, Suit.Coins));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(100));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Face(25));
    }

    [Fact]
    public void Rank_pairs_need_one_rank_and_two_suits_and_never_take_chi_chi()
    {
        var thatVan = Face.Of(7, Suit.Coins);
        Assert.True(thatVan.MakesRankPairWith(Face.Of(7, Suit.Strings)));
        Assert.True(thatVan.MakesRankPairWith(Face.Of(7, Suit.Myriads)));
        Assert.False(thatVan.MakesRankPairWith(thatVan));
        Assert.False(thatVan.MakesRankPairWith(Face.Of(8, Suit.Coins)));
        Assert.False(Face.ChiChi.MakesRankPairWith(Face.ChiChi));
        Assert.True(Face.ChiChi.PairsWith(Face.ChiChi));
        for (var face = 0; face < 24; face++)
        {
            Assert.False(new Face(face).PairsWith(Face.ChiChi));
        }
    }
}
