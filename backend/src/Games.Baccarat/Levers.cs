namespace Games.Baccarat;

/// <summary>
/// A coup in a chosen set of <see cref="OutcomeClass"/>es, for the admin levers (docs/THIET-KE-BACCARAT.md §4.11): fresh
/// shoes are dealt by the tableau until one lands in the set — so the coup is as natural as any, merely conditioned on its
/// class, and always one the rules deal. The rarest class (a tie with both pairs) is 0.064 % of coups: about 1,560 deals
/// on average, and <see cref="MostDeals"/> fail with probability e^-64. Not found ⇒ no coup: the caller keeps the coup it
/// drew (a failing brake fails closed, CLAUDE.md rule 16) — never a coup made up by hand.
/// </summary>
public static class CoupSearch
{
    public const int MostDeals = 100_000;

    /// <param name="decks">How many decks the version's shoe holds: the search deals exactly the shoe the round would.</param>
    public static Coup? Find(IReadOnlyCollection<OutcomeClass> targets, IRandomSource random, int decks, int mostDeals = MostDeals)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(random);
        if (targets.Count == 0)
        {
            throw new ArgumentException("Search for at least one class.", nameof(targets));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mostDeals);
        for (var deal = 0; deal < mostDeals; deal++)
        {
            var coup = Shoe.Deal(random, decks);
            if (targets.Contains(OutcomeClass.Of(coup)))
            {
                return coup;
            }
        }

        return null;
    }
}

/// <summary>
/// Admin "auto thua" for Baccarat, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): the classes of coup
/// that make the house keep the most over the round's bets — <see cref="RoundOutcome.HouseNet"/> is a function of the class
/// alone, so the twelve classes are the whole result space. A gate nobody backed (or backed lightly) wins, so whoever staked
/// heavily loses; backing every gate just yields the house's least-loss classes. Several classes keeping exactly as much
/// (no bets at all: all twelve) are ALL returned, and <see cref="CoupSearch"/> draws among them by their natural odds — a
/// uniform pick would make a tie with both pairs one round in twelve. Pure.
/// </summary>
public static class AutoLose
{
    /// <param name="paytable">The version's rates: the house's keep is reckoned by the table the round will pay by.</param>
    public static IReadOnlyList<OutcomeClass> Worst(IReadOnlyList<PlacedBet> bets, Paytable paytable)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(paytable);
        var best = long.MinValue;
        var worst = new List<OutcomeClass>();
        foreach (var outcome in OutcomeClass.All)
        {
            var net = RoundRules.Settle(bets, outcome, paytable).HouseNet;
            if (net > best)
            {
                best = net;
                worst.Clear();
                worst.Add(outcome);
            }
            else if (net == best)
            {
                worst.Add(outcome);
            }
        }

        return worst;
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
