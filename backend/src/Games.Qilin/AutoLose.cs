namespace Games.Qilin;

/// <summary>
/// Admin "auto thua" for Kỳ Lân, a game banked by the house: the throw that makes the house keep the most. Every one of the 216
/// throws is settled against the round's bets from the round's start; ONE throw is drawn uniformly among those keeping the most
/// <see cref="RoundOutcome.HouseNet"/> — with every throw tied (nobody bet) the forced throw is a fair one
/// (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). Pure.
/// </summary>
public static class AutoLose
{
    /// <summary>The throw that keeps the house the most over <paramref name="bets"/> from <paramref name="start"/>.</summary>
    public static Dice Worst(IReadOnlyList<PlacedBet> bets, int start, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(source);

        long best = long.MinValue;
        var throws = new List<Dice>();
        foreach (var dice in Dice.All)
        {
            var net = RoundRules.Settle(bets, new Walk(start, dice)).HouseNet;
            if (net > best)
            {
                best = net;
                throws.Clear();
            }

            if (net == best)
            {
                throws.Add(dice);
            }
        }

        return throws[source.NextBelow(throws.Count)];
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): a gentle long-term
    /// lean (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). percent ≤ 0 never strikes (off), ≥ 100 always; otherwise the round is
    /// forced when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll)
    {
        if (percent <= 0)
        {
            return false;
        }

        if (percent >= 100)
        {
            return true;
        }

        return roll < percent;
    }
}
