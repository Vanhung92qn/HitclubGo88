namespace Games.RongHo.Ktek;

/// <summary>
/// The Ktek bundle's shoe: ONE deck of 52, reshuffled at the start of every round — the rules image says so in its first line
/// ("Trò chơi sử dụng một bộ bài 52 lá, bài sẽ được xào lại ở đầu mỗi ván"). 🔴 Not the Dual version's eight decks
/// (<see cref="Games.RongHo.Shoe"/>): with one deck the two cards are always different, so a tie needs two cards of the same
/// rank and different suits — 3/51 of the deals, not 31/415.
/// <para>A deal is an ordered pair of two DIFFERENT cards of the 52: the Dragon's, then the Tiger's, each pair equally likely.</para>
/// </summary>
public static class RongHoKtekShoe
{
    public const int Decks = 1;

    /// <summary>The cards in the shoe: 52.</summary>
    public const int Size = Card.Kinds;

    /// <summary>Every ordered pair of two different cards: 52 × 51 = 2,652 deals.</summary>
    public const int Deals = Size * (Size - 1);

    /// <summary>One deal from <paramref name="source"/>: two different cards, the Dragon's first.</summary>
    public static Coup Deal(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return DealAt(source.NextBelow(Deals));
    }

    /// <summary>
    /// The deal at <paramref name="index"/> among the <see cref="Deals"/>, Dragon-major: index / 51 is the Dragon's card, and
    /// the remainder walks the other 51 in card order. Every index is a different deal, so a draw over the indices is a draw
    /// over the deals.
    /// </summary>
    public static Coup DealAt(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Deals);
        var dragon = index / (Size - 1);
        var tiger = index % (Size - 1);
        if (tiger >= dragon)
        {
            // Skip the Dragon's own card: the Tiger draws from the other 51.
            tiger++;
        }

        return new Coup(Card.OfKind(dragon), Card.OfKind(tiger));
    }

    /// <summary>One deal drawn uniformly among <paramref name="indices"/> (a subset of the deals), from <paramref name="source"/>.</summary>
    public static Coup DealAmong(IReadOnlyList<int> indices, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(indices);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfZero(indices.Count);
        return DealAt(indices[source.NextBelow(indices.Count)]);
    }
}
