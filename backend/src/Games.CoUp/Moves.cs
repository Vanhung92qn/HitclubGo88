namespace Games.CoUp;

/// <summary>One move: the piece on <see cref="From"/> goes to <see cref="To"/> (indices 0..89, as the client sends them).</summary>
public readonly record struct Move(int From, int To);

/// <summary>
/// Move generation exactly as the client computes it (<c>XiangqiBoard.ts</c>, docs/HOP-DONG-CO-UP.md §2.3): the client shows these
/// moves as suggestions and plays them on its board before sending, so a move it allows and the server refuses — or the other way
/// round — is a broken game. A face-down piece moves as the kind of its square; a face-down advisor stays in its palace; a face-up
/// advisor or elephant goes anywhere; a move is legal when afterwards the own general is not attacked and does not face the other.
/// The client's code is the oracle of the differential test (tools/coup_diff, docs/THIET-KE-CO-UP.md §13.2).
/// </summary>
public static class Moves
{
    private static readonly (int Rank, int File)[] Orthogonal = [(0, -1), (0, 1), (1, 0), (-1, 0)];
    private static readonly (int Rank, int File)[] Diagonal = [(-1, 1), (-1, -1), (1, -1), (1, 1)];
    private static readonly (int Rank, int File)[] ElephantSteps = [(-2, -2), (-2, 2), (2, -2), (2, 2)];

    // A horse's eight jumps and the leg each one needs empty (XiangqiBoard._checkStopMa).
    private static readonly (int Rank, int File, int LegRank, int LegFile)[] HorseJumps =
    [
        (-1, 2, 0, 1), (-1, -2, 0, -1), (-2, 1, -1, 0), (-2, -1, -1, 0),
        (1, -2, 0, -1), (1, 2, 0, 1), (2, -1, 1, 0), (2, 1, 1, 0),
    ];

    /// <summary>
    /// Where the piece on <paramref name="from"/> may go, before the general's safety is checked (<c>getMoveGeneration(i, false, e)</c>).
    /// <paramref name="asMove"/> is the client's third argument: true when the player picks the piece, which keeps a face-down advisor
    /// in its palace; false when the client looks for attacks on a general.
    /// </summary>
    public static void Targets(ReadOnlySpan<byte> cells, int from, bool asMove, List<int> into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var cell = cells[from];
        if (cell == 0)
        {
            return;
        }

        var side = Board.SideOf(cell);
        var rank = Squares.Rank(from);
        var file = Squares.File(from);
        switch (Board.KindOf(cell))
        {
            case PieceKind.Pawn:
                Step(cells, side, rank + Squares.Forward(side), file, into);
                if (Squares.AcrossRiver(side, from))
                {
                    Step(cells, side, rank, file - 1, into);
                    Step(cells, side, rank, file + 1, into);
                }

                break;

            case PieceKind.Advisor:
                foreach (var (dr, df) in Diagonal)
                {
                    if (Squares.OnBoard(rank + dr, file + df)
                        && !(asMove && Board.HiddenOf(cell) && !Squares.InPalace(side, Squares.At(rank + dr, file + df))))
                    {
                        Step(cells, side, rank + dr, file + df, into);
                    }
                }

                break;

            case PieceKind.Elephant:
                foreach (var (dr, df) in ElephantSteps)
                {
                    if (Squares.OnBoard(rank + dr, file + df) && cells[Squares.At(rank + dr / 2, file + df / 2)] == 0)
                    {
                        Step(cells, side, rank + dr, file + df, into);
                    }
                }

                break;

            case PieceKind.Horse:
                foreach (var (dr, df, lr, lf) in HorseJumps)
                {
                    if (Squares.OnBoard(rank + dr, file + df) && cells[Squares.At(rank + lr, file + lf)] == 0)
                    {
                        Step(cells, side, rank + dr, file + df, into);
                    }
                }

                break;

            case PieceKind.Cannon:
                foreach (var (dr, df) in Orthogonal)
                {
                    var screened = false;
                    for (int r = rank + dr, f = file + df; Squares.OnBoard(r, f); r += dr, f += df)
                    {
                        var there = cells[Squares.At(r, f)];
                        if (!screened)
                        {
                            if (there == 0)
                            {
                                into.Add(Squares.At(r, f));
                            }
                            else
                            {
                                screened = true;
                            }
                        }
                        else if (there != 0)
                        {
                            if (Board.SideOf(there) != side)
                            {
                                into.Add(Squares.At(r, f));
                            }

                            break;
                        }
                    }
                }

                break;

            case PieceKind.Chariot:
                foreach (var (dr, df) in Orthogonal)
                {
                    for (int r = rank + dr, f = file + df; Squares.OnBoard(r, f); r += dr, f += df)
                    {
                        var there = cells[Squares.At(r, f)];
                        if (there == 0)
                        {
                            into.Add(Squares.At(r, f));
                            continue;
                        }

                        if (Board.SideOf(there) != side)
                        {
                            into.Add(Squares.At(r, f));
                        }

                        break;
                    }
                }

                break;

            case PieceKind.General:
                foreach (var (dr, df) in Orthogonal)
                {
                    if (!Squares.OnBoard(rank + dr, file + df))
                    {
                        continue;
                    }

                    var to = Squares.At(rank + dr, file + df);
                    // The client filters a general's steps by its palace, then drops those that would face the other general looking
                    // forward from the target on the board as it is (the general still on its square), then allies (_getTuongMoves).
                    if (Squares.InPalace(side, to) && !FacesGeneral(cells, to, side))
                    {
                        Step(cells, side, rank + dr, file + df, into);
                    }
                }

                break;
        }
    }

    /// <summary>A side's legal moves (<c>getMoveGeneration(i, true, isHidden)</c> for each of its pieces).</summary>
    public static List<Move> Legal(Board board, Side side)
    {
        ArgumentNullException.ThrowIfNull(board);
        var cells = board.CopyCells();
        var moves = new List<Move>(64);
        var targets = new List<int>(20);
        var general = board.General(side);
        for (var from = 0; from < Squares.Count; from++)
        {
            if (cells[from] == 0 || Board.SideOf(cells[from]) != side)
            {
                continue;
            }

            targets.Clear();
            Targets(cells, from, asMove: true, targets);
            foreach (var to in targets)
            {
                if (IsSafe(cells, from, to, side, general))
                {
                    moves.Add(new Move(from, to));
                }
            }
        }

        return moves;
    }

    /// <summary>The legal targets of the piece on <paramref name="from"/> (what the client shows when that piece is picked).</summary>
    public static List<int> LegalTargets(Board board, int from)
    {
        ArgumentNullException.ThrowIfNull(board);
        var result = new List<int>();
        if (board[from] is not { } piece)
        {
            return result;
        }

        var cells = board.CopyCells();
        var targets = new List<int>(20);
        Targets(cells, from, asMove: true, targets);
        var general = board.General(piece.Side);
        foreach (var to in targets)
        {
            if (IsSafe(cells, from, to, piece.Side, general))
            {
                result.Add(to);
            }
        }

        return result;
    }

    public static bool IsLegal(Board board, Move move, Side side)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board[move.From] is not { } piece || piece.Side != side || move.To is < 0 or >= Squares.Count)
        {
            return false;
        }

        return LegalTargets(board, move.From).Contains(move.To);
    }

    public static bool HasLegalMove(Board board, Side side)
    {
        ArgumentNullException.ThrowIfNull(board);
        var cells = board.CopyCells();
        var targets = new List<int>(20);
        var general = board.General(side);
        for (var from = 0; from < Squares.Count; from++)
        {
            if (cells[from] == 0 || Board.SideOf(cells[from]) != side)
            {
                continue;
            }

            targets.Clear();
            Targets(cells, from, asMove: true, targets);
            foreach (var to in targets)
            {
                if (IsSafe(cells, from, to, side, general))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether a side's general is attacked (<c>isCheckTheKing</c>).</summary>
    public static bool InCheck(Board board, Side side)
    {
        ArgumentNullException.ThrowIfNull(board);
        return IsAttacked(board.Cells, board.General(side), side.Other());
    }

    /// <summary>Whether a piece of <paramref name="by"/> could take whatever of the other side stands on <paramref name="square"/>.</summary>
    public static bool IsAttacked(ReadOnlySpan<byte> cells, int square, Side by)
    {
        for (var from = 0; from < Squares.Count; from++)
        {
            if (cells[from] != 0 && Board.SideOf(cells[from]) == by && Attacks(cells, from, square))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the piece on <paramref name="from"/> could take a piece of the other side standing on <paramref name="target"/> —
    /// the same as "<paramref name="target"/> is among its targets" when an enemy stands there (<c>getMoveGeneration(i, false)</c>).
    /// </summary>
    public static bool Attacks(ReadOnlySpan<byte> cells, int from, int target)
    {
        var cell = cells[from];
        if (cell == 0 || from == target)
        {
            return false;
        }

        var side = Board.SideOf(cell);
        if (cells[target] != 0 && Board.SideOf(cells[target]) == side)
        {
            return false;
        }

        var rank = Squares.Rank(from);
        var file = Squares.File(from);
        var dr = Squares.Rank(target) - rank;
        var df = Squares.File(target) - file;
        switch (Board.KindOf(cell))
        {
            case PieceKind.Pawn:
                return (df == 0 && dr == Squares.Forward(side))
                       || (dr == 0 && Math.Abs(df) == 1 && Squares.AcrossRiver(side, from));

            case PieceKind.Advisor:
                return Math.Abs(dr) == 1 && Math.Abs(df) == 1;

            case PieceKind.Elephant:
                return Math.Abs(dr) == 2 && Math.Abs(df) == 2 && cells[Squares.At(rank + dr / 2, file + df / 2)] == 0;

            case PieceKind.Horse:
                foreach (var (hr, hf, lr, lf) in HorseJumps)
                {
                    if (hr == dr && hf == df)
                    {
                        return cells[Squares.At(rank + lr, file + lf)] == 0;
                    }
                }

                return false;

            case PieceKind.Chariot:
                return (dr == 0 || df == 0) && Between(cells, from, target) == 0;

            case PieceKind.Cannon:
                return (dr == 0 || df == 0) && Between(cells, from, target) == 1;

            case PieceKind.General:
                return Math.Abs(dr) + Math.Abs(df) == 1 && Squares.InPalace(side, target) && !FacesGeneral(cells, target, side);

            default:
                return false;
        }
    }

    /// <summary>
    /// Whether, looking forward from <paramref name="square"/> along its file, the first piece is the other side's general
    /// (<c>_isFaceToOtherKing</c>: generals may not face each other with nothing between).
    /// </summary>
    public static bool FacesGeneral(ReadOnlySpan<byte> cells, int square, Side side)
    {
        var file = Squares.File(square);
        var step = Squares.Forward(side);
        for (var rank = Squares.Rank(square) + step; rank is >= 0 and < Squares.Ranks; rank += step)
        {
            var cell = cells[Squares.At(rank, file)];
            if (cell != 0)
            {
                return Board.KindOf(cell) == PieceKind.General && Board.SideOf(cell) != side;
            }
        }

        return false;
    }

    // The piece moves (keeping the kind it shows: the client's temporary board does not turn it over), then the own general must be
    // neither attacked nor facing the other (_filterForSafeKing). Identity does not matter here: any piece blocks a line the same.
    internal static bool IsSafe(byte[] cells, int from, int to, Side side, int general)
    {
        var moving = cells[from];
        var taken = cells[to];
        cells[to] = moving;
        cells[from] = 0;
        var own = Board.KindOf(moving) == PieceKind.General ? to : general;
        var safe = !IsAttacked(cells, own, side.Other()) && !FacesGeneral(cells, own, side);
        cells[from] = moving;
        cells[to] = taken;
        return safe;
    }

    private static void Step(ReadOnlySpan<byte> cells, Side side, int rank, int file, List<int> into)
    {
        if (!Squares.OnBoard(rank, file))
        {
            return;
        }

        var there = cells[Squares.At(rank, file)];
        if (there == 0 || Board.SideOf(there) != side)
        {
            into.Add(Squares.At(rank, file));
        }
    }

    private static int Between(ReadOnlySpan<byte> cells, int from, int to)
    {
        var dr = Math.Sign(Squares.Rank(to) - Squares.Rank(from));
        var df = Math.Sign(Squares.File(to) - Squares.File(from));
        var count = 0;
        for (int r = Squares.Rank(from) + dr, f = Squares.File(from) + df; Squares.At(r, f) != to; r += dr, f += df)
        {
            if (cells[Squares.At(r, f)] != 0)
            {
                count++;
            }
        }

        return count;
    }
}
