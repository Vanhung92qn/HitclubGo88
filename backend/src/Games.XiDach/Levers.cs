namespace Games.XiDach;

/// <summary>
/// The admin's set result (docs/THIET-KE-XI-HOANG-GIA.md §18.2, the owner's Q22): the machine chooses the dealer's cards so that its turn
/// ends on the <see cref="DealerTarget"/> — its two first cards at the deal, the cards it draws at the plan. The players' cards are never
/// touched: they are dealt and drawn as without a lever. Every choice is the fair dealer's, given the target: a turn as likely as fair
/// draws make it, the suits drawn evenly. Pure; the random source is the caller's (cryptographic for money, CLAUDE.md rule 15).
/// </summary>
public static class DealerLevers
{
    /// <summary>
    /// The deal: the dealer's two first cards for <paramref name="target"/>, among the cards <paramref name="outCards"/> (the players' two
    /// each) does not hold — null when no two can make it (the deck lacks the cards). A natural is dealt as it is. Otherwise each two ranks
    /// of the right pair and no natural are weighed by how likely fair draws then end on the target, both ways the table may stand when the
    /// dealer's turn comes (<see cref="DealerOdds"/>): the players have not drawn yet. The two ranks are chosen among those weighing at
    /// least half the best, as likely as their weight and their cards are many; then their cards evenly. So 17 to 20 is dealt outright
    /// (nothing can then move it), and every target starts where it is surest — yet not always from the same two cards.
    /// <paramref name="handsOpen"/> false — every hand dealt is a natural: the dealer gets no turn and its two cards are its whole hand, so
    /// only two cards that make a plain target outright can (a bust, a Ngũ Linh or a 21 cannot: null) — the review of 2026-11-06, F2.
    /// </summary>
    public static IReadOnlyList<Card>? FirstTwo(DealerTarget target, IReadOnlyCollection<Card> outCards, IRandomSource random, bool handsOpen = true)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(outCards);
        ArgumentNullException.ThrowIfNull(random);
        var deck = DealerTurns.DeckByRank(outCards);
        var candidates = new List<(int First, int Second, long Ways, long Score)>();
        for (var first = 1; first <= Card.RanksPerSuit; first++)
        {
            for (var second = first; second <= Card.RanksPerSuit; second++)
            {
                if ((first == second) != target.Pair)
                {
                    continue;
                }

                long ways = first == second
                    ? deck[first].Count * (deck[first].Count - 1)
                    : 2L * deck[first].Count * deck[second].Count;
                if (ways == 0)
                {
                    continue;
                }

                var kind = first == 1 && second == 1 ? HandKind.DoubleAces
                    : first == 1 && second >= 10 ? HandKind.Blackjack
                    : HandKind.Point;
                long score;
                if (target.IsNatural || kind != HandKind.Point)
                {
                    if (kind != target.Kind)
                    {
                        continue;
                    }

                    score = 1;
                }
                else if (!handsOpen)
                {
                    if (target.Kind != HandKind.Point || TwoCardTotal(first, second) != target.Points)
                    {
                        continue;
                    }

                    score = 1;
                }
                else
                {
                    var counts = deck.Select(cards => cards.Count).ToArray();
                    counts[first]--;
                    counts[second]--;
                    score = DealerOdds.Weight(target, first, second, counts, DealerFacing.LongHands)
                            + DealerOdds.Weight(target, first, second, counts, DealerFacing.ShortHands);
                    if (score == 0)
                    {
                        continue;
                    }
                }

                candidates.Add((first, second, ways, score));
            }
        }

        if (candidates.Count == 0)
        {
            return null;
        }

        var best = candidates.Max(c => c.Score);
        var kept = candidates.Where(c => c.Score * 2 >= best).ToList();
        var total = kept.Sum(c => checked(c.Ways * c.Score));
        if (total > int.MaxValue)
        {
            throw new InvalidOperationException($"The dealer's two first cards weigh {total} in all: too many to pick from.");
        }

        long pick = random.NextBelow((int)total);
        if (pick < 0 || pick >= total)
        {
            throw new InvalidOperationException($"The random source drew {pick}, outside [0, {total}).");
        }

        foreach (var (first, second, ways, score) in kept)
        {
            if (pick >= ways * score)
            {
                pick -= ways * score;
                continue;
            }

            // The two ranks' cards, evenly: which card of each, and which comes first.
            var cards = DealerTurns.Realize([first, second], outCards, random);
            return Swap(random) ? [cards[1], cards[0]] : cards;
        }

        throw new InvalidOperationException("The dealer's two first cards' weights are wrong.");
    }

    /// <summary>
    /// The plan: the cards the dealer draws for its turn to end on <paramref name="target"/>, from <paramref name="firstTwo"/> against
    /// <paramref name="hands"/> (the open hands, as the plan checks them), drawing from the cards <paramref name="outCards"/> — the
    /// round's — does not hold. Among the turns that end so, one as likely as fair draws make it, its suits evenly. Null when none does:
    /// a plain 15 or 16 cannot hold while a two-card hand is left (the dealer of at most 16 draws on, §4.4), and the deck may lack a card.
    /// </summary>
    public static IReadOnlyList<Card>? DrawsFor(
        DealerTarget target, IReadOnlyList<Card> firstTwo, IReadOnlyList<OpenHand> hands, IReadOnlyCollection<Card> outCards, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(firstTwo);
        ArgumentNullException.ThrowIfNull(random);
        if (target.IsNatural || Hand.Of(firstTwo).IsNatural)
        {
            throw new ArgumentException("A natural is decided at the deal: the dealer then has no turn.", nameof(target));
        }

        var reaching = DealerTurns.All(firstTwo, hands, outCards).Where(turn => target.IsMetBy(turn.Plan.DealerCards)).ToList();
        return reaching.Count == 0 ? null : DealerTurns.Realize(DealerTurns.Pick(reaching, random).Ranks, [.. outCards, .. firstTwo], random);
    }

    /// <summary>What two ranks of no natural count (Q3: with two cards an ace counts 10 or 11 — 11 here, since the other is at most a 9).</summary>
    private static int TwoCardTotal(int first, int second)
    {
        int Face(int rank) => rank == 1 ? 0 : Math.Min(rank, 10);
        var aces = (first == 1 ? 1 : 0) + (second == 1 ? 1 : 0);
        return Face(first) + Face(second) + (aces == 1 ? 11 : 0);
    }

    private static bool Swap(IRandomSource random)
    {
        var coin = random.NextBelow(2);
        return coin is 0 or 1 ? coin == 1 : throw new InvalidOperationException($"The random source drew {coin}, outside [0, 2).");
    }
}

/// <summary>
/// Auto-lose ("auto thua", docs/THIET-KE-XI-HOANG-GIA.md §18.3, the owner's Q22): the game's dial (game.result_control); when its roll
/// strikes, the dealer draws the cards that leave the house the most on the round's real money — by the rules' own settlement, a double
/// loss's extra counted — over every way its turn can go. The players' cards and the dealer's first two are left as dealt. Pure.
/// </summary>
public static class AutoLose
{
    /// <summary>Whether a round is forced: 0 % never, 100 % always, otherwise when <paramref name="roll"/> (0..99, cryptographic) is below <paramref name="percent"/>.</summary>
    public static bool Strikes(int percent, int roll)
    {
        if (percent <= 0)
        {
            return false;
        }

        return percent >= 100 || roll < percent;
    }

    /// <summary>A round without guests (<see cref="Draws(IReadOnlyList{Card}, IReadOnlyList{OpenHand}, IReadOnlyList{HandBets}, IReadOnlyList{GuestHand}, IReadOnlyList{DealerPairBet}, IReadOnlyList{CrossBet}, IReadOnlyCollection{Card}, IRandomSource)"/>).</summary>
    public static IReadOnlyList<Card> Draws(
        IReadOnlyList<Card> firstTwo,
        IReadOnlyList<OpenHand> open,
        IReadOnlyList<HandBets> hands,
        IReadOnlyList<DealerPairBet> dealerPairs,
        IReadOnlyList<CrossBet> crosses,
        IReadOnlyCollection<Card> outCards,
        IRandomSource random) =>
        Draws(firstTwo, open, hands, [], dealerPairs, crosses, outCards, random);

    /// <summary>
    /// The cards the dealer draws from <paramref name="firstTwo"/> so that the round leaves the house the most: <paramref name="hands"/> holds
    /// every hand with its stakes (its dealer count is the plan's to fix; a natural's is 2), <paramref name="guests"/> the guests' hands —
    /// no money of their own, the cross bets on them some (docs/THIET-KE-XI-HOANG-GIA.md §19.3) —, <paramref name="open"/> the hands the
    /// plan checks, the guests' among them, in its order; <paramref name="outCards"/> every card out in the round. Ties: one as likely as
    /// fair draws make it, its suits evenly. Empty when the dealer draws nothing whatever comes.
    /// </summary>
    public static IReadOnlyList<Card> Draws(
        IReadOnlyList<Card> firstTwo,
        IReadOnlyList<OpenHand> open,
        IReadOnlyList<HandBets> hands,
        IReadOnlyList<GuestHand> guests,
        IReadOnlyList<DealerPairBet> dealerPairs,
        IReadOnlyList<CrossBet> crosses,
        IReadOnlyCollection<Card> outCards,
        IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(firstTwo);
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(guests);
        ArgumentNullException.ThrowIfNull(outCards);
        ArgumentNullException.ThrowIfNull(random);
        var best = new List<DealerTurn>();
        var most = long.MinValue;
        foreach (var turn in DealerTurns.All(firstTwo, open, outCards))
        {
            var kept = HouseNetOf(turn.Plan, hands, guests, dealerPairs, crosses);
            if (kept > most)
            {
                most = kept;
                best.Clear();
            }

            if (kept == most)
            {
                best.Add(turn);
            }
        }

        return DealerTurns.Realize(DealerTurns.Pick(best, random).Ranks, [.. outCards, .. firstTwo], random);
    }

    /// <summary>A round without guests.</summary>
    public static long HouseNetOf(DealerPlan plan, IReadOnlyList<HandBets> hands, IReadOnlyList<DealerPairBet> dealerPairs, IReadOnlyList<CrossBet> crosses) =>
        HouseNetOf(plan, hands, [], dealerPairs, crosses);

    /// <summary>
    /// What the house keeps on the round when the dealer's turn is <paramref name="plan"/>: every extra counted (<see cref="RoundSettlement.HouseNet"/>)
    /// — the real money only: a guest's hand weighs nothing of its own, a cross bet on it what it stakes.
    /// </summary>
    public static long HouseNetOf(
        DealerPlan plan, IReadOnlyList<HandBets> hands, IReadOnlyList<GuestHand> guests, IReadOnlyList<DealerPairBet> dealerPairs, IReadOnlyList<CrossBet> crosses)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(hands);
        ArgumentNullException.ThrowIfNull(guests);
        var fixedAt = hands
            .Select(h => h with { DealerCount = Hand.Of(h.Cards).IsNatural ? 2 : plan.CheckedAt[h.PlayerId] })
            .ToList();
        var guestsFixedAt = guests
            .Select(g => g with { DealerCount = Hand.Of(g.Cards).IsNatural ? 2 : plan.CheckedAt[g.PlayerId] })
            .ToList();
        return Settlement.Settle(plan.DealerCards, fixedAt, guestsFixedAt, dealerPairs, crosses).HouseNet;
    }
}
