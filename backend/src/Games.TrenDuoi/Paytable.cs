namespace Games.TrenDuoi;

/// <summary>A guess: the wire's <c>udr</c> (TrenDuoiGameView.ts:186, 190; TrenDuoiMessageHandler.ts:107).</summary>
public enum Direction : short
{
    /// <summary>"Dưới": the next card is lower.</summary>
    Down = -1,

    /// <summary>"Trên": the next card is higher.</summary>
    Up = 1,
}

/// <summary>
/// What a right guess pays. The factor for <c>n</c> winning values is <c>9795 × 12 / n</c> in ten-thousandths, floored: 9♠
/// has 5 values above and 7 below, and the client's rules image shows 1,000 paying 2,350 up and 1,679 down, which this gives,
/// as only a constant in [0.97942, 0.97958) does (docs/THIET-KE-TREN-DUOI.md §2.4; approved 2026-11-01). The factor below 1
/// at <c>n = 12</c> is meant: a guess that cannot lose (down on an ace, up on a two) has nothing to be paid for.
/// </summary>
public static class Paytable
{
    /// <summary>Ten-thousandths: <c>paid = floor(credit × factor / 10000)</c>.</summary>
    public const int FactorScale = 10_000;

    /// <summary>The house's constant, in ten-thousandths.</summary>
    public const int Constant = 9_795;

    /// <summary>The values of a deck a guess can land on, leaving out its own card's: 13 − 1.</summary>
    public const int OtherValues = 12;

    /// <summary>How many values win <paramref name="direction"/> from <paramref name="card"/>: 0 when it cannot be guessed.</summary>
    public static int WinningValues(Card card, Direction direction) => direction switch
    {
        Direction.Up => Card.AceValue - card.Value,
        Direction.Down => card.Value - Card.LowestValue,
        _ => throw new ArgumentOutOfRangeException(nameof(direction), direction, "Unknown direction."),
    };

    /// <summary>Whether the client lets this guess be made: not up on an ace, not down on a two (TrenDuoiGameView.ts:326).</summary>
    public static bool CanGuess(Card card, Direction direction) => WinningValues(card, direction) > 0;

    /// <summary>The factor of a guess, in ten-thousandths; 0 when it cannot be made.</summary>
    public static int Factor(Card card, Direction direction)
    {
        var values = WinningValues(card, direction);
        return values == 0 ? 0 : Constant * OtherValues / values;
    }

    /// <summary>
    /// The credit a right guess leaves: <c>up</c> and <c>down</c> on the wire; 0 when the guess cannot be made. Whole coins:
    /// floored, and the difference never leaves the ledger, for the session's escrow always holds exactly the credit
    /// (CLAUDE.md rule 8, docs/THIET-KE-TREN-DUOI.md §5).
    /// </summary>
    public static long Paid(long credit, Card card, Direction direction)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(credit);
        return (long)((Int128)credit * Factor(card, direction) / FactorScale);
    }
}
