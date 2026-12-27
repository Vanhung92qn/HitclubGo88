namespace Games.LongTu;

/// <summary>
/// What a lever may still do when a round closes (contract §8.3) 🔴. Long Tu is unlike every game before it: by the close, three cards of
/// each side are already face up on the player's screen AND were bet on at the quotes those cards set. So a lever may swap the LAST card of
/// each side and nothing else — swap a card that was shown and the scores in the result frame would contradict the table and the roadmap.
/// <para>
/// That makes a lever conditional: with six cards up, the gap between the sides is fixed to within one card each way, so an outcome the
/// admin asks for may be out of reach ("blue wins" while blue is 20 points behind). Then nothing is applied, and the admin's standing order
/// waits for the next round (contract §8.3 step 1). Pure: the pair is drawn from the source handed in.
/// </para>
/// </summary>
public static class Lever
{
    /// <summary>
    /// The cards neither side has turned over, in order: the deck less what is shown. Forty-six of them at the close — the two cards drawn
    /// for the fourth place are among them, so leaving the round alone is one of the choices.
    /// </summary>
    public static int[] CardsLeft(IReadOnlyList<int> blueShown, IReadOnlyList<int> redShown)
    {
        ArgumentNullException.ThrowIfNull(blueShown);
        ArgumentNullException.ThrowIfNull(redShown);
        var shown = new HashSet<int>(blueShown.Count + redShown.Count);
        foreach (var card in blueShown.Concat(redShown))
        {
            if (!Deck.IsCard(card))
            {
                throw new ArgumentOutOfRangeException(nameof(blueShown), card, "Not a card of the deck.");
            }

            if (!shown.Add(card))
            {
                throw new ArgumentException($"Card {card} is shown twice: one deck, dealt once.", nameof(blueShown));
            }
        }

        return [.. Deck.All().Where(card => !shown.Contains(card))];
    }

    /// <summary>
    /// Which outcomes the round can be made to end in, once <paramref name="blueShown"/> and <paramref name="redShown"/> are up: every pair
    /// of different cards from <see cref="CardsLeft"/>, one to each side. Blue first, then red, then a draw — the order of
    /// <see cref="RoundOutcome"/>, so the list reads the same whatever order the pairs were walked in.
    /// </summary>
    public static IReadOnlyList<RoundOutcome> Reachable(IReadOnlyList<int> blueShown, IReadOnlyList<int> redShown)
    {
        var (blueScore, redScore, left) = Standing(blueShown, redShown);
        var reached = new HashSet<RoundOutcome>();
        foreach (var blue in left)
        {
            foreach (var red in left)
            {
                if (blue != red)
                {
                    reached.Add(Deal.OutcomeOf(blueScore + Deck.ScoreOf(blue), redScore + Deck.ScoreOf(red)));
                }
            }
        }

        if (reached.Count == 0)
        {
            throw new ArgumentException("A round always ends some way: two cards are left to deal.", nameof(blueShown));
        }

        return [.. new[] { RoundOutcome.Blue, RoundOutcome.Red, RoundOutcome.Draw }.Where(reached.Contains)];
    }

    /// <summary>
    /// A last card for each side that ends the round in <paramref name="wanted"/>, drawn evenly from every pair that does — or null when no
    /// pair does, which is the lever's "cannot be applied" (contract §8.3).
    /// </summary>
    public static (int Blue, int Red)? LastCardsFor(
        RoundOutcome wanted, IReadOnlyList<int> blueShown, IReadOnlyList<int> redShown, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!Enum.IsDefined(wanted))
        {
            throw new ArgumentOutOfRangeException(nameof(wanted), wanted, "Not an outcome.");
        }

        var (blueScore, redScore, left) = Standing(blueShown, redShown);
        var pairs = new List<(int Blue, int Red)>();
        foreach (var blue in left)
        {
            foreach (var red in left)
            {
                if (blue != red && Deal.OutcomeOf(blueScore + Deck.ScoreOf(blue), redScore + Deck.ScoreOf(red)) == wanted)
                {
                    pairs.Add((blue, red));
                }
            }
        }

        return pairs.Count == 0 ? null : pairs[random.NextBelow(pairs.Count)];
    }

    /// <summary>
    /// <paramref name="drawn"/> with its last two cards swapped for a pair that ends the round in <paramref name="wanted"/> — or null when
    /// none does, so the caller leaves the round as it was dealt. The quotes do not move: they were counted on the shown cards only
    /// (contract §2).
    /// </summary>
    public static Deal? LayFor(RoundOutcome wanted, Deal drawn, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        var (blueShown, redShown) = drawn.Shown(RoundRules.Turns - 1);
        var pair = LastCardsFor(wanted, blueShown, redShown, random);
        return pair is null ? null : drawn.WithLastCards(pair.Value.Blue, pair.Value.Red);
    }

    /// <summary>Which outcomes <paramref name="drawn"/> can still be laid to, from the cards it has already turned over.</summary>
    public static IReadOnlyList<RoundOutcome> Reachable(Deal drawn)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        var (blueShown, redShown) = drawn.Shown(RoundRules.Turns - 1);
        return Reachable(blueShown, redShown);
    }

    /// <summary>The two scores on the table and the cards left, with both sides shown as many cards as each other.</summary>
    private static (int BlueScore, int RedScore, int[] Left) Standing(IReadOnlyList<int> blueShown, IReadOnlyList<int> redShown)
    {
        ArgumentNullException.ThrowIfNull(blueShown);
        ArgumentNullException.ThrowIfNull(redShown);
        if (blueShown.Count != RoundRules.Turns || redShown.Count != RoundRules.Turns)
        {
            throw new ArgumentException(
                $"A lever runs at the close, with {RoundRules.Turns} cards up on each side.", nameof(blueShown));
        }

        return (Deck.ScoreOf(blueShown), Deck.ScoreOf(redShown), CardsLeft(blueShown, redShown));
    }
}
