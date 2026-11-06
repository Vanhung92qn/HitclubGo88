namespace Games.XiDach;

/// <summary>
/// One way the dealer's turn can go from its two cards against the hands it checks: the ranks it draws, in order; how likely fair draws
/// make exactly them, as a whole number over <see cref="DealerTurns.Denominator"/>; and the turn itself, laid by <see cref="DealerPlan"/>
/// on cards of those ranks. A turn depends on the ranks alone (the dealer's totals, and so every check and result, do), never on suits.
/// </summary>
public sealed record DealerTurn(IReadOnlyList<int> Ranks, long Weight, DealerPlan Plan);

/// <summary>
/// The ways the dealer's turn can go at the plan (docs/THIET-KE-XI-HOANG-GIA.md §18.2-18.3): <see cref="DealerPlan.Make"/> itself, asked
/// card by card, branched on every rank the deck still holds whenever it asks for one — at most three draws, so at most 13³ ways. What the
/// admin's levers choose among; the lever's turn is then laid again by <see cref="Lay"/> on the very cards chosen, so a steered dealer
/// plays by the one strategy the rules have, and its plan replays from the stored cards like any other.
/// </summary>
public static class DealerTurns
{
    /// <summary>The most cards a dealer draws: from two to five.</summary>
    public const int MostDraws = Hand.MostCards - 2;

    /// <summary>
    /// The common denominator of the turns' weights when <paramref name="cardsLeft"/> cards are left: n (n − 1) (n − 2) — fair draws of
    /// three cards in order. A turn of k draws weighs (Π the cards of its rank left at each draw) × the remaining factors.
    /// </summary>
    public static long Denominator(int cardsLeft)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cardsLeft);
        long denominator = 1;
        for (var draw = 0; draw < MostDraws; draw++)
        {
            denominator *= Math.Max(cardsLeft - draw, 1);
        }

        return denominator;
    }

    /// <summary>
    /// Every way the dealer's turn can go from <paramref name="firstTwo"/> against <paramref name="hands"/>, drawing from the cards that
    /// <paramref name="outCards"/> — every card out in the round, the dealer's two and every hand's — does not hold. The weights add up to
    /// <see cref="Denominator"/> of the cards left: the ways cover every fair turn once.
    /// </summary>
    public static IReadOnlyList<DealerTurn> All(IReadOnlyList<Card> firstTwo, IReadOnlyList<OpenHand> hands, IReadOnlyCollection<Card> outCards)
    {
        ArgumentNullException.ThrowIfNull(firstTwo);
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(outCards);
        var deck = DeckByRank(outCards.Concat(firstTwo));
        var cardsLeft = deck.Sum(cards => cards.Count);
        var tail = new long[MostDraws + 1];
        for (var drawn = 0; drawn <= MostDraws; drawn++)
        {
            tail[drawn] = 1;
            for (var draw = drawn; draw < MostDraws; draw++)
            {
                tail[drawn] *= Math.Max(cardsLeft - draw, 1);
            }
        }

        var turns = new List<DealerTurn>();
        var ranks = new List<int>();
        var taken = new int[Card.RanksPerSuit + 1];

        void Walk(long numerator)
        {
            DealerPlan plan;
            try
            {
                var asked = 0;
                var seen = new int[Card.RanksPerSuit + 1];
                plan = DealerPlan.Make(firstTwo, hands, _ =>
                {
                    if (asked == ranks.Count)
                    {
                        throw new AnotherCardNeeded();
                    }

                    var rank = ranks[asked++];
                    return deck[rank][seen[rank]++];
                });
            }
            catch (AnotherCardNeeded)
            {
                var branched = false;
                for (var rank = 1; rank <= Card.RanksPerSuit; rank++)
                {
                    var left = deck[rank].Count - taken[rank];
                    if (left == 0)
                    {
                        continue;
                    }

                    branched = true;
                    ranks.Add(rank);
                    taken[rank]++;
                    Walk(numerator * left);
                    taken[rank]--;
                    ranks.RemoveAt(ranks.Count - 1);
                }

                if (!branched)
                {
                    throw new InvalidOperationException("The deck is empty.");
                }

                return;
            }

            turns.Add(new DealerTurn([.. ranks], numerator * tail[ranks.Count], plan));
        }

        Walk(1);
        return turns;
    }

    /// <summary>One of <paramref name="turns"/>, each as likely as its weight: the fair dealer's turn, given that it is one of them.</summary>
    public static DealerTurn Pick(IReadOnlyList<DealerTurn> turns, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(random);
        var total = 0L;
        foreach (var turn in turns)
        {
            total = turn.Weight > 0 ? checked(total + turn.Weight) : throw new ArgumentException("A turn weighs more than nothing.", nameof(turns));
        }

        if (total is 0 or > int.MaxValue)
        {
            throw new ArgumentException($"Turns weighing {total} in all cannot be picked from.", nameof(turns));
        }

        long pick = random.NextBelow((int)total);
        if (pick < 0 || pick >= total)
        {
            throw new InvalidOperationException($"The random source drew {pick}, outside [0, {total}).");
        }

        foreach (var turn in turns)
        {
            if (pick < turn.Weight)
            {
                return turn;
            }

            pick -= turn.Weight;
        }

        throw new InvalidOperationException("The turns' weights are wrong.");
    }

    /// <summary>
    /// Cards of <paramref name="ranks"/>, in order, each drawn evenly among the deck's cards of its rank that <paramref name="outCards"/>
    /// and the ones before it do not hold: the suits a fair draw of those ranks would bring.
    /// </summary>
    public static IReadOnlyList<Card> Realize(IReadOnlyList<int> ranks, IReadOnlyCollection<Card> outCards, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        ArgumentNullException.ThrowIfNull(outCards);
        ArgumentNullException.ThrowIfNull(random);
        var taken = new HashSet<Card>(outCards);
        var cards = new List<Card>(ranks.Count);
        foreach (var rank in ranks)
        {
            var choices = Enumerable.Range(0, 4).Select(suit => Card.Of(rank, suit)).Where(card => !taken.Contains(card)).ToList();
            if (choices.Count == 0)
            {
                throw new InvalidOperationException($"No card of rank {rank} is left in the deck.");
            }

            var pick = random.NextBelow(choices.Count);
            if (pick < 0 || pick >= choices.Count)
            {
                throw new InvalidOperationException($"The random source drew {pick}, outside [0, {choices.Count}).");
            }

            taken.Add(choices[pick]);
            cards.Add(choices[pick]);
        }

        return cards;
    }

    /// <summary>The dealer's turn laid on exactly <paramref name="draws"/>: its plan must ask for every one of them and no more.</summary>
    public static DealerPlan Lay(IReadOnlyList<Card> firstTwo, IReadOnlyList<OpenHand> hands, IReadOnlyList<Card> draws)
    {
        ArgumentNullException.ThrowIfNull(draws);
        var next = 0;
        var plan = DealerPlan.Make(
            firstTwo,
            hands,
            _ => next < draws.Count ? draws[next++] : throw new InvalidOperationException("The dealer's plan asks for more cards than were chosen for it."));
        return next == draws.Count
            ? plan
            : throw new InvalidOperationException($"The dealer's plan took {next} of the {draws.Count} cards chosen for it.");
    }

    /// <summary>The deck's cards by rank (index 1..13), lowest index first, without <paramref name="outCards"/>.</summary>
    internal static List<Card>[] DeckByRank(IEnumerable<Card> outCards)
    {
        var isOut = new bool[Card.Count];
        foreach (var card in outCards)
        {
            isOut[card.Index] = true;
        }

        var deck = new List<Card>[Card.RanksPerSuit + 1];
        for (var rank = 0; rank <= Card.RanksPerSuit; rank++)
        {
            deck[rank] = [];
        }

        for (var index = 0; index < Card.Count; index++)
        {
            if (!isOut[index])
            {
                var card = new Card(index);
                deck[card.Rank].Add(card);
            }
        }

        return deck;
    }

    /// <summary>The plan asked for a card beyond the ones the walk has chosen so far: the walk branches there.</summary>
    private sealed class AnotherCardNeeded() : Exception("The dealer's plan asked for a card beyond the ones chosen so far.");
}
