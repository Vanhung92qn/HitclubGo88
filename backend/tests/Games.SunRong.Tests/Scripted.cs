namespace Games.SunRong.Tests;

/// <summary>A random source that answers with the values it was given, in order — and fails loudly when a value is out of
/// the asked range or the script runs out, so a test never passes on draws it did not mean.</summary>
internal sealed class Scripted(params int[] values) : IRandomSource
{
    private int _next;

    public int NextBelow(int exclusiveMax)
    {
        if (_next >= values.Length)
        {
            throw new InvalidOperationException("The scripted draws ran out.");
        }

        var value = values[_next++];
        return value >= 0 && value < exclusiveMax
            ? value
            : throw new InvalidOperationException($"Scripted draw {value} is outside [0, {exclusiveMax}).");
    }

    /// <summary>Every scripted draw was used: a test that meant three draws did not stop at two.</summary>
    public bool Spent => _next == values.Length;
}

/// <summary>
/// A seeded generator for simulations only: thousands of draws repeatable from run to run. Never money's source — the rules
/// take <see cref="CryptoRandomSource"/> in production (CLAUDE.md rule 15); this lives in the tests alone.
/// </summary>
internal sealed class Seeded(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}
