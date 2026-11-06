namespace Games.XiDach;

/// <summary>
/// How the open hands stand when the dealer's turn comes, as far as its plan cares (docs/THIET-KE-XI-HOANG-GIA.md §4.4): what decides
/// whether a dealer of age draws on.
/// </summary>
public enum DealerFacing
{
    /// <summary>Every open hand has three cards or more: the dealer checks them all once it is of age, and draws no more.</summary>
    LongHands = 1,

    /// <summary>Some open hand has two cards: past its age, the dealer draws on while it is at most 16.</summary>
    ShortHands = 2,
}

/// <summary>
/// How likely a dealer's target is from two first cards under fair draws — weighed at the deal, before any player has drawn, to choose the
/// dealer's two cards for an admin's set result (docs/THIET-KE-XI-HOANG-GIA.md §18.2). By ranks alone, with neither a card nor an
/// allocation, it takes the steps of <see cref="DealerPlan"/> under the ace rule of <see cref="Hand"/> — a test weighs every target from
/// every two ranks both ways and finds the very whole numbers <see cref="DealerTurns"/> finds with the plan itself.
/// </summary>
public static class DealerOdds
{
    /// <summary>
    /// The weight of the fair turns from <paramref name="firstRank"/> and <paramref name="secondRank"/> that end on <paramref name="target"/>'s
    /// kind and points (its pair is the two ranks' own) when the dealer faces <paramref name="facing"/> — a whole number over
    /// <see cref="DealerTurns.Denominator"/> of the deck's cards. <paramref name="deck"/> counts the cards left of each rank (index 1..13),
    /// the two first ones already out. The two ranks are no natural: a natural has no turn.
    /// </summary>
    public static long Weight(DealerTarget target, int firstRank, int secondRank, IReadOnlyList<int> deck, DealerFacing facing)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(deck);
        if (target.IsNatural)
        {
            throw new ArgumentException("A natural is decided by the deal alone: it has no turn to weigh.", nameof(target));
        }

        if (firstRank is < 1 or > Card.RanksPerSuit || secondRank is < 1 or > Card.RanksPerSuit)
        {
            throw new ArgumentOutOfRangeException(nameof(firstRank), $"Ranks are 1 to {Card.RanksPerSuit}, not {firstRank} and {secondRank}.");
        }

        if (deck.Count != Card.RanksPerSuit + 1 || deck[0] != 0 || deck.Any(count => count is < 0 or > 4))
        {
            throw new ArgumentException("The deck counts 0 to 4 cards of each rank 1..13 (index 0 unused).", nameof(deck));
        }

        if (!Enum.IsDefined(facing))
        {
            throw new ArgumentOutOfRangeException(nameof(facing), facing, "The dealer faces long hands or short ones.");
        }

        var aces = (firstRank == 1 ? 1 : 0) + (secondRank == 1 ? 1 : 0);
        if (aces == 2 || (aces == 1 && Math.Max(firstRank, secondRank) >= 10))
        {
            throw new ArgumentException("Two first cards that make a natural have no turn to weigh.", nameof(firstRank));
        }

        var counts = deck.ToArray();
        var tail = new long[DealerTurns.MostDraws + 1];
        var cardsLeft = counts.Sum();
        for (var drawn = 0; drawn <= DealerTurns.MostDraws; drawn++)
        {
            tail[drawn] = 1;
            for (var draw = drawn; draw < DealerTurns.MostDraws; draw++)
            {
                tail[drawn] *= Math.Max(cardsLeft - draw, 1);
            }
        }

        long Walk(int cards, int faces, int heldAces, bool ofAge, int depth, long numerator)
        {
            var (total, kind) = Count(cards, faces, heldAces);
            var canDraw = cards < Hand.MostCards && total < Hand.Best;

            // DealerPlan: draw to the age; then, of age and neither bust nor five cards (either stops the drawing anyway), draw on while
            // a two-card hand is left to check and the dealer is at most 16.
            var draws = !ofAge && canDraw && total < Hand.DealerAge;
            if (!draws)
            {
                ofAge = true;
                draws = facing == DealerFacing.ShortHands && canDraw && total <= DealerPlan.DrawsOnAtMost;
            }

            if (!draws)
            {
                return Meets(target, total, kind) ? numerator * tail[depth] : 0;
            }

            long weight = 0;
            for (var rank = 1; rank <= Card.RanksPerSuit; rank++)
            {
                var left = counts[rank];
                if (left == 0)
                {
                    continue;
                }

                counts[rank]--;
                weight += Walk(cards + 1, faces + Face(rank), heldAces + (rank == 1 ? 1 : 0), ofAge, depth + 1, numerator * left);
                counts[rank]++;
            }

            return weight;
        }

        return Walk(2, Face(firstRank) + Face(secondRank), aces, ofAge: false, depth: 0, numerator: 1);
    }

    /// <summary>What a card counts when it is not an ace (aces are counted by the hand they are in).</summary>
    private static int Face(int rank) => rank == 1 ? 0 : Math.Min(rank, 10);

    /// <summary><see cref="Hand.Of"/>'s total and kind for a hand of no natural: <paramref name="cards"/> cards, its aces apart.</summary>
    private static (int Total, HandKind Kind) Count(int cards, int faces, int aces)
    {
        var (lowAce, highAce) = Hand.AceValues(cards);
        var best = -1;
        var lowest = int.MaxValue;
        for (var high = 0; high <= aces; high++)
        {
            var total = faces + (high * highAce) + ((aces - high) * lowAce);
            lowest = Math.Min(lowest, total);
            if (total <= Hand.Best)
            {
                best = Math.Max(best, total);
            }
        }

        var counted = best >= 0 ? best : lowest;
        var kind = lowest >= Hand.OverPointFrom ? HandKind.OverPoint
            : counted > Hand.Best ? HandKind.Busted
            : cards == Hand.MostCards ? HandKind.FiveCards
            : HandKind.Point;
        return (counted, kind);
    }

    private static bool Meets(DealerTarget target, int total, HandKind kind) => target.Kind switch
    {
        HandKind.Point => kind == HandKind.Point && total == target.Points,
        HandKind.Busted => kind is HandKind.Busted or HandKind.OverPoint,
        _ => kind == target.Kind,
    };
}
