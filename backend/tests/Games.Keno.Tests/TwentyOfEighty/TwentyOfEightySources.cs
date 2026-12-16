using Games.Keno.TwentyOfEighty;

namespace Games.Keno.Tests.TwentyOfEighty;

/// <summary>A source that answers the draws it was given, in order, and fails a test that asks for more or out of range.</summary>
internal sealed class TwentyOfEightyScriptedSource(params int[] values) : ITwentyOfEightyRandomSource
{
    private readonly Queue<int> values = new(values);

    public int NextBelow(int exclusiveMax)
    {
        var value = values.Dequeue();
        Assert.InRange(value, 0, exclusiveMax - 1);
        return value;
    }
}

/// <summary>A seeded, reproducible source for many rounds — tests only: the rules never see <see cref="Random"/>.</summary>
internal sealed class TwentyOfEightySeededSource(int seed) : ITwentyOfEightyRandomSource
{
    private readonly Random random = new(seed);

    public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
}

/// <summary>
/// Every set of twenty balls of 1..80, counted exactly by how many low balls (1..40) it has and its total — a dynamic program over the
/// eighty balls, written apart from the rules, so the counts the tests pin are the rules' and nothing else: C(80, 20) =
/// 3,535,316,142,212,174,320 sets in all (it fits a long: every count is at most that).
/// </summary>
internal static class TwentyOfEightyAllDraws
{
    public const long Total = 3_535_316_142_212_174_320;

    /// <summary>Counts[low, total]: the sets with that many low balls and that total.</summary>
    public static readonly long[,] Counts = Count();

    private static long[,] Count()
    {
        const int drawn = 20;
        const int most = 1_410;

        // ways[c, l, s]: sets of c balls among those seen so far, l of them low, summing to s.
        var ways = new long[drawn + 1, drawn + 1, most + 1];
        ways[0, 0, 0] = 1;
        for (var ball = 1; ball <= 80; ball++)
        {
            var low = ball <= 40 ? 1 : 0;
            for (var c = Math.Min(ball, drawn); c >= 1; c--)
            {
                for (var l = low; l <= c; l++)
                {
                    for (var s = most; s >= ball; s--)
                    {
                        var from = ways[c - 1, l - low, s - ball];
                        if (from != 0)
                        {
                            ways[c, l, s] = checked(ways[c, l, s] + from);
                        }
                    }
                }
            }
        }

        var counts = new long[drawn + 1, most + 1];
        for (var l = 0; l <= drawn; l++)
        {
            for (var s = 0; s <= most; s++)
            {
                counts[l, s] = ways[drawn, l, s];
            }
        }

        return counts;
    }
}
