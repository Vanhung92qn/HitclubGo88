namespace Games.TrenDuoi;

/// <summary>
/// A bot's session opened for the admin's order that it pop the jackpot (docs/THIET-KE-TREN-DUOI.md §16): its guesses are shown
/// an ace until the third. Only a guess an ace does not lose is steered — up from any card below the ace, down from an ace (a tie,
/// which collects it all the same, <see cref="SessionRules.Guess"/>) — so the session never loses on the order's account.
/// </summary>
public static class BotPop
{
    /// <summary>The guess that collects an ace from <paramref name="current"/>: what the bot of such a session plays.</summary>
    public static Direction Collecting(Card current) => current.IsAce ? Direction.Down : Direction.Up;

    /// <summary>Whether an ace shown for this guess is collected: the guess is <see cref="Collecting"/>'s.</summary>
    public static bool Collects(Card current, Direction direction) => direction == Collecting(current);

    /// <summary>An ace of a suit drawn from <paramref name="source"/>: the codes 0..3 (Card).</summary>
    public static Card Ace(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Card(source.NextBelow(4));
    }
}
