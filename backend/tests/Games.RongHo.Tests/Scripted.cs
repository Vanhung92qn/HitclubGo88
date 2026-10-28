namespace Games.RongHo.Tests;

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
}

/// <summary>The 52 × 52 pairs of card kinds, each with how many of the shoe's 172,640 deals it stands for.</summary>
internal static class Deals
{
    public static IEnumerable<(Coup Coup, int Weight)> AllWeighted()
    {
        for (var dragon = 0; dragon < Card.Kinds; dragon++)
        {
            for (var tiger = 0; tiger < Card.Kinds; tiger++)
            {
                // Written from the shoe itself, not from Shoe.Weight: 8 of each card; the same card twice leaves 7.
                yield return (new Coup(Card.OfKind(dragon), Card.OfKind(tiger)), dragon == tiger ? 8 * 7 : 8 * 8);
            }
        }
    }
}
