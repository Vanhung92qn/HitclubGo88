using Games.Slots.OngDo;
using static Games.Slots.OngDo.OngDoSymbols;

namespace Games.Slots.Tests;

/// <summary>
/// The draws that make Ông Đồ's tables yield the given outcomes, in the order the rules draw them (OngDoSpin.DrawEntering,
/// DrawCells, DrawRoll): a scripted generator plays them back, so a recorded frame comes out of the very code that draws.
/// </summary>
internal sealed class OngDoDraws
{
    private readonly List<int> _draws = [];

    /// <summary>A cell entering a ribbon: its glyph, then a word's coins from the paid or the free table.</summary>
    public OngDoDraws Entering(string cell, bool free)
    {
        var parsed = BonusCell.Parse(cell);
        Symbol(OngDoOdds.EnteringGlyphs, (short)parsed.Glyph);
        if (!parsed.IsGold)
        {
            Symbol(free ? OngDoOdds.FreeCredits : OngDoOdds.NormalCredits, (short)parsed.Credit);
        }

        return this;
    }

    /// <summary>A fresh ribbon: its seven cells, entering one after another.</summary>
    public OngDoDraws Roll(string roll, bool free)
    {
        foreach (var cell in roll.Split(';'))
        {
            Entering(cell, free);
        }

        return this;
    }

    /// <summary>
    /// The cells of a spin, as the client's <c>mx</c> names them: each reel's three cells (under a Scatter, the reel's first symbol,
    /// which the Scatter covers), then on a reel a Scatter may land on its chance (landing or not) and the Scatter's row. A reel of
    /// <paramref name="forced"/> draws no chance, only the row.
    /// </summary>
    public OngDoDraws Cells(string[] mx, bool free, params int[] forced)
    {
        Assert.Equal(15, mx.Length);
        for (var reel = 1; reel <= 5; reel++)
        {
            var table = OngDoOdds.CellsOf(reel);
            var scatterRow = -1;
            for (var row = 0; row < 3; row++)
            {
                var symbol = OngDoSymbols.Parse(mx[((reel - 1) * 3) + row]) ?? throw new ArgumentException($"\"{mx[((reel - 1) * 3) + row]}\" is no symbol.");
                if (symbol == Scatter)
                {
                    Assert.True(scatterRow < 0, $"Reel {reel} shows two Scatters: no draw makes that.");
                    scatterRow = row;
                    symbol = table.Weights[0].Symbol;
                }

                Symbol(table, symbol);
            }

            if (forced.Contains(reel))
            {
                Assert.True(scatterRow >= 0, $"Reel {reel} is forced and shows no Scatter.");
                _draws.Add(scatterRow);
            }
            else if (OngDoOdds.ScatterPpm(reel, free) > 0)
            {
                _draws.Add(scatterRow >= 0 ? 0 : OngDoOdds.ChanceScale - 1);
                if (scatterRow >= 0)
                {
                    _draws.Add(scatterRow);
                }
            }
            else
            {
                Assert.True(scatterRow < 0, $"Reel {reel} shows a Scatter where none lands.");
            }
        }

        return this;
    }

    public OngDoDraws Draw(int draw)
    {
        _draws.Add(draw);
        return this;
    }

    public OngDoDraws Symbol(WeightedSymbols table, short symbol)
    {
        var at = 0;
        foreach (var (candidate, weight) in table.Weights)
        {
            if (candidate == symbol)
            {
                _draws.Add(at);
                return this;
            }

            at += weight;
        }

        throw new ArgumentException($"The table holds no {symbol}.", nameof(symbol));
    }

    public int[] ToArray() => [.. _draws];

    /// <summary>The fifteen symbols the client names so.</summary>
    public static short[] Matrix(params string[] mx) => [.. mx.Select(name => OngDoSymbols.Parse(name) ?? throw new ArgumentException($"\"{name}\" is no symbol."))];
}

/// <summary>Plays back the given draws, and tells how many were taken.</summary>
internal sealed class OngDoScript(int[] draws) : IRandomSource
{
    public int Taken { get; private set; }

    public bool Done => Taken == draws.Length;

    public int NextBelow(int exclusiveMax)
    {
        Assert.True(Taken < draws.Length, "The rules drew more than the script holds.");
        var draw = draws[Taken++];
        Assert.InRange(draw, 0, exclusiveMax - 1);
        return draw;
    }
}
