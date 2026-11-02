namespace Games.Slots.Tests;

/// <summary>Every set of five cards, in ascending codes, the last code turning fastest (tools/minipoker-diff's order).</summary>
internal static class Fives
{
    public static IEnumerable<short[]> All()
    {
        for (short a = 0; a < 52; a++)
        {
            for (var b = (short)(a + 1); b < 52; b++)
            {
                for (var c = (short)(b + 1); c < 52; c++)
                {
                    for (var d = (short)(c + 1); d < 52; d++)
                    {
                        for (var e = (short)(d + 1); e < 52; e++)
                        {
                            yield return [a, b, c, d, e];
                        }
                    }
                }
            }
        }
    }
}

/// <summary>A generator with a seed: the same draws each run, so a test of the odds is never flaky. Tests only: money draws crypto.</summary>
internal sealed class SeededRandom(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}

/// <summary>Plays back the given draws.</summary>
internal sealed class Scripted(params int[] draws) : IRandomSource
{
    private int _at;

    public int NextBelow(int exclusiveMax)
    {
        var draw = draws[_at++];
        Assert.InRange(draw, 0, exclusiveMax - 1);
        return draw;
    }
}
