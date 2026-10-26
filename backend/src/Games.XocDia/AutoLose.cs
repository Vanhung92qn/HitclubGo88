namespace Games.XocDia;

/// <summary>
/// Admin "auto thua" for Xóc Đĩa, a game banked by the house: the result that makes the house keep the most — the
/// white-coin count (0..4) maximizing <see cref="RoundOutcome.HouseNet"/> over the round's bets. Every gate wins or loses
/// on the white-coin count alone (<see cref="Gates.Wins"/>), so there are only five distinct results; the coins returned
/// are a canonical arrangement of that count (order never changes a gate). A gate nobody backed wins, so whoever staked
/// heavily loses; backing every gate just yields the house's least-loss count. Ties — counts that keep the house exactly
/// as much — are broken by a cryptographic source, so the forced result looks natural. Pure
/// (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// The coins that keep the house the most over <paramref name="bets"/>, a tie broken by <paramref name="tieBreak"/>.
    /// The caller forces this result and settles against it (so what the player sees equals what is paid).
    /// </summary>
    public static Coins Worst(IReadOnlyList<PlacedBet> bets, IRandomSource tieBreak)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(tieBreak);

        long best = long.MinValue;
        var winners = new List<int>(Gates.MaxWhiteCount + 1);
        for (var whiteCount = 0; whiteCount <= Gates.MaxWhiteCount; whiteCount++)
        {
            var net = RoundRules.Settle(bets, CoinsOf(whiteCount)).HouseNet;
            if (net > best)
            {
                best = net;
                winners.Clear();
                winners.Add(whiteCount);
            }
            else if (net == best)
            {
                winners.Add(whiteCount);
            }
        }

        return CoinsOf(winners[tieBreak.NextBelow(winners.Count)]);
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

    /// <summary>A canonical arrangement of <paramref name="whiteCount"/> white coins: that many white, the rest red. The gates read the count, not the order.</summary>
    private static Coins CoinsOf(int whiteCount) => new(
        whiteCount > 0 ? CoinFace.White : CoinFace.Red,
        whiteCount > 1 ? CoinFace.White : CoinFace.Red,
        whiteCount > 2 ? CoinFace.White : CoinFace.Red,
        whiteCount > 3 ? CoinFace.White : CoinFace.Red);
}
