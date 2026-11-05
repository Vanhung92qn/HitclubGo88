namespace Games.Keno;

/// <summary>
/// The balls of a round that pops a jackpot (docs/THIET-KE-KENO.md §4.15): <see cref="Target"/> is the ticket the operator's ask is laid on — every
/// one of its numbers among the ten <see cref="Balls"/> —, the rest of the ten drawn fairly. Every ticket of the <see cref="Tier"/> the ten hold in full
/// shares the pool, the target's and any other's alike.
/// </summary>
public sealed record JackpotPopPlan(JackpotTier Tier, IReadOnlyList<int> Target, Draw Balls);

/// <summary>
/// How a round pops a jackpot: never by itself (<see cref="Jackpots"/>), only on an operator's ask, which the round's close lays (model A version 2,
/// docs/THIET-KE-HU.md; the owner's choice for Keno, 2026-11-06). Pure: the draws come from the source handed in.
/// </summary>
public static class JackpotPops
{
    /// <summary>The most draws one target is given before the next is tried; <see cref="Jackpots.Attempts"/> over all of them.</summary>
    public const int AttemptsATarget = 1_000;

    /// <summary>
    /// The balls of a round that pops <paramref name="tier"/>. Its target: one of <paramref name="players"/>' tickets of the tier — drawn among their
    /// sets of numbers —, or, when no player holds one that can be laid, one of <paramref name="crowd"/>'s (the virtual table's names', shown and never
    /// settled). Its numbers and the rest of the ten drawn fairly from the other balls, falling in an order drawn too. A draw that would hold in full a
    /// PLAYER's ticket of the other tier is drawn again — its jackpot does not pop, and such a ticket is paid nothing (<see cref="TicketPaytable"/>);
    /// a target every draw of which would (a player's ticket of the other tier inside its numbers) is passed over. Null when no ticket of the tier is
    /// there, or none can be laid within <see cref="Jackpots.Attempts"/> draws: the ask does not pop.
    /// </summary>
    public static JackpotPopPlan? Plan(JackpotTier tier, IReadOnlyList<PlacedTicket> players, IReadOnlyList<PlacedTicket> crowd, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(crowd);
        ArgumentNullException.ThrowIfNull(random);
        var size = (int)tier;
        if (tier is not (JackpotTier.Six or JackpotTier.Eight))
        {
            throw new ArgumentOutOfRangeException(nameof(tier), tier, "A jackpot is of six or of eight numbers.");
        }

        // The players' tickets a draw must not hold in full: those of the other tier.
        List<IReadOnlyList<int>> guarded = [.. players.Where(ticket => ticket.Numbers.Count != size && IsJackpotSize(ticket.Numbers.Count)).Select(ticket => ticket.Numbers)];
        var attempts = 0;
        foreach (var owners in new[] { players, crowd })
        {
            var targets = Targets(owners, size, random);
            foreach (var target in targets)
            {
                if (guarded.Any(ticket => ticket.All(target.Contains)))
                {
                    continue;
                }

                for (var tries = 0; tries < AttemptsATarget; tries++)
                {
                    if (++attempts > Jackpots.Attempts)
                    {
                        return null;
                    }

                    var balls = Around(target, random);
                    if (!guarded.Any(ticket => ticket.All(balls.Contains)))
                    {
                        return new JackpotPopPlan(tier, target, balls);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>The tickets of <paramref name="tier"/> that <paramref name="balls"/> hold in full: those that share a pop of it.</summary>
    public static IReadOnlyList<PlacedTicket> Winners(JackpotTier tier, Draw balls, IReadOnlyList<PlacedTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(balls);
        ArgumentNullException.ThrowIfNull(tickets);
        return [.. Jackpots.Hit(balls, tickets).Where(hit => hit.Tier == tier).Select(hit => hit.Ticket)];
    }

    private static bool IsJackpotSize(int numbers) => numbers is (int)JackpotTier.Six or (int)JackpotTier.Eight;

    // The different sets of numbers of the tickets of `size`, each rising, in an order drawn from `random`.
    private static List<int[]> Targets(IReadOnlyList<PlacedTicket> tickets, int size, IRandomSource random)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var targets = new List<int[]>();
        foreach (var ticket in tickets)
        {
            if (ticket.Numbers.Count != size)
            {
                continue;
            }

            int[] numbers = [.. ticket.Numbers.Order()];
            if (seen.Add(string.Join(',', numbers)))
            {
                targets.Add(numbers);
            }
        }

        for (var i = targets.Count - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (targets[i], targets[j]) = (targets[j], targets[i]);
        }

        return targets;
    }

    // The target's numbers and the rest of the ten drawn fairly from the other balls (the first steps of a Fisher–Yates shuffle of them), falling in
    // an order drawn too.
    private static Draw Around(int[] target, IRandomSource random)
    {
        var rest = Enumerable.Range(1, Balls.Count).Where(ball => Array.IndexOf(target, ball) < 0).ToArray();
        var need = Balls.Drawn - target.Length;
        for (var i = 0; i < need; i++)
        {
            var j = i + random.NextBelow(rest.Length - i);
            (rest[i], rest[j]) = (rest[j], rest[i]);
        }

        return Draw.Shuffled([.. target, .. rest[..need]], random);
    }
}
