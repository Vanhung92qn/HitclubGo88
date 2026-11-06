namespace Games.SunRong;

/// <summary>
/// One turn of the wheel: the segment it stops on (the client's <c>resultIndex</c>), how it comes to rest (<c>anim</c>) and the
/// jackpot slot's gems. Decided once, when betting closes (docs/THIET-KE-SUN-RONG.md §6.3). Three alike gems are always of the
/// wheel's colour: a pop. Pure.
/// </summary>
public sealed record Spin
{
    public Spin(int segment, int stopStyle, JackpotGems gems)
    {
        if (!Wheel.IsSegment(segment))
        {
            throw new ArgumentOutOfRangeException(nameof(segment), segment, "A segment is 0 to 37.");
        }

        if (!StopStyles.IsValid(stopStyle))
        {
            throw new ArgumentOutOfRangeException(nameof(stopStyle), stopStyle, "A stop style is 1 to 13 or 16 to 19.");
        }

        if (gems.AreAlike && gems.First != Wheel.GemAt(segment))
        {
            throw new ArgumentException("Three alike gems of another colour than the wheel's: no round shows them.", nameof(gems));
        }

        Segment = segment;
        StopStyle = stopStyle;
        Gems = gems;
    }

    public int Segment { get; }

    public int StopStyle { get; }

    public JackpotGems Gems { get; }

    /// <summary>The colour the wheel stops on: the winning gate.</summary>
    public Gem Gem => Wheel.GemAt(Segment);

    /// <summary>The slot shows three of the wheel's colour: the jackpot popped.</summary>
    public bool PopsJackpot => Gems.AreAlike;

    /// <summary>A plain turn: every segment equally likely (draws: segment, style, gems).</summary>
    public static Spin Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return At(source.NextBelow(Wheel.Segments), source);
    }

    /// <summary>A turn that stops on <paramref name="segment"/>, its style and its gems drawn as any turn's.</summary>
    public static Spin At(int segment, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Spin(segment, StopStyles.Draw(source), JackpotGems.Draw(source));
    }

    /// <summary>
    /// A turn forced onto <paramref name="gem"/> (the admin's result): one of its segments, each equally likely, so it stops as
    /// a plain turn of that colour would. No jackpot.
    /// </summary>
    public static Spin Forced(Gem gem, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return At(SegmentOf(gem, source), source);
    }

    /// <summary>The turn of a round that pops the jackpot on <paramref name="gem"/>: one of its segments, three of its gems.</summary>
    public static Spin Jackpot(Gem gem, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new Spin(SegmentOf(gem, source), StopStyles.Draw(source), JackpotGems.Of(gem));
    }

    private static int SegmentOf(Gem gem, IRandomSource source)
    {
        var segments = Wheel.SegmentsOf(gem);
        return segments[source.NextBelow(segments.Count)];
    }
}
