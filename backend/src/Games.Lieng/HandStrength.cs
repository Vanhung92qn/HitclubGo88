namespace Games.Lieng;

/// <summary>
/// How strong three cards are among all of them (docs/THIET-KE-BOT-GAME-BAI.md §5.4): the share of the deck's 22,100 hands
/// they beat by the rules' own order (<see cref="Hand.Strength"/>), a hand of the same worth counted half — near the chance
/// they beat one hand dealt at random. Built once, on first asking; a lookup after that.
/// </summary>
public static class HandStrength
{
    private const int Codes = Card.DeckSize;

    private static readonly Lazy<float[]> Table = new(Build);

    /// <summary>The share of all hands <paramref name="hand"/> beats: 0 for the weakest hand, near 1 for the strongest.</summary>
    public static double Of(Hand hand)
    {
        ArgumentNullException.ThrowIfNull(hand);
        return Table.Value[Key(hand.Cards[0].Code, hand.Cards[1].Code, hand.Cards[2].Code)];
    }

    // The three codes in order, as one number: every hand of the same cards has the same key, whatever order they were dealt in.
    private static int Key(int a, int b, int c)
    {
        if (a > b)
        {
            (a, b) = (b, a);
        }

        if (b > c)
        {
            (b, c) = (c, b);
        }

        if (a > b)
        {
            (a, b) = (b, a);
        }

        return (((a * Codes) + b) * Codes) + c;
    }

    private static float[] Build()
    {
        var hands = new List<Hand>(22_100);
        for (var a = 0; a < Codes; a++)
        {
            for (var b = a + 1; b < Codes; b++)
            {
                for (var c = b + 1; c < Codes; c++)
                {
                    hands.Add(Hand.Of(new Card(a), new Card(b), new Card(c)));
                }
            }
        }

        hands.Sort(Hand.Strength);
        var table = new float[Codes * Codes * Codes];
        for (var from = 0; from < hands.Count;)
        {
            // A run of hands of the same worth: each beats every hand before the run, and half of the run.
            var to = from + 1;
            while (to < hands.Count && Hand.Compare(hands[from], hands[to]) == 0)
            {
                to++;
            }

            var share = (float)((from + ((to - from - 1) / 2.0)) / (hands.Count - 1));
            for (var at = from; at < to; at++)
            {
                var cards = hands[at].Cards;
                table[Key(cards[0].Code, cards[1].Code, cards[2].Code)] = share;
            }

            from = to;
        }

        return table;
    }
}
