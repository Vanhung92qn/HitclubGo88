namespace Games.CoUp;

/// <summary>
/// What every face-down piece of a round really is, as the one brain allowed to know it receives it: Siêu cao thủ (skill 4; docs/THIET-KE-CO-UP.md
/// §11.1, Q21 — rule 17 passed over on purpose, as the card games' part F). Made from the round's arrangement by the store on the host that
/// drives the bots, only while the admin's levers play; handed to that brain and nothing else — never a frame, a log or a reply. Within
/// <c>Games.CoUp.Bots</c> no other type may take it (BrainTests).
/// </summary>
public sealed class SeatTruth
{
    // The real kind of the piece that starts face down on each square; 0 where nothing starts face down.
    private readonly PieceKind[] _kinds = new PieceKind[Squares.Count];

    private SeatTruth()
    {
    }

    public static SeatTruth Of(Arrangement arrangement)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var truth = new SeatTruth();
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            foreach (var square in Squares.HiddenOrigins(side))
            {
                truth._kinds[square] = arrangement.KindAt(square);
            }
        }

        return truth;
    }

    /// <summary>
    /// The real kind of each face-down piece on <paramref name="board"/>, by its square (a face-down piece never left its starting square);
    /// nothing elsewhere — the shape a search takes as the kinds its face-down pieces turn over as.
    /// </summary>
    internal PieceKind[] KindsOn(Board board)
    {
        ArgumentNullException.ThrowIfNull(board);
        var kinds = new PieceKind[Squares.Count];
        foreach (var (square, piece) in board.Pieces())
        {
            if (piece.Hidden)
            {
                kinds[square] = _kinds[square];
            }
        }

        return kinds;
    }

    /// <summary>Never prints the secret (§9).</summary>
    public override string ToString() => "SeatTruth(hidden)";
}
