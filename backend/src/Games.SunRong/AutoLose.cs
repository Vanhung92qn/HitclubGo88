namespace Games.SunRong;

/// <summary>
/// Admin "auto thua" for Sun Rồng, a game banked by the house: the turn that makes the house keep the most. What a bet gets
/// back depends only on the colour the wheel stops on, so the seven colours are enough: the colours maximizing
/// <see cref="RoundOutcome.HouseNet"/> over the round's bets are found, and ONE segment is drawn uniformly among every segment
/// of those colours — each colour as often as the wheel shows it, not each colour alike: with every colour tied (nobody bet,
/// or the bets cancel out) the forced turn is a plain turn, Trắng 18 times in 38 and not one in seven. So a forced turn looks
/// like any other (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). Pure.
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// The turn that keeps the house the most over <paramref name="bets"/> (draws: segment, style, gems). The caller forces it
    /// and settles against it, so what the player sees equals what is paid.
    /// </summary>
    public static Spin Worst(IReadOnlyList<PlacedBet> bets, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(source);

        long best = long.MinValue;
        var segments = new List<int>();
        foreach (var gem in Gems.All)
        {
            var net = RoundRules.Settle(bets, gem).HouseNet;
            if (net > best)
            {
                best = net;
                segments.Clear();
            }

            if (net == best)
            {
                segments.AddRange(Wheel.SegmentsOf(gem));
            }
        }

        // One draw over the union of the best colours' segments, colour by colour in code order.
        return Spin.At(segments[source.NextBelow(segments.Count)], source);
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
