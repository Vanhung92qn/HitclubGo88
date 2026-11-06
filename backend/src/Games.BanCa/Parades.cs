namespace Games.BanCa;

/// <summary>
/// One parade the client choreographs on its own (F/r006/FishGroup*.ts; docs/HOP-DONG-BAN-CA.md §5.4): the server sends only
/// the kind and an ordered list of (fish, kind) — a slot is a place in the formation — and must know how long it lasts.
/// </summary>
/// <param name="SlotKinds">The fish kind of every slot, in slot order: the client fills the formation in exactly this order.</param>
/// <param name="DurationMs">From the parade's anchor (2022's receipt) to the end of its longest choreography.</param>
public sealed record ParadeShape(int ParadeKind, IReadOnlyList<int> SlotKinds, int DurationMs)
{
    /// <summary>The client keeps a parade's fish hidden and unhittable until 4 s after its anchor (gfFishGroupHelper.ts:44).</summary>
    public const int StartDelayMs = 4_000;
}

/// <summary>
/// The four parades the core uses (kind 4, the yin-yang, comes with the school leaders: docs/THIET-KE-BAN-CA.md §9). Slot counts
/// and durations are the client's, measured from its constants by the reading pass (docs/HOP-DONG-BAN-CA.md §5.4); the kinds
/// in the slots are the server's to choose (Q5), and parade 2 takes the ones its own class suggests (FishGroup031993.ts:17-22).
/// </summary>
public static class Parades
{
    private static readonly ParadeShape[] Shapes =
    [
        // FishGroup171993: two rings of 80 and 30, two small rings of 16, one fish in the centre.
        new(0, Repeat((80, 1), (30, 3), (16, 6), (16, 6), (1, 21)), 65_000),
        // FishGroup181993: 23 from the top, 23 from the bottom, 23 in formation, 6 springs.
        new(1, Repeat((23, 2), (23, 2), (23, 9), (6, 14)), 54_000),
        // FishGroup031993: its own hint — kinds [1,2,3,4,1,2,3,5], counts [40,30,20,1,40,30,20,1].
        new(2, Repeat((40, 1), (30, 2), (20, 3), (1, 4), (40, 1), (30, 2), (20, 3), (1, 5)), 51_000),
        // FishGroup191993: a V up and a V down of 23, four lines of 16, 17 in the middle.
        new(3, Repeat((23, 0), (23, 0), (16, 7), (16, 7), (16, 8), (16, 8), (17, 12)), 66_200),
    ];

    /// <summary>The parades the fish world rotates through.</summary>
    public static IReadOnlyList<ParadeShape> All => Shapes;

    /// <summary>The client's slot count of each kind (gfFishGroupData.ts:41-46 reads the slots in order): 143, 75, 182, 127.</summary>
    public static ParadeShape Of(int paradeKind) =>
        paradeKind >= 0 && paradeKind < Shapes.Length ? Shapes[paradeKind] : throw new ArgumentOutOfRangeException(nameof(paradeKind), paradeKind, "Not a parade of the core.");

    private static int[] Repeat(params (int Count, int Kind)[] runs) => [.. runs.SelectMany(run => Enumerable.Repeat(run.Kind, run.Count))];
}
