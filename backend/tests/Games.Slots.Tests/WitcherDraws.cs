using Games.Slots.Witcher;
using static Games.Slots.Witcher.WitcherSymbols;

namespace Games.Slots.Tests;

/// <summary>The client's name of a cell, back to the symbol it names: what the recordings are written in.</summary>
internal static class WitcherCells
{
    public static short Parse(string name) => name switch
    {
        "2" => Ciri,
        "3" => Renfri,
        "4" => Sabrina,
        "5" => Jaskier,
        "6" => Gem,
        "7" => Pouch,
        "8" => Scroll,
        "9" => Book,
        "10" => Wolf,
        "J" => Claw,
        "Q" => Caltrop,
        "A" => Scatter,
        "K" => Geralt,
        "K1" => Magic,
        _ => throw new ArgumentException($"No cell of the Witcher is named {name}.", nameof(name)),
    };

    /// <summary>A grid written as the client writes it: fifteen names, by reel, row 0 at the top.</summary>
    public static short[] Grid(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Assert.Equal(Cells, names.Length);
        return [.. names.Select(Parse)];
    }
}

/// <summary>Plays with exactly these draws: one draw too many, or one left over, fails the test.</summary>
internal sealed class WitcherExactly(int[] draws) : IRandomSource
{
    public int Taken { get; private set; }

    public bool Spent => Taken == draws.Length;

    public int NextBelow(int exclusiveMax)
    {
        Assert.True(Taken < draws.Length, "The rules drew more than the script holds.");
        var draw = draws[Taken++];
        Assert.InRange(draw, 0, exclusiveMax - 1);
        return draw;
    }
}

/// <summary>
/// The draws that make <see cref="WitcherReels"/> lay the given cells, in the order the rules draw them: the one chance of
/// Geralt's reel, then each reel's cells, then the chance of the twin swords on each reel.
/// </summary>
internal sealed class WitcherDraws
{
    private readonly List<int> _draws = [];

    public int[] ToArray() => [.. _draws];

    public WitcherDraws Chance(int draw)
    {
        _draws.Add(draw);
        return this;
    }

    /// <summary>The draw that picks this symbol out of the paying reel.</summary>
    public WitcherDraws Symbol(short symbol)
    {
        var at = 0;
        foreach (var (candidate, weight) in WitcherReels.Paying.Weights)
        {
            if (candidate == symbol)
            {
                return Chance(at);
            }

            at += weight;
        }

        throw new ArgumentException($"The paying reel holds no {symbol}.", nameof(symbol));
    }

    /// <summary>The draws of a paid spin's fifteen cells (<see cref="WitcherReels.DrawPaid"/>, with its Geralt chance).</summary>
    public WitcherDraws Paid(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        var fills = matrix[0] == Geralt;
        Chance(fills ? 0 : 1);
        if (!fills)
        {
            for (var row = 0; row < Rows; row++)
            {
                Assert.True(Pays(matrix[row]), "Reel 1 of a paid spin holds Geralt or paying symbols.");
                Symbol(matrix[row]);
            }
        }

        for (var reel = 1; reel <= 3; reel++)
        {
            var scatter = -1;
            for (var row = 0; row < Rows; row++)
            {
                if (matrix[(reel * Rows) + row] == Scatter)
                {
                    Assert.Equal(-1, scatter);
                    scatter = row;
                }
            }

            // Below ScatterOf the reel takes a Scatter; ScatterOf itself is the first draw that takes none.
            Chance(scatter >= 0 ? 0 : WitcherReels.ScatterOf);
            if (scatter >= 0)
            {
                Chance(scatter);
            }

            for (var row = 0; row < Rows; row++)
            {
                if (row != scatter)
                {
                    Symbol(matrix[(reel * Rows) + row]);
                }
            }
        }

        for (var row = 0; row < Rows; row++)
        {
            Symbol(matrix[(4 * Rows) + row]);
        }

        return this;
    }

    /// <summary>The draws that land the twin swords on exactly these cells (<see cref="WitcherReels.DrawSwords"/>).</summary>
    public WitcherDraws Swords(IReadOnlyList<short> matrix, params int[] swords)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(swords);
        for (var reel = 0; reel < Reels; reel++)
        {
            int? at = null;
            foreach (var sword in swords)
            {
                if (sword / Rows == reel)
                {
                    Assert.Null(at);
                    at = sword;
                }
            }

            // Only a draw of 0 brings the swords to a reel; any other leaves it bare.
            Chance(at is null ? 1 : 0);
            if (at is null)
            {
                continue;
            }

            var paying = new List<int>();
            for (var row = 0; row < Rows; row++)
            {
                if (Pays(matrix[(reel * Rows) + row]))
                {
                    paying.Add((reel * Rows) + row);
                }
            }

            var place = paying.IndexOf(at.Value);
            Assert.True(place >= 0, "The twin swords land on a paying cell.");
            Chance(place);
        }

        return this;
    }

    /// <summary>The draws of a free spin's fifteen cells (<see cref="WitcherReels.DrawFree"/>).</summary>
    public WitcherDraws Free(IReadOnlyList<short> matrix)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                var cell = matrix[(reel * Rows) + row];
                if (reel is 0 or 4)
                {
                    // Below MagicOf the cell is a wild of Triss and Yennefer; MagicOf itself is the first draw that is not.
                    Chance(cell == Magic ? 0 : WitcherReels.MagicOf);
                    if (cell != Magic)
                    {
                        Symbol(cell);
                    }
                }
                else if (reel != 2)
                {
                    Symbol(cell);
                }
                else
                {
                    Assert.Equal(Geralt, cell);
                }
            }
        }

        return this;
    }
}
