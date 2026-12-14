namespace Games.BanCa;

/// <summary>
/// One parade a version's client choreographs on its own (Thiềm Thừ: F/r006/FishGroup*.ts; docs/HOP-DONG-BAN-CA.md §5.4): the server
/// sends only the kind and an ordered list of (fish, kind) — a slot is a place in the formation — and must know how long it lasts.
/// </summary>
/// <param name="SlotKinds">The fish kind of every slot, in slot order: the client fills the formation in exactly this order.</param>
/// <param name="DurationMs">From the parade's anchor (2022's receipt) to the end of its longest choreography.</param>
public sealed record ParadeShape(int ParadeKind, IReadOnlyList<int> SlotKinds, int DurationMs)
{
    /// <summary>The client keeps a parade's fish hidden and unhittable until 4 s after its anchor (gfFishGroupHelper.ts:44).</summary>
    public const int StartDelayMs = 4_000;

    /// <summary>
    /// The schools a leader takes along (Thiềm Thừ's parade 4): the slot of a school's leader, and the slots of its followers — the
    /// slots right after it of the leader's kind less its leading 9. Its version's rules find them in its catalogue
    /// (<see cref="BanCaRules"/>): a shape no rules hold has none.
    /// </summary>
    public IReadOnlyList<ParadeSchool> Schools { get; init; } = [];

    /// <summary>The school whose leader sits at <paramref name="slot"/>, or null.</summary>
    public ParadeSchool? SchoolLedFrom(int slot) => Schools.FirstOrDefault(school => school.LeaderSlot == slot);

    /// <summary>The school whose follower sits at <paramref name="slot"/>, or null.</summary>
    public ParadeSchool? SchoolFollowedFrom(int slot) =>
        Schools.FirstOrDefault(school => slot >= school.FirstFollower && slot < school.FirstFollower + school.Followers);

    /// <summary>Slot kinds by runs: each run that many slots of its kind, in order.</summary>
    public static int[] Repeat(params (int Count, int Kind)[] runs) => [.. runs.SelectMany(run => Enumerable.Repeat(run.Kind, run.Count))];
}

/// <summary>A school of parade 4: its leader's slot, and its followers' slots <c>[FirstFollower, FirstFollower + Followers)</c>.</summary>
public sealed record ParadeSchool(int LeaderSlot, int FirstFollower, int Followers);
