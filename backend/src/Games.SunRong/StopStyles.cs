namespace Games.SunRong;

/// <summary>
/// How the wheel comes to rest — the wire's <c>anim</c>, drawn each round, only a picture. The client turns a style into an
/// offset inside the result's segment (SpinMachineCmp.ts:296-314): styles 1–9 spin straight for 27 s; 10–13 slow down early and
/// creep on for 2 s; 16–19 pass the peg and turn back for 2 s (the pointer flips its swing from 18); every one of them leaves
/// the pointer inside the result's segment. Style 14 stops exactly on the peg and 15 two degrees into the segment before, the
/// peg pushing the pointer over: kept out until they are seen on the real client (docs/HOP-DONG-SUN-RONG.md §6.2).
/// </summary>
public static class StopStyles
{
    /// <summary>Every style the server draws, ascending.</summary>
    public static IReadOnlyList<int> All { get; } = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 16, 17, 18, 19];

    /// <summary>The spin of styles 1–9: the client's three phases, 5 + 10 + 12 s (SpinMachineCmp.ts:55, 171-191).</summary>
    public static readonly TimeSpan StraightSpin = TimeSpan.FromSeconds(27);

    /// <summary>
    /// The spin of the other styles: each phase 2/3 s shorter, cut at 22.5 s, then 2 s of settling (SpinMachineCmp.ts:76, 176,
    /// 192-209).
    /// </summary>
    public static readonly TimeSpan SettledSpin = TimeSpan.FromMilliseconds(24_500);

    public static bool IsValid(int style) => style is (>= 1 and <= 13) or (>= 16 and <= 19);

    /// <summary>One style, every style equally likely.</summary>
    public static int Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return All[source.NextBelow(All.Count)];
    }

    /// <summary>How long the client's wheel turns, from the start of its spin to rest, with <paramref name="style"/>.</summary>
    public static TimeSpan SpinOf(int style) =>
        IsValid(style)
            ? style < 10 ? StraightSpin : SettledSpin
            : throw new ArgumentOutOfRangeException(nameof(style), style, "A stop style is 1 to 13 or 16 to 19.");
}
