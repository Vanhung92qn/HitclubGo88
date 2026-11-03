namespace Games.Blackjack;

/// <summary>What a set of cards counts, as the client labels it (AloneBlackJackPointIndicator.ts:152-187). Pure and total.</summary>
public static class Hand
{
    /// <summary>21: above it a hand is bust.</summary>
    public const int Best = 21;

    /// <summary>
    /// The best count not above 21 when there is one (findBestPoint): 2 to 9 their face, ten-valued 10, every ace 11 while that
    /// does not bust the hand, otherwise 1.
    /// </summary>
    public static int Points(IEnumerable<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var points = 0;
        var aces = 0;
        foreach (var card in cards)
        {
            if (card.IsAce)
            {
                aces++;
                points += 11;
            }
            else
            {
                points += card.IsTenValued ? 10 : card.Rank;
            }
        }

        while (aces > 0 && points > Best)
        {
            points -= 10;
            aces--;
        }

        return points;
    }

    /// <summary>Two cards that count 21 — before any split: after one, two cards that count 21 are a plain 21 (the rules image; setPoint's second argument, :178).</summary>
    public static bool IsBlackjack(IReadOnlyCollection<Card> cards, bool split = false)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return !split && cards.Count == 2 && Points(cards) == Best;
    }

    public static bool IsBust(IEnumerable<Card> cards) => Points(cards) > Best;

    /// <summary>
    /// The client's canSplit (AloneBlackjackFullScreenGameView.ts:1504-1520): two cards of one rank, or two ten-valued cards of any
    /// ranks — a ten and a king split. Only one split a seat: the caller asks this of a seat that has one hand.
    /// </summary>
    public static bool CanSplit(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Count == 2 && (cards[0].Rank == cards[1].Rank || (cards[0].IsTenValued && cards[1].IsTenValued));
    }

    /// <summary>The side bet's pair: the two first cards of one rank (the client's sparkle, :1253) — a ten and a king are not one.</summary>
    public static bool IsPair(IReadOnlyList<Card> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        return cards.Count == 2 && cards[0].Rank == cards[1].Rank;
    }
}
