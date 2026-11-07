namespace Games.CoUp.Bots;

/// <summary>A piece taken, as the seat that looks knows it: its kind, or null when it was taken face down from this seat (Q2).</summary>
public readonly record struct SeenCapture(Side By, PieceKind? Kind);

/// <summary>
/// What a seat knows when it is to move — and nothing else (CLAUDE.md rule 17; docs/THIET-KE-CO-UP.md §10): the board as both players see
/// it (face-down pieces move as the kind of their starting square), its side, and the pieces taken as its own screen shows them — the
/// kind of every piece it took, the kind of its own pieces the other side took face up, never the kind of its own piece the other side took
/// face down. There is no arrangement here, and no way to put one in: a brain cannot read what nobody may know.
/// </summary>
public sealed class SeatSight
{
    private static readonly PieceKind[] Kinds =
        [PieceKind.Pawn, PieceKind.Advisor, PieceKind.Elephant, PieceKind.Horse, PieceKind.Cannon, PieceKind.Chariot];

    private readonly int[][] _bag = new int[3][];
    private readonly int[] _unknownTaken = new int[3];

    private SeatSight(Board board, Side me, IReadOnlyList<SeenCapture> captures)
    {
        Board = board;
        Me = me;
        Captures = captures;
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            var bag = new int[8];
            foreach (var kind in Kinds)
            {
                bag[(int)kind] = Pieces.PerSide(kind);
            }

            foreach (var (_, piece) in board.Pieces())
            {
                if (piece.Side == side && !piece.Hidden && piece.Kind != PieceKind.General)
                {
                    bag[(int)piece.Kind]--;
                }
            }

            foreach (var capture in captures)
            {
                if (capture.By != side)
                {
                    if (capture.Kind is { } kind)
                    {
                        bag[(int)kind]--;
                    }
                    else
                    {
                        _unknownTaken[(int)side]++;
                    }
                }
            }

            if (bag.Any(count => count < 0))
            {
                throw new ArgumentException($"What the seat sees of {side} has more of a kind than a side holds.", nameof(captures));
            }

            var slots = board.Pieces().Count(p => p.Piece.Side == side && p.Piece.Hidden) + _unknownTaken[(int)side];
            if (bag.Sum() != slots)
            {
                throw new ArgumentException($"What the seat sees of {side} does not add up: {bag.Sum()} kinds unaccounted for, {slots} pieces unknown.",
                    nameof(captures));
            }

            _bag[(int)side] = bag;
        }
    }

    /// <summary>The board as both players see it.</summary>
    public Board Board { get; }

    /// <summary>The side of the seat that looks — the side to move.</summary>
    public Side Me { get; }

    /// <summary>The pieces taken so far, as this seat's screen shows them.</summary>
    public IReadOnlyList<SeenCapture> Captures { get; }

    /// <summary>
    /// The sight of the seat on <paramref name="me"/>'s side from the captures of the round: the seat knows the kind of every piece it took;
    /// of its own pieces, those taken face up — one taken face down is shown to it face down until the round is over (Q2).
    /// </summary>
    public static SeatSight Of(Board board, Side me, IEnumerable<Capture> captures)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(captures);
        return new SeatSight(board, me, [.. captures.Select(c => new SeenCapture(c.By, c.By == me || !c.WasHidden ? c.Kind : null))]);
    }

    /// <summary>The sight from what the seat's screen shows (the kind of a piece it never saw already left out).</summary>
    public static SeatSight Of(Board board, Side me, IReadOnlyList<SeenCapture> captures)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(captures);
        return new SeatSight(board, me, captures);
    }

    /// <summary>
    /// How many of each kind of <paramref name="side"/>'s are still unknown to the seat — the kinds its face-down pieces on the board and
    /// its pieces taken unseen share among them (indexed by <see cref="PieceKind"/>).
    /// </summary>
    public IReadOnlyList<int> Bag(Side side) => _bag[(int)side];

    /// <summary>How many of <paramref name="side"/>'s pieces were taken without the seat seeing their kind.</summary>
    public int UnknownTaken(Side side) => _unknownTaken[(int)side];
}
