namespace Games.SunRong;

/// <summary>
/// The wheel of Long Nguyên: 38 segments, each one colour. Segment <c>k</c> is the k-th clockwise from the pointer at rest
/// angle 0 — the client's <c>resultIndex</c>: the wheel stops at angle −(9.4737° × (37 − k) + offset), which leaves the k-th
/// segment of its picture under the pointer at the top (SpinMachineCmp.ts:157-216, 280-314; docs/HOP-DONG-SUN-RONG.md §6.1).
/// The colours were measured on the client's picture (superdragonball/data/sprites/big/wheel.png, unmirrored and unturned in
/// both prefabs, its 38 pegs from 0°) and agree segment for segment with the paytable's "tỷ lệ xuất hiện": 1, 1, 2, 3, 4, 9
/// and 18 of 38.
/// </summary>
public static class Wheel
{
    /// <summary>The client's <c>slot_count</c> (SpinMachineCmp.ts:66).</summary>
    public const int Segments = 38;

    private static readonly Gem[] Layout =
    [
        Gem.Yellow, Gem.White, Gem.Green, Gem.Purple, Gem.White, Gem.Blue, Gem.White, Gem.Green, Gem.White, Gem.Red,
        Gem.White, Gem.Green, Gem.White, Gem.Blue, Gem.White, Gem.Purple, Gem.White, Gem.Green, Gem.White, Gem.Pink,
        Gem.White, Gem.Green, Gem.White, Gem.Blue, Gem.White, Gem.Green, Gem.White, Gem.Purple, Gem.White, Gem.Green,
        Gem.White, Gem.Red, Gem.White, Gem.Green, Gem.White, Gem.Blue, Gem.White, Gem.Green,
    ];

    private static readonly IReadOnlyList<int>[] ByGem = IndexByGem();

    public static bool IsSegment(int segment) => segment is >= 0 and < Segments;

    /// <summary>The colour of <paramref name="segment"/>.</summary>
    public static Gem GemAt(int segment) =>
        IsSegment(segment) ? Layout[segment] : throw new ArgumentOutOfRangeException(nameof(segment), segment, "A segment is 0 to 37.");

    /// <summary>The segments of <paramref name="gem"/>'s colour, ascending.</summary>
    public static IReadOnlyList<int> SegmentsOf(Gem gem) =>
        Enum.IsDefined(gem) ? ByGem[(int)gem] : throw new ArgumentOutOfRangeException(nameof(gem), gem, "An undefined gem.");

    /// <summary>How many of the 38 segments are <paramref name="gem"/>'s colour.</summary>
    public static int CountOf(Gem gem) => SegmentsOf(gem).Count;

    private static IReadOnlyList<int>[] IndexByGem()
    {
        var lists = new List<int>[Gems.Count + 1];
        foreach (var gem in Gems.All)
        {
            lists[(int)gem] = [];
        }

        for (var segment = 0; segment < Segments; segment++)
        {
            lists[(int)Layout[segment]].Add(segment);
        }

        var result = new IReadOnlyList<int>[Gems.Count + 1];
        result[0] = [];
        foreach (var gem in Gems.All)
        {
            result[(int)gem] = lists[(int)gem].AsReadOnly();
        }

        return result;
    }
}
