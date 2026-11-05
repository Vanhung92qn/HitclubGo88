namespace Games.Slots;

/// <summary>
/// X2 (docs/THIET-KE-SLOT-LON.md Q11): the player picks one card of four, two of them winning (ASX2View.ts:225-230); a win keeps
/// 198/100 of the credit, rounded down, the client's tax of 0.02 (WIN 1,200 ⇒ X2 2,376, thantai_bangthuong_4.png); a loss loses it
/// all. A version has its ceiling of picks: the client counts none (Hai Tac prints 3, Than Tai nothing).
/// </summary>
public sealed class Gamble
{
    /// <summary>What a win keeps of the credit, per hundred: 2 − 0.02.</summary>
    public const int KeptPerHundred = 198;

    /// <param name="mostPicks">Picks a gamble may win before it is paid out on its own.</param>
    public Gamble(int mostPicks)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(mostPicks, 1);
        MostPicks = mostPicks;
    }

    public int MostPicks { get; }

    /// <summary>The credit a winning pick leaves: ⌊credit × 198 / 100⌋.</summary>
    public static long Next(long credit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(credit);
        return checked(credit * KeptPerHundred) / 100;
    }

    /// <summary>A credit worth gambling: one a win would grow (2 or more), and whose win stays within the JavaScript-safe range.</summary>
    public static bool CanGamble(long credit, long mostAmount) => credit >= 2 && credit <= mostAmount / 2;

    /// <summary>One pick: half the cards win.</summary>
    public static bool Wins(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.NextBelow(2) == 0;
    }
}
