namespace Games.Roulette;

/// <summary>
/// Admin "auto thua" for Roulette, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): the numbers that make the
/// house keep the most over the round's bets, scored by the rules themselves on all 37. Several numbers keeping exactly as much
/// (no bets at all: all of them) are ALL returned, and the caller spins among them. Pure.
/// </summary>
public static class AutoLose
{
    /// <param name="bets">The live bets at the close, in placement order.</param>
    public static IReadOnlyList<int> Worst(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var best = long.MinValue;
        var worst = new List<int>();
        for (var number = 0; number < Wheel.Pockets; number++)
        {
            var net = RoundRules.Settle(bets, number).HouseNet;
            if (net > best)
            {
                best = net;
                worst.Clear();
                worst.Add(number);
            }
            else if (net == best)
            {
                worst.Add(number);
            }
        }

        return worst;
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): a gentle long-term
    /// lean (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). percent ≤ 0 never strikes (off), ≥ 100 always; otherwise the round is forced
    /// when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll)
    {
        if (percent <= 0)
        {
            return false;
        }

        return percent >= 100 || roll < percent;
    }
}
