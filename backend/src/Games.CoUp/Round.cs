namespace Games.CoUp;

/// <summary>How a round ended; the wire's reason codes are in parentheses (<c>Config7993.REASON</c>).</summary>
public enum EndReason
{
    /// <summary>The side to move is in check and has no legal move (CB).</summary>
    Checkmate = 1,

    /// <summary>The side to move has no legal move without being in check — a loss too in Cờ Úp (EB, the rules image LC2).</summary>
    Stalemate = 2,

    /// <summary>A player gave up (XT).</summary>
    Resign = 3,

    /// <summary>A player's clock ran out (HG).</summary>
    Timeout = 4,

    /// <summary>A player left the match (TB): their login ended mid-round (owner 2026-11-07, Q10).</summary>
    Abandon = 5,

    /// <summary>Both agreed to a draw (CH).</summary>
    AgreedDraw = 6,

    /// <summary>Sixty moves in a row without a capture (H60).</summary>
    NoCaptureDraw = 7,
}

/// <summary>The end of a round: the winner, or null for a draw.</summary>
public sealed record RoundEnd(Side? Winner, EndReason Reason)
{
    public bool IsDraw => Winner is null;
}

/// <summary>The status a move leaves the other side in, as the client draws it (<c>bs</c>: arrow, final-check and stalemate animations).</summary>
public enum MoveStatus
{
    None = 0,
    Check = 1,
    Checkmate = 2,
    Stalemate = 3,
}

/// <summary>Why a move was not played. The repetition refusals have their own wire codes (<c>drs</c> 0043, 0044).</summary>
public enum Refusal
{
    Over = 1,
    NotYourTurn = 2,
    NotYourPiece = 3,
    Illegal = 4,
    PerpetualCheck = 5,
    PerpetualChase = 6,
}

/// <summary>A piece taken: by whom, what it really was, and whether it was still face down when taken.</summary>
public sealed record Capture(int Ply, Side By, PieceKind Kind, bool WasHidden, int Square);

/// <summary>A move as played: what moved (its true kind now that it is face up), what it took, and what it left the other side in.</summary>
public sealed record PlayedMove(
    int Ply,
    Side Side,
    int From,
    int To,
    PieceKind Kind,
    bool Flipped,
    PieceKind? Captured,
    bool CapturedHidden,
    MoveStatus Status,
    RoundEnd? End);

/// <summary>Either the move played or why not.</summary>
public readonly record struct PlayResult(PlayedMove? Played, Refusal? Refused)
{
    public bool Accepted => Played is not null;
}

/// <summary>
/// One round of Cờ Úp (docs/THIET-KE-CO-UP.md §4): the public board, whose turn, the captures, and the repetition records. Red moves
/// first. The <see cref="Arrangement"/> is passed in for each move and never kept — a round can be rebuilt from the arrangement and
/// its moves (<see cref="Replay"/>), which is how the store reads one back.
/// </summary>
public sealed class Round
{
    /// <summary>Moves in a row without a capture that end the round in a draw (60 — each side 30, the rules image LC3).</summary>
    public const int NoCaptureLimit = 60;

    /// <summary>A side may offer a draw once it has lost this many pieces (the rules image LC3).</summary>
    public const int DrawOfferAfterLosses = 5;

    /// <summary>The checking move that would repeat a position for the third time in a run of checks is refused (the rules image LC2).</summary>
    public const int CheckRepeats = 3;

    /// <summary>A piece may be chased for at most six moves in a row; the seventh chasing move is refused (the rules image LC2).</summary>
    public const int ChaseLimit = 6;

    private readonly List<Capture> _captures = [];

    // Which piece stands where: the square it started on (a piece's identity for the chase rule), or -1.
    private readonly int[] _ids = new int[Squares.Count];

    // Per side: the positions its current run of checking moves produced, and how many moves in a row it has chased each enemy piece.
    private readonly Dictionary<Side, List<string>> _checkRun = new() { [Side.Red] = [], [Side.Black] = [] };
    private readonly Dictionary<Side, Dictionary<int, int>> _chases = new() { [Side.Red] = [], [Side.Black] = [] };

    private Round(Board board, Side toMove)
    {
        Board = board;
        ToMove = toMove;
        for (var square = 0; square < Squares.Count; square++)
        {
            _ids[square] = Board[square] is null ? -1 : square;
        }
    }

    public Board Board { get; private set; }

    public Side ToMove { get; private set; } = Side.Red;

    /// <summary>Moves played so far.</summary>
    public int Ply { get; private set; }

    /// <summary>The ply of the last capture (0 before any).</summary>
    public int LastCapturePly { get; private set; }

    public IReadOnlyList<Capture> Captures => _captures;

    public RoundEnd? End { get; private set; }

    public static Round Start() => new(Board.Opening(), Side.Red);

    /// <summary>A round from a position with no history (no captures, no repetition records) — for tests and for a bot's search.</summary>
    public static Round At(Board board, Side toMove)
    {
        ArgumentNullException.ThrowIfNull(board);
        _ = board.General(Side.Red);
        _ = board.General(Side.Black);
        return new Round(board, toMove);
    }

    /// <summary>Rebuilds a round from its arrangement and its moves; a stored move that no longer plays is a corrupted round.</summary>
    public static Round Replay(Arrangement truth, IEnumerable<Move> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        var round = Start();
        foreach (var move in moves)
        {
            var result = round.Play(round.ToMove, move, truth);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"Stored move {move} at ply {round.Ply + 1} does not play: {result.Refused}.");
            }
        }

        return round;
    }

    /// <summary>How many pieces <paramref name="side"/> has lost.</summary>
    public int Lost(Side side) => _captures.Count(capture => capture.By != side);

    /// <summary>Whether <paramref name="side"/> may offer a draw now (it has lost five pieces and has not offered yet — the offer count is the table's).</summary>
    public bool MayOfferDraw(Side side, bool alreadyOffered) => End is null && !alreadyOffered && Lost(side) >= DrawOfferAfterLosses;

    /// <summary>Plays a move for <paramref name="side"/>, turning a face-down piece over with the arrangement.</summary>
    public PlayResult Play(Side side, Move move, Arrangement truth)
    {
        ArgumentNullException.ThrowIfNull(truth);
        if (End is not null)
        {
            return new PlayResult(null, Refusal.Over);
        }

        if (side != ToMove)
        {
            return new PlayResult(null, Refusal.NotYourTurn);
        }

        if (move.From is < 0 or >= Squares.Count || Board[move.From] is not { } piece || piece.Side != side)
        {
            return new PlayResult(null, Refusal.NotYourPiece);
        }

        if (!Moves.IsLegal(Board, move, side))
        {
            return new PlayResult(null, Refusal.Illegal);
        }

        var outcome = Evaluate(side, move, truth);
        if (outcome.Refused is { } refused && Moves.Legal(Board, side).Any(other => other != move && Evaluate(side, other, truth).Refused is null))
        {
            return new PlayResult(null, refused);
        }

        // Refused only when another move is allowed: the repetition rules must never turn into a false stalemate (§4.4).
        return new PlayResult(Apply(side, move, outcome), null);
    }

    public void Resign(Side side) => Finish(new RoundEnd(side.Other(), EndReason.Resign));

    public void TimeOut(Side side) => Finish(new RoundEnd(side.Other(), EndReason.Timeout));

    public void Abandon(Side side) => Finish(new RoundEnd(side.Other(), EndReason.Abandon));

    public void AgreeDraw() => Finish(new RoundEnd(null, EndReason.AgreedDraw));

    private void Finish(RoundEnd end)
    {
        if (End is not null)
        {
            throw new InvalidOperationException($"The round is already over ({End}).");
        }

        End = end;
    }

    private Outcome Evaluate(Side side, Move move, Arrangement truth)
    {
        var piece = Board[move.From]!.Value;
        var kind = piece.Hidden ? truth.KindAt(move.From) : piece.Kind;
        var taken = Board[move.To];
        PieceKind? captured = taken is { } t ? (t.Hidden ? truth.KindAt(move.To) : t.Kind) : null;
        var after = Board.Moved(move.From, move.To, kind);
        var other = side.Other();
        var hasMove = Moves.HasLegalMove(after, other);
        var inCheck = Moves.InCheck(after, other);
        var status = hasMove ? (inCheck ? MoveStatus.Check : MoveStatus.None) : (inCheck ? MoveStatus.Checkmate : MoveStatus.Stalemate);
        var key = after.Key();
        var chases = Chased(after, move.To, side);

        Refusal? refused = null;
        if (hasMove && !piece.Hidden)
        {
            // A move that mates or stalemates is never refused; otherwise the third repeat of a checking position, or the seventh
            // move in a row chasing the same piece, is (§4.4; owner 2026-11-07: the moved piece must be the one doing the chasing).
            // 🔴 A move that turns a piece over is never refused: what it chases or checks depends on what the piece really is, and
            // a refusal leaves it face down — the answer would tell its kind to its owner without the move (review 2026-11-07, H1;
            // §9). Nor can it repeat a position: its starting square was never empty before. Played, it counts like any move, the
            // piece then known; the escape below asks every other move, a turn-over always allowed, so its answer does not depend on
            // the face-down pieces either.
            if (status == MoveStatus.Check && _checkRun[side].Count(seen => seen == key) >= CheckRepeats - 1)
            {
                refused = Refusal.PerpetualCheck;
            }
            else if (chases.Values.Any(count => count > ChaseLimit))
            {
                refused = Refusal.PerpetualChase;
            }
        }

        return new Outcome(kind, piece.Hidden, captured, taken is { Hidden: true }, after, status, hasMove, key, chases, refused);
    }

    // The enemy pieces (not the general) the piece that just moved could now legally take, each with the length of the chase.
    private Dictionary<int, int> Chased(Board after, int mover, Side side)
    {
        var counts = new Dictionary<int, int>();
        foreach (var target in Moves.LegalTargets(after, mover))
        {
            var cell = after.Cells[target];
            if (cell == 0 || Board.SideOf(cell) == side || Board.KindOf(cell) == PieceKind.General)
            {
                continue;
            }

            // Enemy pieces did not move this turn, so the identities before the move still name them.
            var id = _ids[target];
            counts[id] = _chases[side].GetValueOrDefault(id) + 1;
        }

        return counts;
    }

    private PlayedMove Apply(Side side, Move move, Outcome outcome)
    {
        Board = outcome.After;
        Ply++;
        if (outcome.Captured is { } captured)
        {
            LastCapturePly = Ply;
            _captures.Add(new Capture(Ply, side, captured, outcome.CapturedHidden, move.To));
        }

        _ids[move.To] = _ids[move.From];
        _ids[move.From] = -1;

        if (outcome.Status == MoveStatus.Check)
        {
            _checkRun[side].Add(outcome.Key);
        }
        else
        {
            _checkRun[side].Clear();
        }

        _chases[side] = outcome.Chases;
        ToMove = side.Other();

        if (!outcome.OtherHasMove)
        {
            End = new RoundEnd(side, outcome.Status == MoveStatus.Checkmate ? EndReason.Checkmate : EndReason.Stalemate);
        }
        else if (Ply - LastCapturePly >= NoCaptureLimit)
        {
            End = new RoundEnd(null, EndReason.NoCaptureDraw);
        }

        return new PlayedMove(Ply, side, move.From, move.To, outcome.Kind, outcome.Flipped, outcome.Captured, outcome.CapturedHidden,
            outcome.Status, End);
    }

    private sealed record Outcome(
        PieceKind Kind,
        bool Flipped,
        PieceKind? Captured,
        bool CapturedHidden,
        Board After,
        MoveStatus Status,
        bool OtherHasMove,
        string Key,
        Dictionary<int, int> Chases,
        Refusal? Refused);
}
