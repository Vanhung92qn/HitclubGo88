namespace Games.TaiXiu;

/// <summary>
/// Admin "auto thua" (standing, docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): which side a forced close lands on so that
/// players lose the most. Tài Xỉu is a balanced game (the house takes only the rake, which the dice do not change —
/// Games.TaiXiu/RoundRules.cs), so there is no "house wins more" result to pick; the lever instead makes the side holding
/// the LEAST staked money win, so whoever bet big — the heavier side — loses. It reads only the money on each side, never
/// who placed it, so a big bet makes its own side heavy and loses itself. Pure; the dice are rolled on the winning side
/// by a cryptographic source (<see cref="Dice.RollOn"/>).
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// The winning side under auto-lose: the side with the least total stake. A tie goes to <see cref="Side.Tai"/> (the
    /// outcome is symmetric either way — the rake and the redistribution are the same); a side nobody bet wins at zero.
    /// </summary>
    public static Side Winner(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        long tai = 0;
        long xiu = 0;
        foreach (var bet in bets)
        {
            if (bet.Side == Side.Tai)
            {
                tai = checked(tai + bet.Amount);
            }
            else
            {
                xiu = checked(xiu + bet.Amount);
            }
        }

        return tai <= xiu ? Side.Tai : Side.Xiu;
    }
}
