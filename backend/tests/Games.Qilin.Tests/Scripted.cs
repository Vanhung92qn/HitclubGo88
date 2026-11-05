namespace Games.Qilin.Tests;

/// <summary>A random source that answers with the values it was given, in order — and fails loudly when a value is out of
/// the asked range or the script runs out, so a test never passes on draws it did not mean.</summary>
internal sealed class Scripted(params int[] values) : IRandomSource
{
    private int _next;

    public int Used => _next;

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

/// <summary>
/// The rules written again from the guide picture and the client's tile table, not from the code under test: what each test
/// checks the code against.
/// </summary>
internal static class Oracle
{
    /// <summary>The client's colours, tile 1 first, transcribed from QilinTileConfig.ts (Y yellow, P pink, R red, U purple, B blue).</summary>
    public const string ClientColours = "YBURBPBURBYUBRUBPURUBYURUBPBURUB";

    public static Gate Colour(int tile) => ClientColours[tile - 1] switch
    {
        'Y' => Gate.Yellow,
        'P' => Gate.Pink,
        'R' => Gate.Red,
        'U' => Gate.Purple,
        'B' => Gate.Blue,
        var other => throw new InvalidOperationException($"No colour '{other}'."),
    };

    /// <summary>The guide's ratios: Chẵn 1:2, Lẻ 1:2, Vàng 1:10, Hồng 1:10, Đỏ 1:5, Tím 1:3, Lam 1:3 — returned, stake included.</summary>
    public static int Ratio(Gate gate) => new[] { 2, 2, 10, 10, 5, 3, 3 }[(int)gate];

    public static int Stop(int start, int d1, int d2, int d3)
    {
        var tile = start;
        for (var step = 0; step < d1 + d2 + d3; step++)
        {
            tile = tile == 32 ? 1 : tile + 1;
        }

        return tile;
    }

    public static bool Wins(Gate gate, int tile) => gate switch
    {
        Gate.Even => tile % 2 == 0,
        Gate.Odd => tile % 2 == 1,
        _ => Colour(tile) == gate,
    };

    public static long Returned(Gate gate, long amount, int start, int d1, int d2, int d3)
    {
        if (!Wins(gate, Stop(start, d1, d2, d3)))
        {
            return 0;
        }

        var plain = amount * Ratio(gate);
        return d1 == d2 && d2 == d3 ? plain * 3 / 2 : plain;
    }

    public static IEnumerable<(int D1, int D2, int D3)> Throws()
    {
        for (var d1 = 1; d1 <= 6; d1++)
        {
            for (var d2 = 1; d2 <= 6; d2++)
            {
                for (var d3 = 1; d3 <= 6; d3++)
                {
                    yield return (d1, d2, d3);
                }
            }
        }
    }
}
