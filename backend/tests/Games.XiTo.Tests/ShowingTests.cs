using static Games.XiTo.Tests.TestCards;

namespace Games.XiTo.Tests;

/// <summary>The cards face up say who bets first in a street (docs/THIET-KE-XI-TO.md X7): groups count, runs and suits do not.</summary>
public sealed class ShowingTests
{
    [Fact]
    public void One_card_by_its_face_then_its_suit()
    {
        Assert.True(S("A♣").Key > S("K♠").Key);
        Assert.True(S("9♠").Key > S("9♥").Key);
        Assert.True(S("9♦").Key > S("9♣").Key);
    }

    [Fact]
    public void Groups_rank_as_in_a_hand_and_four_cards_of_a_suit_or_in_a_row_are_nothing()
    {
        string[] strongestFirst =
        [
            "8♠ 8♥ 8♦ 8♣",
            "7♠ 7♥ 7♦ A♣",
            "8♠ 8♥ 7♦ 7♣",
            "7♠ 7♥ A♦ K♣",
            "A♠ K♠ Q♠ J♠",
            "A♥ K♠ Q♦ 7♣",
        ];
        var showings = strongestFirst.Select(S).ToArray();
        Assert.Equal([HandKind.FourOfAKind, HandKind.Triple, HandKind.TwoPair, HandKind.Pair, HandKind.HighCard, HandKind.HighCard], showings.Select(s => s.Kind));
        for (var i = 1; i < showings.Length; i++)
        {
            Assert.True(showings[i - 1].Key > showings[i].Key, $"{strongestFirst[i - 1]} must beat {strongestFirst[i]}");
        }
    }

    [Fact]
    public void Two_seats_never_show_as_much()
    {
        // Every two showings of two cards that share no card — two seats' — are never equal.
        var deck = Card.Deck;
        var showings = new List<Showing>();
        for (var a = 0; a < deck.Length; a++)
        {
            for (var b = a + 1; b < deck.Length; b++)
            {
                showings.Add(new Showing([deck[a], deck[b]]));
            }
        }

        var compared = 0;
        for (var i = 0; i < showings.Count; i++)
        {
            for (var j = i + 1; j < showings.Count; j++)
            {
                if (showings[i].Cards.Intersect(showings[j].Cards).Any())
                {
                    continue;
                }

                compared++;
                Assert.True(showings[i].Key != showings[j].Key, $"{string.Join(' ', showings[i].Cards)} shows as much as {string.Join(' ', showings[j].Cards)}");
            }
        }

        Assert.Equal(496, showings.Count);
        Assert.Equal(496 * 435 / 2, compared);
    }
}
