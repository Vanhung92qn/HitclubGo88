namespace Games.Roulette;

/// <summary>
/// Admin "auto thua" for Roulette, a game banked by the house (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2): the numbers that make the
/// house keep the most over the round's bets, scored by the rules themselves on all 37. Several numbers keeping exactly as much
/// (no bets at all: all of them) are ALL returned, and the caller spins among them. Pure.
/// </summary>
public static class AutoLose
{
    /// <param name="bets">The live bets at the close, in placement order.</param>
    public static IReadOnlyList<int> Worst(IReadOnlyList<PlacedBet> bets)
    {
        ArgumentNullException.ThrowIfNull(bets);
        var best = long.MinValue;
        var worst = new List<int>();
        for (var number = 0; number < Wheel.Pockets; number++)
        {
            var net = RoundRules.Settle(bets, number).HouseNet;
            if (net > best)
            {
                best = net;
                worst.Clear();
                worst.Add(number);
            }
            else if (net == best)
            {
                worst.Add(number);
            }
        }

        return worst;
    }

    /// <summary>
    /// Whether this round is forced to lose, given the standing percentage and a uniform roll in [0, 100): a gentle long-term
    /// lean (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2). percent ≤ 0 never strikes (off), ≥ 100 always; otherwise the round is forced
    /// when roll &lt; percent. The caller draws the roll from a cryptographic source (CLAUDE.md rule 15).
    /// </summary>
    public static bool Strikes(int percent, int roll)
    {
        if (percent <= 0)
        {
            return false;
        }

        return percent >= 100 || roll < percent;
    }
}

/// <summary>
/// The Wealth God: the gold it scatters on single numbers before the ball lands (the client's <c>nw</c>; the rules page: "Mỗi ván sẽ có tỷ lệ ngẫu nhiên xuất hiện Thần tài"). On a round whose jackpot pops, on the
/// popped number; else, in <see cref="ChancePercent"/> of the rounds, for show: on numbers the ball does not land on, so nothing pops. Approved Q4, 2026-11-01. Pure.
/// </summary>
public static class WealthGod
{
    /// <summary>The rounds it comes to for show (per cent).</summary>
    public const int ChancePercent = 10;

    /// <summary>The most numbers it scatters gold on for show.</summary>
    public const int MostNumbers = 3;

    /// <summary>What the client needs more of a round it comes to: the show runs 29 s, or 32 s with a win, against the 28 s of a round without (FinishState3959.ts; docs/HOP-DONG-ROULETTE.md §6).</summary>
    public static readonly TimeSpan LongerFinish = TimeSpan.FromSeconds(4);

    /// <summary>The numbers of a round whose ball lands on <paramref name="number"/>: its own alone when the jackpot <paramref name="popped"/> there, else none or a few others.</summary>
    public static IReadOnlyList<int> Numbers(int number, bool popped, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!Wheel.IsNumber(number))
        {
            throw new ArgumentOutOfRangeException(nameof(number), number, "A number is 0 to 36.");
        }

        if (popped)
        {
            return [number];
        }

        if (random.NextBelow(100) >= ChancePercent)
        {
            return [];
        }

        var count = 1 + random.NextBelow(MostNumbers);
        var numbers = new List<int>(count);
        while (numbers.Count < count)
        {
            var drawn = random.NextBelow(Wheel.Pockets);
            if (drawn != number && !numbers.Contains(drawn))
            {
                numbers.Add(drawn);
            }
        }

        return numbers;
    }
}
