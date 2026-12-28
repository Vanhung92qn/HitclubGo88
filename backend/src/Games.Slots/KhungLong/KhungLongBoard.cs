using static Games.Slots.KhungLong.KhungLongSymbols;

namespace Games.Slots.KhungLong;

/// <summary>
/// Khủng Long's board between the moves of one cascade: a square of <paramref name="Size"/> reels of <paramref name="Size"/>,
/// and how high each colour's food stands. Cell (reel, row) is <c>Cells[(reel * Size) + row]</c> with row 0 at the top — the
/// same index the client works in (T468/ProgressSymbolModule9809.ts:196-203 _getPositionByIndex reads a reward's cell that
/// way), and the one <see cref="Cc30.Cc30SlotGrid"/> uses. A value, never changed in place: every move makes a new board.
/// </summary>
/// <param name="Size">Five, six or seven: the volcano grows it, and nothing shrinks it inside a session.</param>
/// <param name="Cells">The symbols, by reel.</param>
/// <param name="Levels">Each colour's food level, 1 to 3: every food cell of a colour always shows that level.</param>
public sealed record KhungLongBoard(int Size, IReadOnlyList<short> Cells, IReadOnlyList<int> Levels)
{
    /// <summary>Every colour at level 1, where a paid spin starts.</summary>
    public static readonly IReadOnlyList<int> FirstLevels = [1, 1, 1, 1];

    /// <summary>How many cells the board has.</summary>
    public int Count => Size * Size;

    /// <summary>The cell at (reel, row).</summary>
    public short At(int reel, int row) => Cells[(reel * Size) + row];

    /// <summary>The reel an index sits on.</summary>
    public int ReelOf(int at) => at / Size;

    /// <summary>The row an index sits on.</summary>
    public int RowOf(int at) => at % Size;

    /// <summary>The cells sharing a side with this one, in a fixed order: up, down, left, right.</summary>
    public IEnumerable<int> Around(int at)
    {
        var reel = ReelOf(at);
        var row = RowOf(at);
        if (row > 0)
        {
            yield return at - 1;
        }

        if (row < Size - 1)
        {
            yield return at + 1;
        }

        if (reel > 0)
        {
            yield return at - Size;
        }

        if (reel < Size - 1)
        {
            yield return at + Size;
        }
    }

    /// <summary>Where each dinosaur stands, by colour; −1 for a colour whose dinosaur is not on the board.</summary>
    public int[] Dens()
    {
        var dens = new int[Colours];
        Array.Fill(dens, -1);
        for (var at = 0; at < Cells.Count; at++)
        {
            if (IsDinosaur(Cells[at]))
            {
                dens[ColourOf(Cells[at])] = at;
            }
        }

        return dens;
    }

    /// <summary>This board with these cells, its size and levels kept.</summary>
    public KhungLongBoard With(IReadOnlyList<short> cells) => this with { Cells = cells };

    /// <summary>
    /// This board with every food cell of <paramref name="colour"/> raised one level, to <see cref="KhungLongSymbols.Levels"/>
    /// at most: what the rain cloud does to one colour and the thundercloud to all four
    /// (9809_Content_SpecialSymbols2.png). A colour already at the top is left as it is.
    /// </summary>
    public KhungLongBoard Raised(int colour)
    {
        if (Levels[colour] >= KhungLongSymbols.Levels)
        {
            return this;
        }

        var levels = Levels.ToArray();
        levels[colour]++;
        var cells = Cells.ToArray();
        for (var at = 0; at < cells.Length; at++)
        {
            if (IsFood(cells[at]) && ColourOf(cells[at]) == colour)
            {
                cells[at] = FoodOf(colour, levels[colour]);
            }
        }

        return new KhungLongBoard(Size, cells, levels);
    }

    /// <summary>This board with every colour raised: the thundercloud.</summary>
    public KhungLongBoard RaisedAll()
    {
        var board = this;
        for (var colour = 0; colour < Colours; colour++)
        {
            board = board.Raised(colour);
        }

        return board;
    }

    /// <summary>
    /// The board one size larger, the volcano's doing: a reel is added on the LEFT and a row at the TOP, so every cell that
    /// stood at (reel, row) now stands at (reel + 1, row + 1), and everything new is <see cref="KhungLongSymbols.Empty"/> for
    /// the fall to fill. At <see cref="KhungLongSymbols.LastSize"/> the board is returned as it is.
    /// </summary>
    /// <remarks>
    /// 🔴 Left and top, not right and bottom. The client moves its own cells that way and nothing tells it otherwise:
    /// T468/SlotTableData9809.ts:82-100 <c>convertNewMatrix</c> reads new (r, l) from old (r − grown, l − grown), and
    /// T468/SlotTableModule9809.ts:191-199 moves a volcano still waiting to <c>(reel + grown, row + grown)</c>. The recorded
    /// frames say the same: on the blast between steps 11 and 12 of 9809_Tutorial_VND.json, a reel added on the left puts 14 of
    /// the 17 surviving cells where the recording has them (the three that miss are three dinosaurs that swapped places), and a
    /// reel added on the right puts 1. Growing the wrong way slides every surviving cell one reel across from where the player
    /// watched it fall.
    /// </remarks>
    public KhungLongBoard Grown()
    {
        if (Size >= LastSize)
        {
            return this;
        }

        var size = Size + 1;
        var cells = new short[size * size];
        Array.Fill(cells, Empty);
        for (var reel = 0; reel < Size; reel++)
        {
            for (var row = 0; row < Size; row++)
            {
                cells[((reel + 1) * size) + row + 1] = At(reel, row);
            }
        }

        return new KhungLongBoard(size, cells, Levels);
    }

    /// <summary>
    /// The board after everything falls: each reel's surviving cells keep their order and settle at the bottom, and the
    /// holes they leave gather at the top for the refill (T460/CascadeModuleConfig9809.ts, DROP_SYMBOL_CODE "E"). Dinosaurs
    /// fall with everything else, which is how they end a cascade standing on the floor.
    /// </summary>
    public KhungLongBoard Fallen()
    {
        var cells = new short[Count];
        Array.Fill(cells, Empty);
        for (var reel = 0; reel < Size; reel++)
        {
            var row = Size - 1;
            for (var from = Size - 1; from >= 0; from--)
            {
                var cell = At(reel, from);
                if (cell != Empty)
                {
                    cells[(reel * Size) + row--] = cell;
                }
            }
        }

        return With(cells);
    }

    /// <summary>Whether a volcano eaten earlier is still waiting to blow.</summary>
    public bool Erupting() => Cells.Contains(KhungLongSymbols.Erupting);

    /// <summary>
    /// 🔴 The cells one erupting volcano clears: everything within two reels and two rows of it but the four far corners, and
    /// never another cell whose symbol the client draws as an "F" — the other specials and another erupting volcano ride it out
    /// (Sprites/9809_Content_SpecialSymbols3.png). Its own cell always clears. The client works the same cells out for itself
    /// from the board it was sent (T468/SlotTableData9809.ts:30-46 getMatrixExplode), so this shape is not ours to choose: it
    /// has to be that one, or the animation clears cells the next board still shows.
    /// </summary>
    public IEnumerable<int> Blast(int at)
    {
        var reel = ReelOf(at);
        var row = RowOf(at);
        for (var nextReel = reel - 2; nextReel <= reel + 2; nextReel++)
        {
            for (var nextRow = row - 2; nextRow <= row + 2; nextRow++)
            {
                if (nextReel < 0 || nextReel >= Size || nextRow < 0 || nextRow >= Size
                    || (Math.Abs(nextReel - reel) == 2 && Math.Abs(nextRow - row) == 2))
                {
                    continue;
                }

                var cell = (nextReel * Size) + nextRow;
                if (cell == at || !KhungLongSymbols.Fiery(At(nextReel, nextRow)))
                {
                    yield return cell;
                }
            }
        }
    }

    /// <summary>
    /// The board after every volcano waiting on it blows: each clears what is around it, and each grows the board by a reel and
    /// a row — to seven of seven at most. Nothing falls here; the caller lets the board fall and fills it.
    /// </summary>
    public KhungLongBoard Blown()
    {
        var erupting = new List<int>();
        for (var at = 0; at < Cells.Count; at++)
        {
            if (Cells[at] == KhungLongSymbols.Erupting)
            {
                erupting.Add(at);
            }
        }

        if (erupting.Count == 0)
        {
            return this;
        }

        var cells = Cells.ToArray();
        foreach (var at in erupting)
        {
            foreach (var cell in Blast(at))
            {
                cells[cell] = KhungLongSymbols.Empty;
            }
        }

        var board = With(cells);
        foreach (var unused in erupting)
        {
            board = board.Grown();
        }

        return board;
    }

    /// <summary>The cells that are <see cref="KhungLongSymbols.Empty"/>, ascending: what a refill has to fill.</summary>
    public IReadOnlyList<int> Holes()
    {
        var holes = new List<int>();
        for (var at = 0; at < Cells.Count; at++)
        {
            if (Cells[at] == Empty)
            {
                holes.Add(at);
            }
        }

        return holes;
    }
}
