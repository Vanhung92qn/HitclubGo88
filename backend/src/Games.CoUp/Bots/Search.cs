namespace Games.CoUp.Bots;

/// <summary>
/// Alpha-beta search over a board, pure and bounded by a number of positions (a node budget — the rules take no clock: the host turns the
/// time a bot may think into nodes). Repetition is not searched (the store refuses a repeat; the director then plays the next move). A
/// face-down piece that moves either stays face down, moving on as its square's kind and worth what its side's unknown kinds are worth on
/// average (the baseline), or turns over as a drawn kind (one determinization of the expert's) — as what it really is only for Siêu cao
/// thủ, the one brain handed the truth (<see cref="SuperExpertBrain"/>).
/// </summary>
internal sealed class Search
{
    public const int Mate = 100_000;

    // Worth, in hundredths of a pawn: a face-up advisor or elephant goes anywhere in Cờ Úp, worth more than in xiangqi.
    private static readonly int[] Worth = [0, 100, 250, 250, 400, 450, 900, 0];

    private const int AcrossRiver = 100;
    private const int FaceUp = 15;
    private const int QuietDepth = 4;
    private const int Delta = 200;

    private readonly byte[] _cells;
    private readonly int[] _general = new int[3];
    private readonly int[] _hiddenWorth;
    private readonly PieceKind[]? _drawn;
    private readonly long _budget;
    private readonly List<int> _targets = new(20);
    private long _nodes;

    /// <param name="hiddenWorth">What a face-down piece of each side is worth (indexed by <see cref="Side"/>) when it stays face down.</param>
    /// <param name="drawn">The kind each face-down piece turns over as, by its square; null to let face-down pieces stay face down.</param>
    public Search(Board board, int[] hiddenWorth, PieceKind[]? drawn, long budget)
    {
        _cells = board.CopyCells();
        _general[(int)Side.Red] = board.General(Side.Red);
        _general[(int)Side.Black] = board.General(Side.Black);
        _hiddenWorth = hiddenWorth;
        _drawn = drawn;
        _budget = budget;
    }

    public long Nodes => _nodes;

    public bool Spent => _nodes >= _budget;

    /// <summary>A side's legal moves, captures first, the bigger taken first.</summary>
    public List<Move> Moves(Side side)
    {
        var moves = new List<Move>(48);
        Generate(side, moves);
        return moves;
    }

    /// <summary>The worth of the position after <paramref name="move"/>, for <paramref name="side"/>, searched <paramref name="depth"/> plies deep.</summary>
    public int Score(Side side, Move move, int depth, int alpha, int beta)
    {
        var undo = Make(move);
        var score = -Negamax(side.Other(), depth - 1, -beta, -alpha, 1);
        Unmake(move, undo);
        return score;
    }

    private int Negamax(Side side, int depth, int alpha, int beta, int ply)
    {
        _nodes++;
        if (depth <= 0)
        {
            return Quiet(side, alpha, beta, ply, QuietDepth);
        }

        var moves = new List<Move>(48);
        Generate(side, moves);
        if (moves.Count == 0)
        {
            return -Mate + ply; // mated or stalemated: both lose (rules images LC3)
        }

        if (Spent)
        {
            return Evaluate(side);
        }

        var best = -Mate;
        foreach (var move in moves)
        {
            var undo = Make(move);
            var score = -Negamax(side.Other(), depth - 1, -beta, -alpha, ply + 1);
            Unmake(move, undo);
            if (score > best)
            {
                best = score;
            }

            if (best > alpha)
            {
                alpha = best;
            }

            if (alpha >= beta)
            {
                break;
            }
        }

        return best;
    }

    // Captures only, until the position is quiet: a search that stops in the middle of an exchange misjudges it.
    private int Quiet(Side side, int alpha, int beta, int ply, int depth)
    {
        _nodes++;
        var stand = Evaluate(side);
        if (stand >= beta || depth == 0 || Spent)
        {
            return stand;
        }

        if (stand > alpha)
        {
            alpha = stand;
        }

        var moves = new List<Move>(16);
        Generate(side, moves, capturesOnly: true);
        foreach (var move in moves)
        {
            // A capture that cannot bring the score up to alpha even taken for nothing is not looked at (delta pruning).
            if (stand + CellWorth(_cells[move.To], move.To) + Delta < alpha)
            {
                continue;
            }

            var undo = Make(move);
            var score = -Quiet(side.Other(), -beta, -alpha, ply + 1, depth - 1);
            Unmake(move, undo);
            if (score >= beta)
            {
                return score;
            }

            if (score > alpha)
            {
                alpha = score;
            }
        }

        return alpha;
    }

    private void Generate(Side side, List<Move> into, bool capturesOnly = false)
    {
        var start = into.Count;
        for (var from = 0; from < Squares.Count; from++)
        {
            var cell = _cells[from];
            if (cell == 0 || Board.SideOf(cell) != side)
            {
                continue;
            }

            _targets.Clear();
            CoUp.Moves.Targets(_cells, from, asMove: true, _targets);
            foreach (var to in _targets)
            {
                if ((!capturesOnly || _cells[to] != 0) && CoUp.Moves.IsSafe(_cells, from, to, side, _general[(int)side]))
                {
                    into.Add(new Move(from, to));
                }
            }
        }

        // The bigger piece taken first, by the smaller piece; quiet moves after, in board order.
        into.Sort(start, into.Count - start, Comparer<Move>.Create((a, b) => Order(b).CompareTo(Order(a))));
    }

    private int Order(Move move)
    {
        var taken = _cells[move.To];
        return taken == 0 ? 0 : 10 * CellWorth(taken, move.To) - CellWorth(_cells[move.From], move.From) + 10_000;
    }

    private (byte Taken, byte Moving) Make(Move move)
    {
        var moving = _cells[move.From];
        var taken = _cells[move.To];
        var landed = moving;
        if (Board.HiddenOf(moving) && _drawn is not null)
        {
            landed = Board.Encode(new Piece(Board.SideOf(moving), _drawn[move.From], false));
        }

        _cells[move.To] = landed;
        _cells[move.From] = 0;
        if (Board.KindOf(moving) == PieceKind.General && !Board.HiddenOf(moving))
        {
            _general[(int)Board.SideOf(moving)] = move.To;
        }

        return (taken, moving);
    }

    private void Unmake(Move move, (byte Taken, byte Moving) undo)
    {
        _cells[move.From] = undo.Moving;
        _cells[move.To] = undo.Taken;
        if (Board.KindOf(undo.Moving) == PieceKind.General && !Board.HiddenOf(undo.Moving))
        {
            _general[(int)Board.SideOf(undo.Moving)] = move.From;
        }
    }

    /// <summary>The material, for the side to move: face-up pieces at their worth (a pawn across the river more), face-down ones at theirs.</summary>
    public int Evaluate(Side side)
    {
        var score = 0;
        for (var square = 0; square < Squares.Count; square++)
        {
            var cell = _cells[square];
            if (cell == 0)
            {
                continue;
            }

            var worth = CellWorth(cell, square) + (Board.HiddenOf(cell) ? 0 : FaceUp);
            score += Board.SideOf(cell) == side ? worth : -worth;
        }

        return score;
    }

    private int CellWorth(byte cell, int square)
    {
        var kind = Board.KindOf(cell);
        if (kind == PieceKind.General)
        {
            return 0;
        }

        if (Board.HiddenOf(cell))
        {
            return _drawn is null ? _hiddenWorth[(int)Board.SideOf(cell)] : Worth[(int)_drawn[square]];
        }

        return Worth[(int)kind] + (kind == PieceKind.Pawn && Squares.AcrossRiver(Board.SideOf(cell), square) ? AcrossRiver : 0);
    }

    /// <summary>What a face-down piece of a side is worth: the average of the kinds still unknown for it.</summary>
    public static int HiddenWorth(IReadOnlyList<int> bag)
    {
        var count = 0;
        var sum = 0;
        for (var kind = 1; kind < bag.Count; kind++)
        {
            count += bag[kind];
            sum += bag[kind] * Worth[kind];
        }

        return count == 0 ? 0 : sum / count;
    }

    public static int WorthOf(PieceKind kind) => Worth[(int)kind];
}
