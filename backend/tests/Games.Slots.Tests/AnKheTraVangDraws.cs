using Games.Slots.AnKheTraVang;
using static Games.Slots.AnKheTraVang.AnKheTraVangSymbols;

namespace Games.Slots.Tests;

/// <summary>A grid of Ăn Khế Trả Vàng written as the client writes it.</summary>
internal static class AnKheTraVangCells
{
    public static short Parse(string name) =>
        AnKheTraVangSymbols.Of(name) ?? throw new ArgumentException($"No cell of Ăn Khế Trả Vàng is named {name}.", nameof(name));

    /// <summary>Fifteen names by reel, row 0 at the top: the order the rules hold them in.</summary>
    public static short[] Grid(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Assert.Equal(Cells, names.Length);
        return [.. names.Select(Parse)];
    }

    /// <summary>
    /// Fifteen names as the wire carries them — BY ROW, which is what <c>matrix</c> holds: utils.js:533-542
    /// (<c>convertSlotMatrixBatch1ToBase</c>) reads cell (reel, row) out of <c>t[reel + 5 · row]</c>. Laid back out by reel.
    /// </summary>
    public static short[] Wire(params string[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        Assert.Equal(Cells, names.Length);
        var grid = new short[Cells];
        for (var reel = 0; reel < Reels; reel++)
        {
            for (var row = 0; row < Rows; row++)
            {
                grid[(reel * Rows) + row] = Parse(names[reel + (Reels * row)]);
            }
        }

        return grid;
    }
}

/// <summary>Plays with exactly these draws: one draw too many, or one left over, fails the test.</summary>
internal sealed class AnKheTraVangExactly(int[] draws) : IRandomSource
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
/// The draws that make <see cref="AnKheTraVangReels"/> lay the given cells, in the order the rules draw them: reel 1's three
/// paying cells, then each of reels 2, 3 and 4 — its one chance of a special, where the special lands, and the cells left — then
/// reel 5's three cells.
/// </summary>
internal sealed class AnKheTraVangDraws
{
    private readonly List<int> _draws = [];

    public int[] ToArray() => [.. _draws];

    public AnKheTraVangDraws Chance(int draw)
    {
        _draws.Add(draw);
        return this;
    }

    /// <summary>The draw that picks this symbol out of a weighted reel.</summary>
    public AnKheTraVangDraws Symbol(WeightedSymbols reel, short symbol)
    {
        ArgumentNullException.ThrowIfNull(reel);
        var at = 0;
        foreach (var (candidate, weight) in reel.Weights)
        {
            if (candidate == symbol)
            {
                return Chance(at);
            }

            at += weight;
        }

        throw new ArgumentException($"That reel holds no {symbol}.", nameof(symbol));
    }

    /// <summary>The draws of a paid spin's fifteen cells (<see cref="AnKheTraVangReels.DrawPaid"/>).</summary>
    public AnKheTraVangDraws Paid(IReadOnlyList<short> matrix) =>
        Spin(matrix, AnKheTraVangReels.PaidCells, AnKheTraVangReels.ScatterOf, AnKheTraVangReels.BonusOf);

    /// <summary>The draws of a free spin's fifteen cells (<see cref="AnKheTraVangReels.DrawFree"/>).</summary>
    public AnKheTraVangDraws Free(IReadOnlyList<short> matrix) =>
        Spin(matrix, AnKheTraVangReels.FreeCells, AnKheTraVangReels.FreeScatterOf, bonusOf: 0);

    private AnKheTraVangDraws Spin(IReadOnlyList<short> matrix, WeightedSymbols cells, int scatterOf, int bonusOf)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        for (var row = 0; row < Rows; row++)
        {
            Assert.True(Pays(matrix[row]), "Reel 1 holds paying symbols only.");
            Symbol(AnKheTraVangReels.Paying, matrix[row]);
        }

        foreach (var reel in AnKheTraVangReels.SpecialReels)
        {
            var at = -1;
            short special = 0;
            for (var row = 0; row < Rows; row++)
            {
                var cell = matrix[(reel * Rows) + row];
                if (cell is Scatter or Bonus)
                {
                    Assert.Equal(-1, at);
                    at = row;
                    special = cell;
                }
            }

            // A draw below ScatterOf takes a Scatter, below ScatterOf + BonusOf a Bonus; the sum itself is the first that takes none.
            Chance(special switch
            {
                Scatter => 0,
                Bonus => scatterOf,
                _ => scatterOf + bonusOf,
            });
            if (at >= 0)
            {
                Chance(at);
            }

            for (var row = 0; row < Rows; row++)
            {
                if (row != at)
                {
                    Symbol(cells, matrix[(reel * Rows) + row]);
                }
            }
        }

        for (var row = 0; row < Rows; row++)
        {
            Symbol(cells, matrix[(4 * Rows) + row]);
        }

        return this;
    }
}
