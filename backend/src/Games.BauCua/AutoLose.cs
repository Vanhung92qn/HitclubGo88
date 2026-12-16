namespace Games.BauCua;

/// <summary>
/// Admin "auto thua" for Bầu Cua, a game banked by the house: the result that makes the house keep the most — the dice
/// maximizing <see cref="RoundOutcome.HouseNet"/> over every combination, given the round's bets. A gate nobody backed
/// (or backed lightly) wins, so whoever staked heavily loses; betting every gate just yields the house's least-loss
/// result. HouseNet depends only on how many dice show each animal, not their order, so the 56 unordered combinations are
/// enough. Ties — several results that keep the house exactly as much — are broken by a cryptographic source, so the
/// forced result looks natural rather than always the same animals. Pure (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
/// </summary>
public static class AutoLose
{
    /// <summary>
    /// The dice that keep the house the most over <paramref name="bets"/>, a tie broken by <paramref name="tieBreak"/>.
    /// The caller forces this result and settles against it (so what the player sees equals what is paid).
    /// </summary>
    public static Dice Worst(IReadOnlyList<PlacedBet> bets, IRandomSource tieBreak) => Worst(bets, [], tieBreak);

    /// <summary>
    /// <see cref="Worst(IReadOnlyList{PlacedBet}, IRandomSource)"/> once the round's bonus cells are known
    /// (docs/cong/go88/HOP-DONG-BAU-CUA-BONUS.md §8.3): the house's net is the settlement's under those cells, so a cell is avoided
    /// exactly when paying it would cost the house. A cell pays on a count of dice, so the order of the dice still changes nothing.
    /// </summary>
    public static Dice Worst(IReadOnlyList<PlacedBet> bets, IReadOnlyList<BonusCell> bonus, IRandomSource tieBreak)
    {
        ArgumentNullException.ThrowIfNull(bets);
        BonusCell.Valid(bonus, nameof(bonus));
        ArgumentNullException.ThrowIfNull(tieBreak);

        long best = long.MinValue;
        var winners = new List<Dice>();
        for (var a = 0; a < Gates.Count; a++)
        {
            // b >= a and c >= b: each multiset of three animals once — order does not change the house's net.
            for (var b = a; b < Gates.Count; b++)
            {
                for (var c = b; c < Gates.Count; c++)
                {
                    var dice = new Dice((Animal)a, (Animal)b, (Animal)c);
                    var net = RoundRules.Settle(bets, dice, bonus).HouseNet;
                    if (net > best)
                    {
                        best = net;
                        winners.Clear();
                        winners.Add(dice);
                    }
                    else if (net == best)
                    {
                        winners.Add(dice);
                    }
                }
            }
        }

        return winners[tieBreak.NextBelow(winners.Count)];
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
}
