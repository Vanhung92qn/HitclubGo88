namespace Games.Keno;

/// <summary>How many rounds of a block a gate won, and its share of them in whole per cent, rounded half up.</summary>
public readonly record struct GateShare(int Count, int Percent);

/// <summary>
/// What the statistics popup shows of the last <see cref="Rounds"/> rounds (docs/HOP-DONG-KENO.md §7.3): one block of <c>statistic</c>.
/// <see cref="Ranks"/> holds, for ball 1..40 at index 0..39, its rank 1 (came most) to 5 (came least) — eight balls a rank.
/// </summary>
public sealed record StatisticsBlock(
    int Rounds,
    Draw? Latest,
    IReadOnlyList<int> Hot,
    IReadOnlyList<int> Cold,
    IReadOnlyList<int> Ranks,
    IReadOnlyDictionary<GateKind, GateShare> Gates);

/// <summary>
/// The statistics of a run of results, newest first. The client lays down no rule for hot and cold beyond "xuất hiện nhiều / ít", so the
/// server chooses and tests pin it (as Roulette's): more first; among equals the one seen more recently is hotter and the one seen longer
/// ago colder, a ball never seen colder than any seen; last the smaller ball. Ranks follow the hot order, eight balls each. Pure.
/// </summary>
public static class RoundStatistics
{
    /// <summary>The hot and cold balls the popup has room for, each (PopupAnalytic3995.ts:384-389).</summary>
    public const int PopupMarks = 8;

    /// <summary>The hot and cold balls the ticket panel marks, each (<c>hc</c>), over the first block.</summary>
    public const int TableMarks = 5;

    /// <summary>The colours of the popup's ball grid (PopupAnalytic3995.prefab colorContainer).</summary>
    public const int RankCount = 5;

    /// <summary>The road the popup draws (PopupAnalytic3995.ts:547-559): the latest results.</summary>
    public const int RoadLength = 100;

    /// <summary>The sizes the popup asks for (PopupAnalytic3995.ts:342 "50-100-150"); the first is what the ticket panel's marks use.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [50, 100, 150];

    /// <param name="newestFirst">The results, newest first; only the first <paramref name="size"/> count.</param>
    public static StatisticsBlock Of(IReadOnlyList<Draw> newestFirst, int size)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        var rounds = Math.Min(size, newestFirst.Count);
        var (hot, cold, byHeat) = Heat(newestFirst, rounds, PopupMarks);
        var ranks = new int[Balls.Count];
        for (var position = 0; position < byHeat.Count; position++)
        {
            ranks[byHeat[position] - 1] = (position / (Balls.Count / RankCount)) + 1;
        }

        var shares = new Dictionary<GateKind, GateShare>();
        foreach (var gate in Gates.All)
        {
            var won = newestFirst.Take(rounds).Count(draw => Gates.Wins(gate, draw));
            shares[gate] = new GateShare(won, Percent(won, rounds));
        }

        return new StatisticsBlock(rounds, rounds > 0 ? newestFirst[0] : null, hot, cold, ranks, shares);
    }

    /// <summary>The ticket panel's hot and cold balls (<c>hc</c>): <see cref="TableMarks"/> of each, over the first block.</summary>
    public static (IReadOnlyList<int> Hot, IReadOnlyList<int> Cold) TableMarksOf(IReadOnlyList<Draw> newestFirst)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        var (hot, cold, _) = Heat(newestFirst, Math.Min(Sizes[0], newestFirst.Count), TableMarks);
        return (hot, cold);
    }

    private static (IReadOnlyList<int> Hot, IReadOnlyList<int> Cold, IReadOnlyList<int> ByHeat) Heat(IReadOnlyList<Draw> newestFirst, int rounds, int marks)
    {
        var counts = new int[Balls.Count + 1];
        // How many rounds ago each ball last came: int.MaxValue for one that did not.
        var ago = new int[Balls.Count + 1];
        Array.Fill(ago, int.MaxValue);
        for (var i = 0; i < rounds; i++)
        {
            foreach (var ball in newestFirst[i].Order)
            {
                counts[ball]++;
                ago[ball] = Math.Min(ago[ball], i);
            }
        }

        var balls = Enumerable.Range(1, Balls.Count).ToList();
        List<int> byHeat = [.. balls.OrderByDescending(ball => counts[ball]).ThenBy(ball => ago[ball]).ThenBy(ball => ball)];
        List<int> cold = [.. balls.OrderBy(ball => counts[ball]).ThenByDescending(ball => ago[ball]).ThenBy(ball => ball).Take(marks)];
        return (byHeat.Take(marks).ToList(), cold, byHeat);
    }

    /// <summary>Half up, whole per cent; 0 of 0 is 0.</summary>
    private static int Percent(int count, int rounds) => rounds == 0 ? 0 : (int)(((count * 200L) + rounds) / (2L * rounds));
}
