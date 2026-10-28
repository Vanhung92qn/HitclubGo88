namespace Games.RongHo.Tests;

/// <summary>
/// The shoe over EVERY draw it can make: all 416 × 415 scripted pairs of positions. Each deal must be two different cards of
/// the shoe, and every pair of card kinds must come out exactly as often as the shoe holds it (8 × 8, or 8 × 7 for the same
/// card twice) — so the deal is uniform over physical card pairs.
/// </summary>
public sealed class ShoeTests
{
    [Fact]
    public void Every_draw_of_the_shoe_deals_each_pair_of_cards_as_often_as_the_shoe_holds_it()
    {
        var counts = new int[Card.Kinds, Card.Kinds];
        var deals = 0;
        for (var dragon = 0; dragon < Shoe.Size; dragon++)
        {
            for (var tiger = 0; tiger < Shoe.Size - 1; tiger++)
            {
                var coup = Shoe.Deal(new Scripted(dragon, tiger));
                counts[coup.DragonCard.Kind, coup.TigerCard.Kind]++;
                deals++;
            }
        }

        Assert.Equal(172_640, deals);
        Assert.Equal(Shoe.Deals, deals);
        foreach (var (coup, weight) in Deals.AllWeighted())
        {
            Assert.Equal(weight, counts[coup.DragonCard.Kind, coup.TigerCard.Kind]);
        }
    }

    [Fact]
    public void The_tiger_never_draws_the_dragons_own_card()
    {
        // Position 0 for the Dragon, then position 0 of the remaining 415 is the shoe's position 1: the Tiger skips the
        // Dragon's card. Positions 0 and 1 hold kinds 0 and 1, the ace of spades and the ace of clubs.
        var coup = Shoe.Deal(new Scripted(0, 0));
        Assert.Equal(Card.OfKind(0), coup.DragonCard);
        Assert.Equal(Card.OfKind(1), coup.TigerCard);

        // The Dragon at 52 (the second ace of spades) and the Tiger at 52 of the rest = the shoe's 53.
        var skipped = Shoe.Deal(new Scripted(52, 52));
        Assert.Equal(Card.OfKind(0), skipped.DragonCard);
        Assert.Equal(Card.OfKind(1), skipped.TigerCard);
    }

    [Fact]
    public void The_five_kinds_of_deal_count_up_to_every_deal()
    {
        Assert.Equal(12_896, Shoe.DealsOf(CoupKind.Tie));
        Assert.Equal(39_936, Shoe.DealsOf(CoupKind.DragonBlack));
        Assert.Equal(39_936, Shoe.DealsOf(CoupKind.DragonRed));
        Assert.Equal(39_936, Shoe.DealsOf(CoupKind.TigerBlack));
        Assert.Equal(39_936, Shoe.DealsOf(CoupKind.TigerRed));
        Assert.Equal(Shoe.Deals, Enum.GetValues<CoupKind>().Sum(Shoe.DealsOf));
    }

    /// <summary>A forced deal of a kind, over every draw it can make: always of that kind, each pair of card kinds exactly as
    /// often as the shoe holds it — a forced deal is any deal of its kind, equally likely.</summary>
    [Theory]
    [InlineData(CoupKind.DragonBlack)]
    [InlineData(CoupKind.DragonRed)]
    [InlineData(CoupKind.TigerBlack)]
    [InlineData(CoupKind.TigerRed)]
    [InlineData(CoupKind.Tie)]
    public void A_deal_of_a_kind_is_every_deal_of_that_kind_equally_likely(CoupKind kind)
    {
        var counts = new Dictionary<(int, int), int>();
        for (var draw = 0; draw < Shoe.DealsOf(kind); draw++)
        {
            var coup = Shoe.DealOf(kind, new Scripted(draw));
            Assert.Equal(kind, coup.Kind);
            var pair = (coup.DragonCard.Kind, coup.TigerCard.Kind);
            counts[pair] = counts.GetValueOrDefault(pair) + 1;
        }

        var expected = Deals.AllWeighted().Where(deal => deal.Coup.Kind == kind).ToList();
        Assert.Equal(expected.Count, counts.Count);
        foreach (var (coup, weight) in expected)
        {
            Assert.Equal(weight, counts[(coup.DragonCard.Kind, coup.TigerCard.Kind)]);
        }
    }

    [Fact]
    public void The_cryptographic_source_deals_two_cards()
    {
        var coup = Shoe.Deal(new CryptoRandomSource());
        Assert.InRange(coup.DragonCard.Kind, 0, 51);
        Assert.InRange(coup.TigerCard.Kind, 0, 51);
    }
}
