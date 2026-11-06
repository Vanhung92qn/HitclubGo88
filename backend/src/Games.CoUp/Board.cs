using System.Text;

namespace Games.CoUp;

/// <summary>
/// The position as both players see it: who stands where, the kind each piece moves as, and which pieces are still face down. It
/// holds no hidden identity — that is the <see cref="Arrangement"/>'s, kept apart so that what can be computed from a board (moves,
/// check, mate) can be computed by anyone, the client and a bot included, and leaks nothing (docs/THIET-KE-CO-UP.md §4.1, §9).
/// </summary>
public sealed class Board
{
    // One byte a square: 0 empty; otherwise side << 4 | kind | (hidden ? 8 : 0).
    private readonly byte[] _cells;

    private Board(byte[] cells) => _cells = cells;

    public static Board Empty => new(new byte[Squares.Count]);

    /// <summary>The start of every round: the generals face up on e0/e9, every other piece face down on its square.</summary>
    public static Board Opening()
    {
        var cells = new byte[Squares.Count];
        for (var square = 0; square < Squares.Count; square++)
        {
            if (Squares.OriginKind(square) is { } kind)
            {
                cells[square] = Encode(new Piece(Squares.OriginSide(square), kind, kind != PieceKind.General));
            }
        }

        return new Board(cells);
    }

    public Piece? this[int square] => Decode(_cells[square]);

    /// <summary>The encoded squares (what <see cref="Moves"/> reads): 0 empty, otherwise side &lt;&lt; 4 | kind | (face down ? 8 : 0).</summary>
    public ReadOnlySpan<byte> Cells => _cells;

    /// <summary>A copy of the cells, for search code that moves pieces in place.</summary>
    internal byte[] CopyCells() => (byte[])_cells.Clone();

    internal static Board Wrap(byte[] cells) => new(cells);

    /// <summary>This board with one square set (or emptied); for building positions.</summary>
    public Board With(int square, Piece? piece)
    {
        if (piece is { Hidden: true } hidden && (Squares.OriginKind(square) != hidden.Kind || Squares.OriginSide(square) != hidden.Side))
        {
            throw new ArgumentException($"A face-down piece only stands on its own starting square; {hidden} cannot be on {square}.", nameof(piece));
        }

        var cells = CopyCells();
        cells[square] = piece is { } p ? Encode(p) : (byte)0;
        return new Board(cells);
    }

    /// <summary>The square of a side's general.</summary>
    public int General(Side side)
    {
        var wanted = Encode(new Piece(side, PieceKind.General, false));
        for (var square = 0; square < Squares.Count; square++)
        {
            if (_cells[square] == wanted)
            {
                return square;
            }
        }

        throw new InvalidOperationException($"The {side} general is not on the board.");
    }

    /// <summary>This board after a move: the piece leaves <paramref name="from"/>, lands face up as <paramref name="kind"/> on <paramref name="to"/>.</summary>
    public Board Moved(int from, int to, PieceKind kind)
    {
        var piece = this[from] ?? throw new InvalidOperationException($"No piece on {from}.");
        var cells = CopyCells();
        cells[from] = 0;
        cells[to] = Encode(piece with { Kind = kind, Hidden = false });
        return new Board(cells);
    }

    public IEnumerable<(int Square, Piece Piece)> Pieces()
    {
        for (var square = 0; square < Squares.Count; square++)
        {
            if (Decode(_cells[square]) is { } piece)
            {
                yield return (square, piece);
            }
        }
    }

    /// <summary>A key of the position, for telling repeated positions apart (with the side to move added by the caller).</summary>
    public string Key()
    {
        var text = new StringBuilder(Squares.Count);
        foreach (var cell in _cells)
        {
            text.Append((char)('0' + cell));
        }

        return text.ToString();
    }

    internal static byte Encode(Piece piece) => (byte)(((int)piece.Side << 4) | (int)piece.Kind | (piece.Hidden ? 8 : 0));

    internal static Piece? Decode(byte cell) => cell == 0 ? null : new Piece((Side)(cell >> 4), (PieceKind)(cell & 7), (cell & 8) != 0);

    internal static Side SideOf(byte cell) => (Side)(cell >> 4);

    internal static PieceKind KindOf(byte cell) => (PieceKind)(cell & 7);

    internal static bool HiddenOf(byte cell) => (cell & 8) != 0;
}
