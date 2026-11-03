namespace Games.TrenDuoi;

/// <summary>
/// Admin "auto thua" for Trên Dưới (docs/THIET-KE-TREN-DUOI.md §9): at a guess, a card that loses it. Pure. The stored next
/// card never changes: the caller shows this one in its place and marks the step as steered.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// Whether this guess is forced to lose, given the standing percentage and a uniform roll in [0, 100): percent ≤ 0 never
    /// strikes, ≥ 100 always (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). The caller draws the roll from a cryptographic source.
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>
    /// A card that loses <paramref name="direction"/> from <paramref name="current"/>, every such card equally likely; null
    /// when none does: down on an ace and up on a two cannot lose, ties not being losses.
    /// </summary>
    public static Card? LosingCard(Card current, Direction direction, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var values = direction == Direction.Up ? current.Value - Card.LowestValue : Card.AceValue - current.Value;
        if (values == 0)
        {
            return null;
        }

        var drawn = source.NextBelow(values * 4);
        var value = direction == Direction.Up ? Card.LowestValue + (drawn / 4) : current.Value + 1 + (drawn / 4);
        return Card.OfValue(value, drawn % 4);
    }
}
