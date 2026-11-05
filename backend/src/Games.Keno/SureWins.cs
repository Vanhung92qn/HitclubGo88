namespace Games.Keno;

/// <summary>A ball of the draw and the gates that became sure winners when it fell, ascending.</summary>
public readonly record struct SureMark(int Ball, IReadOnlyList<int> Gates);

/// <summary>
/// When each winning side gate became certain while the balls fell: the client's <c>sw</c>, which lights a gate "sure to win" as its ball
/// drops (ResultLayer3995.ts:166-171, 209-212; CompoBet3995.ts:232-260). The client lays down no rule (docs/HOP-DONG-KENO.md §4.5); the
/// server's [docs/THIET-KE-KENO.md §4.8]: a gate is marked under the EARLIEST ball after which every way of drawing the balls still to fall
/// makes it win — exactly, by listing what the rest can add (how much, how many low balls), not by bounds. Every winning gate is marked
/// once; one that is only certain at the last ball is marked under the tenth. Pure.
/// </summary>
public static class SureWins
{
    // Bits of a sum: the most the nine balls still to fall after the first can add is 40 + 39 + … + 32 = 324.
    private const int Words = 6;

    public static IReadOnlyList<SureMark> Of(Draw draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        var pending = Gates.All.Where(gate => Gates.Wins(gate, draw)).ToList();
        var marks = new List<SureMark>();
        var fallen = new bool[Balls.Count + 1];
        var total = 0;
        var low = 0;
        for (var k = 1; k <= Balls.Drawn && pending.Count > 0; k++)
        {
            var ball = draw.Order[k - 1];
            fallen[ball] = true;
            total += ball;
            low += Balls.IsLow(ball) ? 1 : 0;
            var outcomes = Outcomes(fallen, Balls.Drawn - k);
            var sure = pending.Where(gate => outcomes.All(outcome => Gates.Wins(gate, total + outcome.Sum, low + outcome.Low))).ToList();
            if (sure.Count == 0)
            {
                continue;
            }

            marks.Add(new SureMark(ball, [.. sure.Select(gate => (int)gate).Order()]));
            pending.RemoveAll(sure.Contains);
        }

        return marks;
    }

    /// <summary>Every (sum, how many low) that <paramref name="count"/> balls not yet fallen can make.</summary>
    private static List<(int Sum, int Low)> Outcomes(bool[] fallen, int count)
    {
        // reach[c, l] holds, as bits, the sums c chosen balls with l low ones among them can make.
        var reach = new ulong[count + 1, count + 1, Words];
        reach[0, 0, 0] = 1;
        var chosen = 0;
        for (var ball = 1; ball <= Balls.Count; ball++)
        {
            if (fallen[ball])
            {
                continue;
            }

            var isLow = Balls.IsLow(ball) ? 1 : 0;
            for (var c = Math.Min(chosen, count - 1); c >= 0; c--)
            {
                for (var l = c; l >= 0; l--)
                {
                    ShiftOr(reach, c, l, c + 1, l + isLow, ball);
                }
            }

            chosen++;
        }

        var outcomes = new List<(int Sum, int Low)>();
        for (var l = 0; l <= count; l++)
        {
            for (var word = 0; word < Words; word++)
            {
                var bits = reach[count, l, word];
                while (bits != 0)
                {
                    var bit = System.Numerics.BitOperations.TrailingZeroCount(bits);
                    outcomes.Add(((word * 64) + bit, l));
                    bits &= bits - 1;
                }
            }
        }

        return outcomes;
    }

    /// <summary>reach[toC, toL] |= reach[fromC, fromL] shifted left by <paramref name="shift"/> bits.</summary>
    private static void ShiftOr(ulong[,,] reach, int fromC, int fromL, int toC, int toL, int shift)
    {
        var whole = shift / 64;
        var part = shift % 64;
        for (var word = Words - 1; word >= 0; word--)
        {
            var source = word - whole;
            if (source < 0)
            {
                continue;
            }

            var value = reach[fromC, fromL, source] << part;
            if (part != 0 && source > 0)
            {
                value |= reach[fromC, fromL, source - 1] >> (64 - part);
            }

            reach[toC, toL, word] |= value;
        }
    }
}
