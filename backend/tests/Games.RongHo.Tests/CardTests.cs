namespace Games.RongHo.Tests;

/// <summary>
/// Cards against the client's own card code (RHViewController.ts:1597-1605: 4 × the rank letter's index in
/// "a23456789tjqk" + the suit letter's index in "scdh") and its colours (RHAnim.ts:274, 309: Bích "B" and Tép "T" are black;
/// MauBinh_CardLib.ts:67-69 draws suit code 0..3 as B, T, R, C).
/// </summary>
public sealed class CardTests
{
    [Fact]
    public void Every_card_writes_the_rank_letter_then_the_suit_letter_and_reads_back()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var kind = 0; kind < Card.Kinds; kind++)
        {
            var card = Card.OfKind(kind);
            var wire = card.Wire();
            Assert.Equal("a23456789tjqk"[card.Rank - 1], wire[0]);
            Assert.Equal("scdh"[(int)card.Suit], wire[1]);
            Assert.Equal(card, Card.FromWire(wire));
            Assert.Equal(kind, card.Kind);
            Assert.True(seen.Add(wire));
        }

        Assert.Equal(52, seen.Count);
    }

    [Theory]
    [InlineData("as", 0)]
    [InlineData("ac", 1)]
    [InlineData("2s", 4)]
    [InlineData("td", 38)]
    [InlineData("kh", 51)]
    public void The_kind_is_the_clients_card_code(string wire, int code)
    {
        Assert.Equal(code, Card.FromWire(wire).Kind);
    }

    [Fact]
    public void Spades_and_clubs_are_black_diamonds_and_hearts_red()
    {
        Assert.True(new Card(5, Suit.Spades).IsBlack);
        Assert.True(new Card(5, Suit.Clubs).IsBlack);
        Assert.False(new Card(5, Suit.Diamonds).IsBlack);
        Assert.False(new Card(5, Suit.Hearts).IsBlack);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(14)]
    public void A_rank_outside_ace_to_king_cannot_exist(int rank)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Card(rank, Suit.Spades));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("1s")]
    [InlineData("as ")]
    [InlineData("AS")]
    [InlineData("ax")]
    public void A_string_that_is_not_a_card_is_refused(string wire)
    {
        Assert.Throws<ArgumentException>(() => Card.FromWire(wire));
    }
}
