namespace Games.Keno.Tests;

/// <summary>A source that answers the draws it was given, in order, and fails a test that asks for more or out of range.</summary>
internal sealed class ScriptedSource(params int[] values) : IRandomSource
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
internal sealed class SeededSource(int seed) : IRandomSource
{
    private readonly Random random = new(seed);

    public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
}

/// <summary>
/// Every set of ten balls, counted exactly by how many low balls it has and its total — a dynamic program over the forty balls, written
/// apart from the rules so the counts the tests pin are the rules' and nothing else: C(40,10) = 847,660,528 sets in all.
/// </summary>
internal static class AllDraws
{
    public static readonly long[,] Counts = Count();

    public const long Total = 847_660_528;

    private static long[,] Count()
    {
        // ways[c, l, s]: sets of c balls, l of them low, summing to s.
        var ways = new long[11, 11, 356];
        ways[0, 0, 0] = 1;
        for (var ball = 1; ball <= 40; ball++)
        {
            var low = ball <= 20 ? 1 : 0;
            for (var c = 9; c >= 0; c--)
            {
                for (var l = c; l >= 0; l--)
                {
                    for (var s = 355 - ball; s >= 0; s--)
                    {
                        if (ways[c, l, s] != 0)
                        {
                            ways[c + 1, l + low, s + ball] += ways[c, l, s];
                        }
                    }
                }
            }
        }

        var counts = new long[11, 356];
        for (var l = 0; l <= 10; l++)
        {
            for (var s = 0; s <= 355; s++)
            {
                counts[l, s] = ways[10, l, s];
            }
        }

        return counts;
    }
}
