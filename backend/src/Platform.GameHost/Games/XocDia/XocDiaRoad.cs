using Games.XocDia;

namespace Platform.GameHost.Games.XocDia;

/// <summary>
/// What a room's soi cầu shows of its last rounds — the results its players were told, nothing else (CLAUDE.md rule 17: a guest says only
/// what a player could see): the parity it is on and for how many rounds, how long the run it just broke was, whether it jumps one by
/// one, and whether the last bowl was all red or all white. Pure.
/// </summary>
/// <param name="Side">Chẵn or Lẻ, the last result's; null before any.</param>
/// <param name="Streak">The rounds in a row on <paramref name="Side"/>, the last included.</param>
/// <param name="Broken">The rounds in a row on the other side the last result ended; 0 when it ended none.</param>
/// <param name="Jumps">Whether the last <see cref="LeastJumps"/> results alternate.</param>
/// <param name="Four">4 Đỏ or 4 Trắng when the last bowl was; null otherwise.</param>
internal readonly record struct XocDiaRoad(Gate? Side, int Streak, int Broken, bool Jumps, Gate? Four)
{
    /// <summary>A parity run this long is a "bệt".</summary>
    public const int LeastStreak = 4;

    /// <summary>A run this long that just broke is worth a word.</summary>
    public const int LeastBroken = 3;

    /// <summary>One by one this many rounds is a "cầu 1-1".</summary>
    public const int LeastJumps = 5;

    /// <summary>The side the road is not on.</summary>
    public Gate? Other => Side switch { Gate.Even => Gate.Odd, Gate.Odd => Gate.Even, _ => null };

    /// <summary>The road of the rounds told, their white coins <paramref name="whiteCounts"/>, oldest first.</summary>
    public static XocDiaRoad Of(IReadOnlyList<int> whiteCounts)
    {
        ArgumentNullException.ThrowIfNull(whiteCounts);
        if (whiteCounts.Count == 0)
        {
            return default;
        }

        var streak = Run(whiteCounts, whiteCounts.Count - 1);
        var jumps = whiteCounts.Count >= LeastJumps
            && Enumerable.Range(1, LeastJumps - 1).All(back => IsEven(whiteCounts[^back]) != IsEven(whiteCounts[^(back + 1)]));
        return new XocDiaRoad(
            IsEven(whiteCounts[^1]) ? Gate.Even : Gate.Odd,
            streak,
            streak == 1 && whiteCounts.Count > 1 ? Run(whiteCounts, whiteCounts.Count - 2) : 0,
            jumps,
            whiteCounts[^1] switch { 0 => Gate.FourRed, Gates.MaxWhiteCount => Gate.FourWhite, _ => null });
    }

    private static bool IsEven(int whiteCount) => whiteCount % 2 == 0;

    // The results in a row of one parity that end at `last`.
    private static int Run(IReadOnlyList<int> whiteCounts, int last)
    {
        var count = 0;
        for (var i = last; i >= 0 && IsEven(whiteCounts[i]) == IsEven(whiteCounts[last]); i--)
        {
            count++;
        }

        return count;
    }
}
