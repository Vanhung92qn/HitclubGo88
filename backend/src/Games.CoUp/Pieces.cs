namespace Games.CoUp;

/// <summary>
/// The two sides. <see cref="Red"/> is team 1 on the wire: it moves first and holds ranks 0–4 (the client draws team 1 with the red
/// sprites and turns the board for it — docs/HOP-DONG-CO-UP.md §2.2; the rules image: "Người cầm quân Đỏ được quyền đi trước").
/// </summary>
public enum Side : byte
{
    Red = 1,
    Black = 2,
}

/// <summary>The seven kinds, numbered as the client numbers them (<c>Config7993.CHESS_NAME_ID</c>: B 1 … Tg 7).</summary>
public enum PieceKind : byte
{
    Pawn = 1,
    Advisor = 2,
    Elephant = 3,
    Horse = 4,
    Cannon = 5,
    Chariot = 6,
    General = 7,
}

/// <summary>One piece as everybody sees it: its side, the kind it moves as, and whether it is still face down.</summary>
/// <remarks>A face-down piece never left its starting square (it turns over on its first move), so the kind it moves as is the kind
/// of that square (<see cref="Squares.OriginKind"/>); what it really is lives only in the <see cref="Arrangement"/>.</remarks>
public readonly record struct Piece(Side Side, PieceKind Kind, bool Hidden)
{
    /// <summary>The code the client draws: the kind, or 8 for a face-down piece (<c>ChessView</c>: 8 = <c>mat_up</c>).</summary>
    public int Code => Hidden ? Pieces.HiddenCode : (int)Kind;
}

public static class Pieces
{
    /// <summary>A face-down piece on the wire (<c>XiangqiBoard.setupByDatas</c>: 8 means "moves as the kind of its square").</summary>
    public const int HiddenCode = 8;

    /// <summary>Face-down pieces each side starts with: everything but the general.</summary>
    public const int HiddenPerSide = 15;

    public static Side Other(this Side side) => side == Side.Red ? Side.Black : Side.Red;

    /// <summary>How many of a kind each side has (<c>Config7993.MAX_CHESS</c>; the rules image LC1).</summary>
    public static int PerSide(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => 5,
        PieceKind.General => 1,
        _ => 2,
    };

    /// <summary>The letters of the move notation and of the result strings (<c>Config7993.CHESS_NAME_ID</c>; the rules image HD4).</summary>
    public static string Letter(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => "B",
        PieceKind.Advisor => "S",
        PieceKind.Elephant => "T",
        PieceKind.Horse => "M",
        PieceKind.Cannon => "P",
        PieceKind.Chariot => "X",
        PieceKind.General => "Tg",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a piece kind."),
    };

    public static PieceKind FromLetter(string letter) => letter switch
    {
        "B" => PieceKind.Pawn,
        "S" => PieceKind.Advisor,
        "T" => PieceKind.Elephant,
        "M" => PieceKind.Horse,
        "P" => PieceKind.Cannon,
        "X" => PieceKind.Chariot,
        "Tg" => PieceKind.General,
        _ => throw new ArgumentOutOfRangeException(nameof(letter), letter, "Not a piece letter."),
    };
}
