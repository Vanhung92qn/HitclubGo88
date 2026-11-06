namespace Games.CoUp.Bots;

/// <summary>
/// A bot's mind for Cờ Úp (docs/THIET-KE-CO-UP.md §10): given what its seat knows, every legal move, the one it would play first. The
/// director plays them in that order — the store refuses a move that repeats a check or a chase (§4.4), and the next is played instead.
/// </summary>
public interface ICoUpBrain
{
    IReadOnlyList<Move> Rank(SeatSight sight, IRandomSource random);
}

/// <summary>The skill of a bot: Mới tập, Mốc, Cao thủ (the card bots' three, CardBotSettings.Skill 1 · 2 · 3).</summary>
public enum BrainSkill
{
    Novice = 1,
    Baseline = 2,
    Expert = 3,
}

public static class Brains
{
    /// <summary>The brain of a skill with its default effort.</summary>
    public static ICoUpBrain Of(BrainSkill skill) => skill switch
    {
        BrainSkill.Novice => new NoviceBrain(),
        BrainSkill.Baseline => new BaselineBrain(),
        BrainSkill.Expert => new ExpertBrain(),
        _ => throw new ArgumentOutOfRangeException(nameof(skill), skill, "A Cờ Úp brain is 1, 2 or 3."),
    };

    internal static int[] HiddenWorth(SeatSight sight)
    {
        var worth = new int[3];
        worth[(int)Side.Red] = Search.HiddenWorth(sight.Bag(Side.Red));
        worth[(int)Side.Black] = Search.HiddenWorth(sight.Bag(Side.Black));
        return worth;
    }

    /// <summary>The moves in a random order — so that, among moves the search cannot tell apart, the bot does not always play the first.</summary>
    internal static List<T> Shuffled<T>(IEnumerable<T> items, IRandomSource random)
    {
        var list = items.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}

/// <summary>
/// Mới tập: a legal move at random — but a capture it can see is safe (the piece taken worth at least the taker, or nobody can take back)
/// two times in three.
/// </summary>
public sealed class NoviceBrain : ICoUpBrain
{
    public IReadOnlyList<Move> Rank(SeatSight sight, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(random);
        var moves = Brains.Shuffled(Moves.Legal(sight.Board, sight.Me), random);
        var hidden = Brains.HiddenWorth(sight);
        var safe = moves.Where(m => sight.Board[m.To] is { } taken
                                    && (WorthOf(taken, hidden) >= WorthOf(sight.Board[m.From]!.Value, hidden)
                                        || !Moves.IsAttacked(sight.Board.Moved(m.From, m.To, sight.Board[m.From]!.Value.Kind).Cells, m.To, sight.Me.Other())))
            .ToList();
        if (safe.Count > 0 && random.NextBelow(3) < 2)
        {
            return [.. safe, .. moves.Except(safe)];
        }

        return moves;
    }

    private static int WorthOf(Piece piece, int[] hidden) =>
        piece.Kind == PieceKind.General ? Search.Mate : piece.Hidden ? hidden[(int)piece.Side] : Search.WorthOf(piece.Kind);
}

/// <summary>
/// Mốc: alpha-beta, deeper and deeper while its node budget lasts, then the captures to a quiet position. A face-down piece is worth what
/// the kinds still unknown for its side are worth on average; one that moves in the search stays face down — the search never guesses what
/// it is. Among moves within a few hundredths of a pawn of the best, it picks at random.
/// </summary>
public sealed class BaselineBrain(long nodes = BaselineBrain.DefaultNodes, int maxDepth = BaselineBrain.DefaultMaxDepth) : ICoUpBrain
{
    /// <summary>The positions one decision may search: about a quarter of a second on the VPS (measured at C2).</summary>
    public const long DefaultNodes = 60_000;

    public const int DefaultMaxDepth = 6;

    // Moves this close to the best are played as often as it.
    private const int Tie = 8;

    public IReadOnlyList<Move> Rank(SeatSight sight, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(random);
        var search = new Search(sight.Board, Brains.HiddenWorth(sight), null, nodes);
        var moves = Brains.Shuffled(search.Moves(sight.Me), random);
        return Deepening(search, sight.Me, moves, maxDepth, random);
    }

    /// <summary>The moves ranked by iterative deepening: each finished depth orders the next; a depth the budget cut short is not used.</summary>
    internal static IReadOnlyList<Move> Deepening(Search search, Side me, List<Move> moves, int maxDepth, IRandomSource random)
    {
        if (moves.Count <= 1)
        {
            return moves;
        }

        var ranked = moves.Select(m => (Move: m, Score: 0)).ToList();
        for (var depth = 1; depth <= maxDepth; depth++)
        {
            var scored = new List<(Move Move, int Score)>(ranked.Count);
            var alpha = -Search.Mate - 1;
            foreach (var (move, _) in ranked)
            {
                // The best so far is searched in full; the others only to tell whether they come within Tie of it. A move that does
                // not returns at most the window's floor — one below best - Tie, so that no such bound passes for a move as good.
                var score = search.Score(me, move, depth, alpha - Tie - 1, Search.Mate + 1);
                scored.Add((move, score));
                alpha = Math.Max(alpha, score);
                if (search.Spent && depth > 1)
                {
                    break;
                }
            }

            // A deeper ranking the budget cut short is not used; the first is always finished (past the budget, a move is only judged
            // as it stands) — without it the bot would play at random.
            if (scored.Count < ranked.Count)
            {
                break;
            }

            ranked = [.. scored.OrderByDescending(s => s.Score)];
            if (search.Spent || ranked[0].Score >= Search.Mate - 100)
            {
                break;
            }
        }

        var best = ranked[0].Score;
        var close = ranked.TakeWhile(s => s.Score >= best - Tie).Select(s => s.Move).ToList();
        var pick = close[random.NextBelow(close.Count)];
        return [pick, .. ranked.Select(s => s.Move).Where(m => m != pick)];
    }
}

/// <summary>
/// Cao thủ: what the face-down pieces may be, drawn again and again from what its seat knows (each side's unknown kinds shared at random
/// among its face-down pieces), the best moves of Mốc searched on each draw with every piece turning over as drawn, and the move with the
/// best average played — it weighs what a turn-over may bring without ever knowing it.
/// </summary>
public sealed class ExpertBrain(int draws = ExpertBrain.DefaultDraws, int candidates = ExpertBrain.DefaultCandidates, long nodes = ExpertBrain.DefaultNodes)
    : ICoUpBrain
{
    public const int DefaultDraws = 8;

    public const int DefaultCandidates = 6;

    /// <summary>The positions the whole decision may search, Mốc's ranking included.</summary>
    public const long DefaultNodes = 240_000;

    private const int Depth = 3;

    public IReadOnlyList<Move> Rank(SeatSight sight, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(random);
        var first = new BaselineBrain(nodes / 4).Rank(sight, random);
        if (first.Count <= 1)
        {
            return first;
        }

        var weighed = first.Take(candidates).ToList();
        var totals = new long[weighed.Count];
        var perDraw = nodes * 3 / 4 / draws;
        for (var draw = 0; draw < draws; draw++)
        {
            var drawn = Draw(sight, random);
            var search = new Search(sight.Board, Brains.HiddenWorth(sight), drawn, perDraw);
            for (var i = 0; i < weighed.Count; i++)
            {
                totals[i] += search.Score(sight.Me, weighed[i], Depth, -Search.Mate - 1, Search.Mate + 1);
            }
        }

        // Mốc's first wins a tie: the draws must agree that another is better.
        var bestIndex = 0;
        for (var i = 1; i < weighed.Count; i++)
        {
            if (totals[i] > totals[bestIndex])
            {
                bestIndex = i;
            }
        }

        var best = weighed[bestIndex];
        return [best, .. first.Where(m => m != best)];
    }

    /// <summary>One draw of what the face-down pieces are: each side's unknown kinds shared at random among its face-down pieces and its pieces taken unseen.</summary>
    internal static PieceKind[] Draw(SeatSight sight, IRandomSource random)
    {
        var drawn = new PieceKind[Squares.Count];
        foreach (var side in new[] { Side.Red, Side.Black })
        {
            var kinds = new List<PieceKind>();
            var bag = sight.Bag(side);
            for (var kind = 1; kind < bag.Count; kind++)
            {
                for (var n = 0; n < bag[kind]; n++)
                {
                    kinds.Add((PieceKind)kind);
                }
            }

            var shuffled = Brains.Shuffled(kinds, random);
            var next = 0;
            foreach (var (square, piece) in sight.Board.Pieces())
            {
                if (piece.Side == side && piece.Hidden)
                {
                    drawn[square] = shuffled[next++];
                }
            }
        }

        return drawn;
    }
}
