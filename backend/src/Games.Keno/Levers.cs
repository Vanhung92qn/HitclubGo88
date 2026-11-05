namespace Games.Keno;

/// <summary>
/// Admin "auto thua" for Keno, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). Forty balls give 847,660,528 sets of ten:
/// too many to score them all, so — as Lô Đề's lever (Games.LoDe/AutoLose.cs) — the lever draws <see cref="Candidates"/> draws as any draw
/// is drawn and lays the one the house keeps most on, scored by the rules themselves. A draw a jackpot ticket would hit in full is never
/// one of them while the jackpot does not pop (<see cref="Jackpots"/>). Pure: the draws come from the source handed in.
/// </summary>
public static class AutoLose
{
    /// <summary>How many draws the lever weighs (docs/THIET-KE-KENO.md §4.7).</summary>
    public const int Candidates = 2_000;

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): a gentle long-term lean.
    /// percent ≤ 0 never strikes (off), ≥ 100 always; otherwise the round is forced when roll &lt; percent. The caller draws the roll from a
    /// cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll) => percent > 0 && (percent >= 100 || roll < percent);

    /// <summary>
    /// Of <paramref name="candidates"/> draws from <paramref name="random"/>, the first with the most house net on the round's bets and
    /// tickets, none hitting a jackpot in full; null in the (unreachable) case that every one of them does.
    /// </summary>
    public static Draw? Worst(IReadOnlyList<PlacedBet> bets, IReadOnlyList<PlacedTicket> tickets, int candidates, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfLessThan(candidates, 1);
        Draw? worst = null;
        var most = long.MinValue;
        for (var i = 0; i < candidates; i++)
        {
            var draw = Draw.Random(random);
            if (Jackpots.HitsAny(draw, tickets))
            {
                continue;
            }

            var net = RoundRules.Settle(draw, bets, tickets).HouseNet;
            if (net > most)
            {
                worst = draw;
                most = net;
            }
        }

        return worst;
    }
}

/// <summary>
/// The jackpots' part in drawing a round. They do not pop on their own (docs/THIET-KE-HU.md: "Không bao giờ tự nổ"; the owner's choice for
/// Keno, 2026-11-05): a draw that would hit a six-number ticket six times or an eight-number one eight times is drawn again, which no
/// measurement can see (a six-number ticket is hit in full once in 18,278). Pure.
/// </summary>
public static class Jackpots
{
    /// <summary>How many draws <see cref="Avoiding"/> tries before it gives up (the round is then refunded: a brake that fails, closes).</summary>
    public const int Attempts = 10_000;

    /// <summary>The tickets the draw hits in full, with the jackpot each would win.</summary>
    public static IReadOnlyList<(PlacedTicket Ticket, JackpotTier Tier)> Hit(Draw draw, IReadOnlyList<PlacedTicket> tickets)
    {
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(tickets);
        var hit = new List<(PlacedTicket, JackpotTier)>();
        foreach (var ticket in tickets)
        {
            if (TicketPaytable.JackpotOf(ticket.Numbers.Count, TicketNumbers.Matched(ticket.Numbers, draw).Count) is { } tier)
            {
                hit.Add((ticket, tier));
            }
        }

        return hit;
    }

    public static bool HitsAny(Draw draw, IReadOnlyList<PlacedTicket> tickets) => Hit(draw, tickets).Count > 0;

    /// <summary>A fair draw that hits no jackpot ticket in full; null when <see cref="Attempts"/> draws all did.</summary>
    public static Draw? Avoiding(IReadOnlyList<PlacedTicket> tickets, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        ArgumentNullException.ThrowIfNull(random);
        for (var i = 0; i < Attempts; i++)
        {
            var draw = Draw.Random(random);
            if (!HitsAny(draw, tickets))
            {
                return draw;
            }
        }

        return null;
    }
}
