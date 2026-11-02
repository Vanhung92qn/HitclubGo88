namespace Games.Aviator.Tests;

/// <summary>A random source that answers with the values it was given, in order, and fails loudly past them or out of range.</summary>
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
}

/// <summary>A seeded source for the long simulations: test code only, money draws use the cryptographic one.</summary>
internal sealed class Seeded(int seed) : IRandomSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveMax) => _random.Next(exclusiveMax);
}
