namespace Games.CoUp;

/// <summary>
/// The 90 points, numbered as on the wire: <c>file + 9 × rank</c>, rank 0..9, file 0..8 (<c>XiangqiBoard</c>'s index; the move
/// requests and the board string use it as is). Red's back rank is rank 0; Black's is rank 9.
/// </summary>
public static class Squares
{
    public const int Count = 90;
    public const int Files = 9;
    public const int Ranks = 10;

    // The client's default layout (XiangqiBoard.ts:16, array "a"), the kind each starting square holds.
    private static readonly byte[] Layout =
    [
        6, 4, 3, 2, 7, 2, 3, 4, 6,
        0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 5, 0, 0, 0, 0, 0, 5, 0,
        1, 0, 1, 0, 1, 0, 1, 0, 1,
        0, 0, 0, 0, 0, 0, 0, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0,
        1, 0, 1, 0, 1, 0, 1, 0, 1,
        0, 5, 0, 0, 0, 0, 0, 5, 0,
        0, 0, 0, 0, 0, 0, 0, 0, 0,
        6, 4, 3, 2, 7, 2, 3, 4, 6,
    ];

    private static readonly int[] RedHidden = Origins(Side.Red);
    private static readonly int[] BlackHidden = Origins(Side.Black);

    public static int Rank(int square) => square / Files;

    public static int File(int square) => square % Files;

    public static int At(int rank, int file) => file + Files * rank;

    public static bool OnBoard(int rank, int file) => rank is >= 0 and < Ranks && file is >= 0 and < Files;

    /// <summary>The kind a starting square holds, or null for a square nothing starts on.</summary>
    public static PieceKind? OriginKind(int square) => Layout[square] == 0 ? null : (PieceKind)Layout[square];

    /// <summary>The side a starting square belongs to.</summary>
    public static Side OriginSide(int square) => Rank(square) <= 4 ? Side.Red : Side.Black;

    /// <summary>Where each side's general starts: e0 (4) and e9 (85).</summary>
    public static int GeneralOrigin(Side side) => side == Side.Red ? 4 : 85;

    /// <summary>The 15 squares a side's face-down pieces start on, in index order — the order the <see cref="Arrangement"/> lists them.</summary>
    public static IReadOnlyList<int> HiddenOrigins(Side side) => side == Side.Red ? RedHidden : BlackHidden;

    /// <summary>A side's palace: files 3–5, ranks 0–2 (Red) or 7–9 (Black) (<c>XiangqiBoard</c> array "n").</summary>
    public static bool InPalace(Side side, int square)
    {
        var rank = Rank(square);
        var file = File(square);
        return file is >= 3 and <= 5 && (side == Side.Red ? rank <= 2 : rank >= 7);
    }

    /// <summary>Whether a square is across the river for a side — where its pawns may step sideways (<c>XiangqiBoard</c> array "o").</summary>
    public static bool AcrossRiver(Side side, int square) => side == Side.Red ? Rank(square) >= 5 : Rank(square) <= 4;

    /// <summary>The rank step "forward" for a side: towards the other side's back rank.</summary>
    public static int Forward(Side side) => side == Side.Red ? 1 : -1;

    private static int[] Origins(Side side)
    {
        var squares = new List<int>(Pieces.HiddenPerSide);
        for (var square = 0; square < Count; square++)
        {
            if (Layout[square] != 0 && Layout[square] != (byte)PieceKind.General && OriginSide(square) == side)
            {
                squares.Add(square);
            }
        }

        return [.. squares];
    }
}
