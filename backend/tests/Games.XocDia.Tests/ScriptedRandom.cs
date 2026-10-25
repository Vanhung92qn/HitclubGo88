namespace Games.XocDia.Tests;

/// <summary>An <see cref="IRandomSource"/> that returns the values it was given, in order — so a test scripts a draw.</summary>
public sealed class ScriptedRandom(params int[] values) : IRandomSource
{
    private readonly int[] _values = values;
    private int _next;

    public int NextBelow(int exclusiveMax)
    {
        if (_next >= _values.Length)
        {
            throw new InvalidOperationException("The script ran out of values.");
        }

        var value = _values[_next++];
        return value >= 0 && value < exclusiveMax
            ? value
            : throw new InvalidOperationException($"Scripted value {value} is not in [0, {exclusiveMax}).");
    }
}

/// <summary>Enumerators every test uses.</summary>
public static class AllResults
{
    /// <summary>The sixteen equally-likely coin outcomes (each of four coins red or white).</summary>
    public static IEnumerable<Coins> Outcomes()
    {
        foreach (var a in Faces)
        {
            foreach (var b in Faces)
            {
                foreach (var c in Faces)
                {
                    foreach (var d in Faces)
                    {
                        yield return new Coins(a, b, c, d);
                    }
                }
            }
        }
    }

    private static readonly CoinFace[] Faces = [CoinFace.Red, CoinFace.White];
}
