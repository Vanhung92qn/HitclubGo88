namespace Games.CoUp;

/// <summary>
/// The admin's levers on a round's secret (docs/THIET-KE-CO-UP.md §11.1, owner-approved 2026-11-10, Q19): which arrangement a round
/// starts with. Cờ Úp has no "strong hand" the way a card game has; what an arrangement gives a side is where its strong pieces start:
/// a chariot on a square whose piece moves early is in play early. The strength of a side sums, over its fifteen face-down squares, how
/// early the piece on that square tends to move times what the piece really is worth. A lever draws candidates and keeps the one whose
/// edge suits it — never a won game: Cờ Úp is still chess. Pure: the draws come from the injected source, nothing else is read.
/// </summary>
public static class ArrangementLevers
{
    /// <summary>How many arrangements a lever draws to choose among.</summary>
    public const int Candidates = 64;

    /// <summary>
    /// How early the piece on a starting square moves, by the kind the square moves as: how many games in a thousand saw it leave its
    /// square within the first twenty plies, on 20 000 random games (2026-11-10; both sides and both wings averaged — the measured
    /// spread between them was under 1 %). A cannon's square is left almost always: whatever starts there is in play first.
    /// </summary>
    public static int EarlyMoves(PieceKind originKind) => originKind switch
    {
        PieceKind.Chariot => 491,
        PieceKind.Horse => 419,
        PieceKind.Elephant => 368,
        PieceKind.Advisor => 228,
        PieceKind.Cannon => 948,
        PieceKind.Pawn => 278,
        _ => throw new ArgumentOutOfRangeException(nameof(originKind), originKind, "Nothing starts face down as this kind."),
    };

    /// <summary>What a piece is worth, in hundredths of a pawn — the bots' scale (Tốt 1, Sĩ and Tượng 2.5, Mã 4, Pháo 4.5, Xe 9).</summary>
    public static int Worth(PieceKind kind) => kind switch
    {
        PieceKind.Pawn => 100,
        PieceKind.Advisor or PieceKind.Elephant => 250,
        PieceKind.Horse => 400,
        PieceKind.Cannon => 450,
        PieceKind.Chariot => 900,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a face-down piece kind."),
    };

    /// <summary>The strength an arrangement gives <paramref name="side"/>: Σ over its face-down squares of how early it moves × what it is.</summary>
    public static int Strength(Arrangement arrangement, Side side)
    {
        ArgumentNullException.ThrowIfNull(arrangement);
        var strength = 0;
        foreach (var square in Squares.HiddenOrigins(side))
        {
            strength += EarlyMoves(Squares.OriginKind(square)!.Value) * Worth(arrangement.KindAt(square));
        }

        return strength;
    }

    /// <summary>How much stronger <paramref name="side"/> starts than the other side (negative: weaker).</summary>
    public static int Edge(Arrangement arrangement, Side side) => Strength(arrangement, side) - Strength(arrangement, side.Other());

    /// <summary>Of <see cref="Candidates"/> arrangements drawn, the one with the biggest edge for <paramref name="side"/> (the first drawn on a tie).</summary>
    public static Arrangement Strongest(Side side, IRandomSource random) => Choose(side, random, +1);

    /// <summary>Of <see cref="Candidates"/> arrangements drawn, the one with the smallest edge for <paramref name="side"/> (the first drawn on a tie).</summary>
    public static Arrangement Weakest(Side side, IRandomSource random) => Choose(side, random, -1);

    /// <summary>
    /// The side the bias favours: the one whose player's label ranks higher (TEST 3 · BOT 2 · the others 0 by default, Q20); none when
    /// the two rank the same — the bias then leaves the round alone.
    /// </summary>
    public static Side? Favoured(int redRank, int blackRank) =>
        redRank > blackRank ? Side.Red : blackRank > redRank ? Side.Black : null;

    private static Arrangement Choose(Side side, IRandomSource random, int sign)
    {
        ArgumentNullException.ThrowIfNull(random);
        Arrangement? best = null;
        var bestScore = int.MinValue;
        for (var i = 0; i < Candidates; i++)
        {
            var candidate = Arrangement.Shuffle(random);
            var score = sign * Edge(candidate, side);
            if (best is null || score > bestScore)
            {
                best = candidate;
                bestScore = score;
            }
        }

        return best!;
    }
}
