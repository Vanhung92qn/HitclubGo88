using System.Globalization;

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

    /// <summary>
    /// The schools a leader takes along (parade 4): the slot of a school's leader, and the slots of its followers — the slots
    /// right after it of the leader's kind less its leading 9. None in the other parades.
    /// </summary>
    public IReadOnlyList<ParadeSchool> Schools { get; } = SchoolsOf(SlotKinds);

    /// <summary>The school whose leader sits at <paramref name="slot"/>, or null.</summary>
    public ParadeSchool? SchoolLedFrom(int slot) => Schools.FirstOrDefault(school => school.LeaderSlot == slot);

    /// <summary>The school whose follower sits at <paramref name="slot"/>, or null.</summary>
    public ParadeSchool? SchoolFollowedFrom(int slot) =>
        Schools.FirstOrDefault(school => slot >= school.FirstFollower && slot < school.FirstFollower + school.Followers);

    private static List<ParadeSchool> SchoolsOf(IReadOnlyList<int> slotKinds)
    {
        var schools = new List<ParadeSchool>();
        for (var slot = 0; slot < slotKinds.Count; slot++)
        {
            if (!FishKinds.Exists(slotKinds[slot]) || FishKinds.Of(slotKinds[slot]).Role != FishRole.SchoolLeader)
            {
                continue;
            }

            // The client's own rule: a leader's school is the kind written after its leading 9 (Utilities1993.ts:14-20).
            var followerKind = int.Parse(slotKinds[slot].ToString(CultureInfo.InvariantCulture)[1..], CultureInfo.InvariantCulture);
            var count = 0;
            while (slot + 1 + count < slotKinds.Count && slotKinds[slot + 1 + count] == followerKind)
            {
                count++;
            }

            schools.Add(new ParadeSchool(slot, slot + 1, count));
        }

        return schools;
    }
}

/// <summary>A school of parade 4: its leader's slot, and its followers' slots <c>[FirstFollower, FirstFollower + Followers)</c>.</summary>
public sealed record ParadeSchool(int LeaderSlot, int FirstFollower, int Followers);

/// <summary>
/// The five parades. Slot counts and durations are the client's, measured from its constants by the reading pass
/// (docs/HOP-DONG-BAN-CA.md §5.4); the kinds in the slots of 0–3 are the server's to choose (Q5), and parade 2 takes the ones
/// its own class suggests (FishGroup031993.ts:17-22). Parade 4, the yin-yang, is the client's own to the kind: the five school
/// leaders each before its school, then the yin and the yang (docs/THIET-KE-BAN-CA.md §9.1).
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
        // FishGroupYinYang1993: E = [1,20,1,14,1,10,1,5,1,3,1,1] (FishGroupYinYang1993.ts:28) over YIN_YANG_FISH_KIND in its order
        // (Config1993.ts:105-118) — Kim 90 + 20 × 0, Mộc 91 + 14 × 1, Hoả 92 + 10 × 2, Thổ 96 + 5 × 6, Thuỷ 910 + 3 × 10, Âm 22, Dương 31.
        new(4, Repeat((1, 90), (20, 0), (1, 91), (14, 1), (1, 92), (10, 2), (1, 96), (5, 6), (1, 910), (3, 10), (1, 22), (1, 31)), 45_000),
    ];

    /// <summary>Every parade there is; a world rotates through those its plan names.</summary>
    public static IReadOnlyList<ParadeShape> All => Shapes;

    /// <summary>The client's slot count of each kind (gfFishGroupData.ts:41-46 reads the slots in order): 143, 75, 182, 127, 59.</summary>
    public static ParadeShape Of(int paradeKind) =>
        paradeKind >= 0 && paradeKind < Shapes.Length ? Shapes[paradeKind] : throw new ArgumentOutOfRangeException(nameof(paradeKind), paradeKind, "No such parade.");

    private static int[] Repeat(params (int Count, int Kind)[] runs) => [.. runs.SelectMany(run => Enumerable.Repeat(run.Kind, run.Count))];
}
