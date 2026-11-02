namespace Games.XiTo;

/// <summary>
/// <see cref="Hand.Key"/> of any five cards of the deck, read from a table: a bot's reckoning judges thousands of hands a
/// decision. Built once, on first asking, from the rules' own judgement of each of the 201,376 hands; a lookup after that.
/// </summary>
internal static class HandKeys
{
    private const int Hands = 201_376;

    // Choose(n, k): how many ways, for n up to the deck and k up to a hand.
    private static readonly int[,] Choose = BuildChoose();

    private static readonly Lazy<long[]> Keys = new(Build);

    /// <summary>A card's place in the deck, 0 to 31, from its code: the aces, then 7 to K.</summary>
    public static int Place(Card card) => card.Code < Card.SuitCount ? card.Code : card.Code - ((Card.SevenFace - 2) * Card.SuitCount);

    /// <summary>The key of five different places. The span is left in ascending order.</summary>
    public static long KeyOf(Span<int> places)
    {
        for (var i = 1; i < Hand.Size; i++)
        {
            var place = places[i];
            var at = i;
            for (; at > 0 && places[at - 1] > place; at--)
            {
                places[at] = places[at - 1];
            }

            places[at] = place;
        }

        return Keys.Value[Index(places)];
    }

    // The hand's number among all of them, by its places in ascending order.
    private static int Index(ReadOnlySpan<int> places)
    {
        var index = 0;
        for (var i = 0; i < Hand.Size; i++)
        {
            index += Choose[places[i], i + 1];
        }

        return index;
    }

    private static long[] Build()
    {
        var keys = new long[Hands];
        var deck = Card.Deck.OrderBy(Place).ToArray();
        Span<int> places = stackalloc int[Hand.Size];
        for (var a = 0; a < Card.DeckSize; a++)
        {
            for (var b = a + 1; b < Card.DeckSize; b++)
            {
                for (var c = b + 1; c < Card.DeckSize; c++)
                {
                    for (var d = c + 1; d < Card.DeckSize; d++)
                    {
                        for (var e = d + 1; e < Card.DeckSize; e++)
                        {
                            (places[0], places[1], places[2], places[3], places[4]) = (a, b, c, d, e);
                            keys[Index(places)] = new Hand([deck[a], deck[b], deck[c], deck[d], deck[e]]).Key;
                        }
                    }
                }
            }
        }

        return keys;
    }

    private static int[,] BuildChoose()
    {
        var choose = new int[Card.DeckSize + 1, Hand.Size + 1];
        for (var n = 0; n <= Card.DeckSize; n++)
        {
            choose[n, 0] = 1;
            for (var k = 1; k <= Math.Min(n, Hand.Size); k++)
            {
                choose[n, k] = choose[n - 1, k - 1] + choose[n - 1, k];
            }
        }

        return choose;
    }
}
