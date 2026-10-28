namespace Games.RongHo;

/// <summary>
/// Admin "auto thua" for Rồng Hổ, a game banked by the house: the coup that makes the house keep the most. What a bet gets
/// back depends only on the coup's <see cref="CoupKind"/> (who won, and the colour of the winner's card), so the five kinds
/// are enough: the kinds maximizing <see cref="RoundOutcome.HouseNet"/> over the round's bets are found, and ONE deal is drawn
/// uniformly among every deal of those kinds — each kind as often as the shoe deals it, not each kind alike: with every
/// kind tied (nobody bet, or the bets cancel out) the forced deal is a plain deal of the shoe, a tie 7.47 % of the time and
/// not 20 % (the review of 2026-10-28). So the forced cards look like any other deal. Pure
/// (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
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

        // One draw over the union of the best kinds' deals: kind by kind in enum order, each its DealsOf wide.
        var left = source.NextBelow(kinds.Sum(Shoe.DealsOf));
        foreach (var kind in kinds)
        {
            if (left < Shoe.DealsOf(kind))
            {
                return Shoe.DealAt(kind, left);
            }

            left -= Shoe.DealsOf(kind);
        }

        throw new InvalidOperationException("The draw over the best kinds' deals fell outside them.");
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
