namespace Games.RongHo;

/// <summary>
/// Admin "auto thua" for Rồng Hổ, a game banked by the house: the coup that makes the house keep the most. What a bet gets
/// back depends only on the coup's <see cref="CoupKind"/> (who won, and the colour of the winner's card), so the five kinds
/// are enough: the kind maximizing <see cref="RoundOutcome.HouseNet"/> over the round's bets is chosen — ties between kinds
/// broken by a cryptographic source — and a deal of that kind is drawn from the shoe (<see cref="Shoe.DealOf"/>), every
/// deal of the kind equally likely, so the forced cards look like any other deal. Pure (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// The coup that keeps the house the most over <paramref name="bets"/>. The caller forces it and settles against it
    /// (so what the player sees equals what is paid).
    /// </summary>
    public static Coup Worst(IReadOnlyList<PlacedBet> bets, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(source);

        long best = long.MinValue;
        var kinds = new List<CoupKind>();
        foreach (var kind in Enum.GetValues<CoupKind>())
        {
            var net = RoundRules.Settle(bets, Shoe.DealOf(kind, Representative.Instance)).HouseNet;
            if (net > best)
            {
                best = net;
                kinds.Clear();
                kinds.Add(kind);
            }
            else if (net == best)
            {
                kinds.Add(kind);
            }
        }

        return Shoe.DealOf(kinds[source.NextBelow(kinds.Count)], source);
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): a gentle
    /// long-term lean (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). percent ≤ 0 never strikes (off), ≥ 100 always; otherwise
    /// the round is forced when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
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

    /// <summary>Picks the first deal of a kind: any deal of a kind settles every bet the same, so one stands for all.</summary>
    private sealed class Representative : IRandomSource
    {
        public static readonly Representative Instance = new();

        public int NextBelow(int exclusiveMax) => 0;
    }
}
