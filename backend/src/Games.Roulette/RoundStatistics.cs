namespace Games.Roulette;

/// <summary>A count of rounds and its share of them, for the statistics popups.</summary>
public readonly record struct Share(int Count, double Percent);

/// <summary>
/// What the statistics popups show of the last <see cref="Rounds"/> rounds (docs/HOP-DONG-ROULETTE.md §7.2): a client block of
/// <c>statistic</c>. Hot numbers came most, cold ones least, at most five of each.
/// </summary>
public sealed record StatisticsBlock(
    int Rounds,
    IReadOnlyList<int> Hot,
    IReadOnlyList<int> Cold,
    IReadOnlyList<Share> Numbers,
    Share Red,
    Share Black,
    Share Odd,
    Share Even,
    Share Low,
    Share High,
    IReadOnlyList<Share> Columns,
    IReadOnlyList<Share> Dozens);

/// <summary>
/// The statistics of a run of results, newest first. The client lays down no rule for hot and cold beyond "came most / least", so
/// the server chooses and tests pin it: more first; among equals the one seen more recently is hotter and the one seen longer
/// ago colder, a number never seen colder than any seen; last the smaller number. Pure.
/// </summary>
public static class RoundStatistics
{
    /// <summary>The most hot or cold numbers the client has room for (HotColdAnalytic3959.ts:85-94).</summary>
    public const int MarkedNumbers = 5;

    /// <summary>The sizes the popups ask for (Config3959.ts:159 "50-100-150"); the first is what the table's hot and cold marks use.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [50, 100, 150];

    /// <param name="newestFirst">The results, newest first; only the first <paramref name="size"/> count.</param>
    public static StatisticsBlock Of(IReadOnlyList<int> newestFirst, int size)
    {
        ArgumentNullException.ThrowIfNull(newestFirst);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(size);
        var counts = new int[Wheel.Pockets];
        // How many rounds ago each number last came: int.MaxValue for one that did not.
        var ago = new int[Wheel.Pockets];
        Array.Fill(ago, int.MaxValue);
        var rounds = Math.Min(size, newestFirst.Count);
        for (var i = 0; i < rounds; i++)
        {
            var number = newestFirst[i];
            if (!Wheel.IsNumber(number))
            {
                throw new ArgumentException($"Not a number of the wheel: {number}.", nameof(newestFirst));
            }

            counts[number]++;
            ago[number] = Math.Min(ago[number], i);
        }

        var ordered = Enumerable.Range(0, Wheel.Pockets).ToList();
        var hot = ordered
            .OrderByDescending(number => counts[number])
            .ThenBy(number => ago[number])
            .ThenBy(number => number)
            .Take(MarkedNumbers)
            .ToList();
        var cold = ordered
            .OrderBy(number => counts[number])
            .ThenByDescending(number => ago[number])
            .ThenBy(number => number)
            .Take(MarkedNumbers)
            .ToList();

        Share OfGate(int gateId)
        {
            var count = Gates.Of(gateId).Numbers.Sum(number => counts[number]);
            return new Share(count, Percent(count, rounds));
        }

        return new StatisticsBlock(
            rounds,
            hot,
            cold,
            [.. ordered.Select(number => new Share(counts[number], Percent(counts[number], rounds)))],
            OfGate(155),
            OfGate(156),
            OfGate(157),
            OfGate(158),
            OfGate(159),
            OfGate(160),
            [OfGate(149), OfGate(150), OfGate(151)],
            [OfGate(152), OfGate(153), OfGate(154)]);
    }

    /// <summary>Half up, two decimals; 0 of 0 is 0.</summary>
    private static double Percent(int count, int rounds) =>
        rounds == 0 ? 0 : (int)(((count * 20_000L) + rounds) / (2L * rounds)) / 100.0;
}
