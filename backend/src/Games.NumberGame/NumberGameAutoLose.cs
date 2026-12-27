namespace Games.NumberGame;

/// <summary>
/// The admin's "auto thua" for Number Game 609, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2;
/// docs/TINH-NANG-CHO-PHEP.md; the lever lives in the admin's AutoLose page, not on the rate page — the lead's, 2026-12-27).
/// <para>
/// A segment draws one ball out of a pool of at most seventy-five, so the lever does not have to sample as Keno's does: it weighs
/// <b>every</b> ball still in the pool and takes one that leaves the house most, scored by the rules themselves. At segment 3 that weighs
/// the Warrior bets of segment 1 too, since the third ball settles them (<see cref="NumberGamePlacedBet.SettlesAt"/>).
/// </para>
/// Pure: the one random choice it makes — which of the equally good balls to take — comes from the source handed in. Breaking the tie at
/// random matters: a round with no bets on it ties on every ball, and always taking the lowest would have the table draw a 1 all evening.
/// </summary>
public static class NumberGameAutoLose
{
    /// <summary>
    /// Whether this segment is forced to lose, given the standing percentage and a uniform roll in [0, 100): a percentage of 0 or less
    /// never strikes (the lever is off), 100 or more always; otherwise when the roll falls under it. The caller draws the roll from a
    /// cryptographic source (CLAUDE.md §3.2 rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>
    /// The ball to draw at the close of <paramref name="segment"/> for the house to keep most of what is on the round: of the balls
    /// <paramref name="pool"/> has left, one of those with the greatest house net over the bets that settle at this segment, chosen at
    /// random among equals.
    /// </summary>
    public static int Worst(NumberGamePool pool, int segment, IReadOnlyList<NumberGamePlacedBet> bets, INumberGameRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(random);
        if (pool.Drawn.Count != segment - 1)
        {
            throw new ArgumentException($"Segment {segment} is drawn on {segment - 1} balls, not {pool.Drawn.Count}.", nameof(pool));
        }

        var best = new List<int>();
        var most = long.MinValue;
        foreach (var ball in pool.RemainingBalls)
        {
            var net = NumberGameRules.SettleSegment(pool.Draw(ball), segment, bets).HouseNet;
            if (net > most)
            {
                most = net;
                best.Clear();
            }

            if (net == most)
            {
                best.Add(ball);
            }
        }

        return best[random.NextBelow(best.Count)];
    }
}
