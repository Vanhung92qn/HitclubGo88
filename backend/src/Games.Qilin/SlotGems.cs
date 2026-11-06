namespace Games.Qilin;

/// <summary>
/// The three gems of the jackpot minislot (<c>dice</c> d1..d3 on the wire: a gate id 0..6 each, QilinResultUtils.ts:31-37,
/// 59-62). The guide: three alike AND the round's winning gate pops that gate's jackpot. The jackpot is model A version 2
/// (docs/THIET-KE-HU.md): it never pops by itself, only on an admin's order — so an ordinary round never shows three alike
/// (<see cref="Ordinary"/>), and a popping round shows three of the popped gate (<see cref="Jackpot"/>).
/// </summary>
public readonly record struct SlotGems(Gate First, Gate Second, Gate Third)
{
    /// <summary>Every ordered three of gems not all alike: 7³ − 7 = 336, the ordinary rounds' draw.</summary>
    private static readonly SlotGems[] NotAlike =
        [.. from a in Gates.All from b in Gates.All from c in Gates.All where !(a == b && b == c) select new SlotGems(a, b, c)];

    /// <summary>How many ordinary threes there are.</summary>
    public static int OrdinaryCount => NotAlike.Length;

    public bool AllAlike => First == Second && Second == Third;

    /// <summary>An ordinary round's gems: uniform over every three not all alike.</summary>
    public static SlotGems Ordinary(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return NotAlike[source.NextBelow(NotAlike.Length)];
    }

    /// <summary>A popping round's gems: three of <paramref name="gate"/>.</summary>
    public static SlotGems Jackpot(Gate gate) =>
        Enum.IsDefined(gate) ? new SlotGems(gate, gate, gate) : throw new ArgumentOutOfRangeException(nameof(gate), gate, "An undefined gate.");

    /// <summary>The popped gate when the three are alike; null otherwise.</summary>
    public Gate? Popped => AllAlike ? First : null;
}
