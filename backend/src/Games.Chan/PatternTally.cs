namespace Games.Chan;

/// <summary>
/// A multiset of patterns: what a win can be read as, or what a winner called (<c>cx.type</c>: one id per time, so two Lèo are
/// <c>[21, 21]</c>, PopupResult7992.ts:355-420). Equal tallies hold the same patterns the same number of times.
/// </summary>
public sealed class PatternTally : IEquatable<PatternTally>
{
    private const int Slots = (int)Pattern.MansionFlower + 1;

    private readonly int[] _counts;

    private PatternTally(int[] counts) => _counts = counts;

    public static PatternTally Empty { get; } = new(new int[Slots]);

    /// <summary>How many times <paramref name="pattern"/> is in the tally.</summary>
    public int this[Pattern pattern] => _counts[(int)pattern];

    public bool IsEmpty => _counts.All(count => count == 0);

    /// <summary>Each pattern with its count, in id order.</summary>
    public IEnumerable<(Pattern Pattern, int Times)> Items =>
        Enum.GetValues<Pattern>().Where(pattern => _counts[(int)pattern] > 0).Select(pattern => (pattern, _counts[(int)pattern]));

    /// <summary>The tally of a call as the client sends it: pattern ids, repeated. Null when an id is no pattern.</summary>
    public static PatternTally? FromIds(IEnumerable<int> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var counts = new int[Slots];
        foreach (var id in ids)
        {
            if (!Enum.IsDefined((Pattern)id))
            {
                return null;
            }

            counts[id]++;
        }

        return new PatternTally(counts);
    }

    public static PatternTally Of(params (Pattern Pattern, int Times)[] items)
    {
        var counts = new int[Slots];
        foreach (var (pattern, times) in items)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(times);
            counts[(int)pattern] += times;
        }

        return new PatternTally(counts);
    }

    /// <summary>The ids as the client lists them (one per time, id order).</summary>
    public IEnumerable<int> Ids => Items.SelectMany(item => Enumerable.Repeat((int)item.Pattern, item.Times));

    /// <summary>
    /// The points of the tally (help picture "tính tiền", docs/HOP-DONG-CHAN.md §9.1): one pattern ⇒ its points; several ⇒ the
    /// highest one's points plus the extra points of every other (each time counts once). When a picture pattern (Hoa, Nhà, Cá) is
    /// in the tally, the lone wait and the own spot called beside it pay nothing (help picture IMG-LC6: "chỉ tính tiền cước Hoa,
    /// Nhà, Cá chứ không cộng cả Bạch Thủ/Trì").
    /// </summary>
    public int Points
    {
        get
        {
            var picture = Patterns.Pictures.Any(pattern => this[pattern] > 0);
            var instances = Items
                .Where(item => !(picture && item.Pattern is Pattern.LoneWait or Pattern.OwnSpot))
                .SelectMany(item => Enumerable.Repeat(Patterns.Rules[item.Pattern], item.Times))
                .OrderByDescending(rule => rule.Points)
                .ToList();
            return instances.Count == 0 ? 0 : instances[0].Points + instances.Skip(1).Sum(rule => rule.ExtraPoints);
        }
    }

    /// <summary>Whether every pattern of this tally is in <paramref name="other"/> at least as many times.</summary>
    public bool IsWithin(PatternTally other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return _counts.Zip(other._counts).All(pair => pair.First <= pair.Second);
    }

    public PatternTally With(Pattern pattern, int times = 1)
    {
        var counts = (int[])_counts.Clone();
        counts[(int)pattern] += times;
        return new PatternTally(counts);
    }

    public bool Equals(PatternTally? other) => other is not null && _counts.AsSpan().SequenceEqual(other._counts);

    public override bool Equals(object? obj) => Equals(obj as PatternTally);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var count in _counts)
        {
            hash.Add(count);
        }

        return hash.ToHashCode();
    }

    public override string ToString() => IsEmpty ? "(none)" : string.Join(' ', Items.Select(item => item.Times == 1 ? $"{item.Pattern}" : $"{item.Pattern}x{item.Times}"));
}
