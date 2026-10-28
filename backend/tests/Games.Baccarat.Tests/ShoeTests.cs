using static Games.Baccarat.Tests.Deals;

namespace Games.Baccarat.Tests;

/// <summary>Eight fresh decks a round: cards drawn uniformly from what is left, dealt by the tableau.</summary>
public sealed class ShoeTests
{
    [Fact]
    public void A_draw_picks_among_the_cards_left_by_number()
    {
        var shoe = new Shoe(new ScriptedSource(0, 0, Shoe.Size - 3, 6));
        // Draw 0 is the first ace of hearts; again 0 is the next of the seven left; the last of the 414 is a king of spades;
        // 6 among 413 (6 aces of hearts left) is the next card number, the two of hearts.
        Assert.Equal([C(1), C(1), C(13, Suit.Spade), C(2)], [shoe.Draw(), shoe.Draw(), shoe.Draw(), shoe.Draw()]);
    }

    [Fact]
    public void Eight_of_each_card_and_no_more()
    {
        var shoe = new Shoe(new ScriptedSource([.. Enumerable.Repeat(0, Shoe.Size)]));
        var drawn = Enumerable.Range(0, Shoe.Size).Select(_ => shoe.Draw()).ToList();
        Assert.All(drawn.GroupBy(card => card.Code), group => Assert.Equal(Shoe.Decks, group.Count()));
        Assert.Equal(Card.Count, drawn.Select(card => card.Code).Distinct().Count());
        Assert.Throws<InvalidOperationException>(() => shoe.Draw());
    }

    [Fact]
    public void A_deal_follows_the_tableau_in_the_deal_order()
    {
        // Player A♥ 2♥ (3) draws 3♥ → 6; Banker 4♥ K♣ (4) against a 3 draws 6♥ → 0.
        var coup = Shoe.Deal(new ScriptedSource(DrawsFor(C(1), C(4), C(2), C(13, Suit.Club), C(3), C(6))));
        Assert.Equal(new Coup([C(1), C(2), C(3)], [C(4), C(13, Suit.Club), C(6)]), coup);

        // A natural: four cards, nothing more drawn (the scripted source would fail on a fifth draw).
        var natural = Shoe.Deal(new ScriptedSource(DrawsFor(C(9), C(3), C(13, Suit.Diamond), C(4))));
        Assert.Equal(4, natural.CardCount);
    }

    [Fact]
    public void A_source_out_of_range_is_caught()
    {
        Assert.Throws<InvalidOperationException>(() => new Shoe(new BrokenSource(Shoe.Size)).Draw());
        Assert.Throws<InvalidOperationException>(() => new Shoe(new BrokenSource(-1)).Draw());
    }

    /// <summary>
    /// 200,000 seeded deals land near the exact odds (OddsTests): within 5 standard deviations of each class's count —
    /// a broken draw (a card never drawn, a skewed pick) is far outside.
    /// </summary>
    [Fact]
    public void Many_deals_land_on_the_exact_odds()
    {
        const int Rounds = 200_000;
        var random = new SeededSource(42);
        var seen = new Dictionary<OutcomeClass, int>();
        for (var i = 0; i < Rounds; i++)
        {
            var outcome = OutcomeClass.Of(Shoe.Deal(random));
            seen[outcome] = seen.GetValueOrDefault(outcome) + 1;
        }

        Near(0.446247, seen.Where(p => p.Key.Winner == Winner.Player).Sum(p => p.Value));
        Near(0.458597, seen.Where(p => p.Key.Winner == Winner.Banker).Sum(p => p.Value));
        Near(0.095156, seen.Where(p => p.Key.Winner == Winner.Tie).Sum(p => p.Value));
        Near(0.074699, seen.Where(p => p.Key.PlayerPair).Sum(p => p.Value));
        Near(0.074699, seen.Where(p => p.Key.BankerPair).Sum(p => p.Value));

        static void Near(double p, int count)
        {
            var expected = p * Rounds;
            var sigma = Math.Sqrt(Rounds * p * (1 - p));
            Assert.InRange(count, expected - (5 * sigma), expected + (5 * sigma));
        }
    }

    private sealed class BrokenSource(int value) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => value;
    }
}
