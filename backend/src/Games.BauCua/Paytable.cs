namespace Games.BauCua;

/// <summary>
/// What a gate returns on Bầu Cua's three dice — the classic "bầu cua tôm cá" odds: a bet on an animal comes back 2×/3×/4×
/// its stake (the stake included) when that animal shows on one/two/three dice, and loses when it shows on none. "1 ăn N"
/// means a winning stake comes back N times, the stake included; this is the same shape as Sicbo's "Cược 1 mặt"
/// (Games.Sicbo SingleFace, already live).
/// <para>
/// No rake: the house's share of a round is <c>Σ stake − Σ returned</c> (CLAUDE.md rule 8). The house edge is entirely in
/// the odds — each gate returns 199 per 216 rolls ⇒ return-to-player 199/216 = 92.13%, house ≈ 7.87%. The client holds no
/// rate of its own in the standard bundles; the server decides (docs/HOP-DONG-BAU-CUA.md §5).
/// </para>
/// <para>
/// The owner confirmed these multiples on 2026-10-15 (recon question Q2): the classic odds, no rake, the house edge in the
/// odds. They are the one place the paytable lives — if the odds ever change, only this switch does.
/// </para>
/// </summary>
public static class Paytable
{
    /// <summary>The most a bet can get back per coin: its animal on all three dice.</summary>
    public const int HighestReturn = 4;

    /// <summary>How many times its stake a bet on <paramref name="gate"/> gets back on <paramref name="dice"/>; 0 when it loses.</summary>
    public static int ReturnMultiple(Animal gate, Dice dice) => dice.CountOf(gate) switch
    {
        0 => 0,
        1 => 2,
        2 => 3,
        _ => HighestReturn,
    };

    /// <summary>
    /// <see cref="ReturnMultiple(Animal, Dice)"/> under a round's bonus cells (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.1): a cell on
    /// <paramref name="gate"/> naming exactly as many dice as show its animal pays 1 + its profit INSTEAD of the multiple above; every
    /// other case pays the multiple above. No cells: exactly the classic odds.
    /// </summary>
    public static int ReturnMultiple(Animal gate, Dice dice, IReadOnlyList<BonusCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var shown = dice.CountOf(gate);
        foreach (var cell in cells)
        {
            if (cell.Gate == gate && cell.Dice == shown)
            {
                return cell.ReturnMultiple;
            }
        }

        return ReturnMultiple(gate, dice);
    }
}
