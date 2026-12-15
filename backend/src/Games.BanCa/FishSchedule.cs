namespace Games.BanCa;

/// <summary>The design screen and the widest box a player sees (gfBaseConfig.ts:91-95; gfResizeWindow.ts:43-67).</summary>
public static class Screen
{
    public const double Width = 1280;
    public const double Height = 720;

    /// <summary>The widest screens (1604 wide at 720 high) show x from −162 to 1442.</summary>
    public const double WidestLeft = -162;

    public const double WidestRight = 1442;
}

/// <summary>How often a kind swims in a room's normal phase, against the other kinds' weights.</summary>
public sealed record KindWeight(int Kind, int Weight);

/// <summary>
/// How a room's fish world is drawn (Q5 of docs/THIET-KE-BAN-CA.md §14 — the client holds no schedule): a version's rules hold one
/// for each of its rooms (<see cref="BanCaRules.PlanOf"/>). Every number here is the server's own choice and may be tuned after the
/// owner plays.
/// </summary>
/// <param name="NormalMs">The length of a normal phase, between two parades.</param>
/// <param name="LeastGapMs">The least time between two arrivals (a fish, or a school of small fish) in a normal phase.</param>
/// <param name="MostGapMs">The most time between two arrivals.</param>
/// <param name="SchoolPercent">The chance that an arrival of a small kind is a school rather than one fish.</param>
/// <param name="SchoolMostMultiplier">Only kinds worth at most this swim in schools.</param>
/// <param name="ParadeKinds">The parades the world rotates through, in order.</param>
public sealed record WorldPlan(
    IReadOnlyList<KindWeight> Kinds,
    int NormalMs,
    int LeastGapMs,
    int MostGapMs,
    int SchoolPercent,
    int SchoolLeast,
    int SchoolMost,
    int SchoolMostMultiplier,
    IReadOnlyList<int> ParadeKinds)
{
    /// <summary>
    /// The room's boss: room 3's dragon visits every normal phase (<see cref="DragonVisit"/>); room 4's is Thiềm Thừ's golden frog — not
    /// of the schedule, its life the desk's — or Hải Thần's gods, one visit a normal phase (<see cref="GodVisit"/>).
    /// </summary>
    public RoomBoss Boss { get; init; }

    /// <summary>The share of a normal phase's plain fish made lucky, in percent (<see cref="LuckyFish"/>): Hải Thần's; none elsewhere.</summary>
    public int LuckyPercent { get; init; }
}

/// <summary>
/// The boss of a room's world, as its version's rules say (<see cref="BanCaRules.PlanOf"/>). What a desk does follows this, never its
/// room's number: room 4 is Thiềm Thừ's frog on 400 and Hải Thần's gods on 2400.
/// </summary>
public enum RoomBoss
{
    /// <summary>Room 1: none.</summary>
    None,

    /// <summary>Room 3: the dragon (32) and its balls.</summary>
    Dragon,

    /// <summary>Room 4 of Thiềm Thừ (400): the golden frog (64), its stages and its gun.</summary>
    Frog,

    /// <summary>Room 4 of Hải Thần (2400), "Đón Lộc Thần Tiền": the golden and the silver god (79, 39) and their two jackpots.</summary>
    Gods,
}

public enum PhaseKind
{
    /// <summary>Fish arrive one by one, or in small schools, on their own paths (2006).</summary>
    Normal,

    /// <summary>A parade (2022 at its start, 2028 at its end): every fish before it flees.</summary>
    Parade,
}

/// <summary>A fish of a normal phase.</summary>
/// <param name="AtMs">When it starts its path, in ms of the world: its wire <c>BuildTick</c> is the world's start plus this.</param>
/// <param name="EndMs">When the client's fish reaches the end of its path.</param>
/// <param name="UntilMs">The last moment a hit on it counts: its end and the network's margin, or the flight from the next parade.</param>
public sealed record Spawn(long FishId, int Kind, long AtMs, FishPath Path, long EndMs, long UntilMs)
{
    /// <summary>The fish's times (<see cref="LuckyFish"/>), drawn with the world: 1 for a fish that is not lucky.</summary>
    public int Lucky { get; init; } = LuckyFish.None;
}

/// <summary>A slot of a parade: a place in its formation, filled by one fish.</summary>
public sealed record ParadeFish(long FishId, int Kind);

/// <summary>A parade as it runs: its anchor is the phase's start, its fish are hittable from 4 s after it to its end.</summary>
public sealed record ParadeRun(ParadeShape Shape, long AnchorMs, IReadOnlyList<ParadeFish> Slots)
{
    public long FromMs => AnchorMs + ParadeShape.StartDelayMs;

    public long UntilMs => AnchorMs + Shape.DurationMs + FishSchedule.HitMarginMs;
}

/// <summary>A stretch of the world: a normal phase with its arrivals, or a parade.</summary>
public sealed record WorldPhase(int Index, PhaseKind Kind, long StartMs, long EndMs, int SceneKind, IReadOnlyList<Spawn> Spawns, ParadeRun? Parade)
{
    /// <summary>The dragon's visit of this normal phase (room 3), or null.</summary>
    public DragonVisit? Dragon { get; init; }

    /// <summary>The god's visit of this normal phase (Hải Thần's room 4), or null.</summary>
    public GodVisit? God { get; init; }
}

/// <summary>
/// The dragon's visit in a normal phase of room 3 (docs/THIET-KE-BAN-CA.md §10.1): <see cref="DragonBalls.ArrivesAtMs"/> into the
/// phase, for <see cref="DragonBalls.StaysMs"/> — the client's own 42 s from its BuildTick (gfDragon.ts:28-32) — swimming in from
/// its side (Thiềm Thừ's <c>isL</c>) on one of the paths of Hải Thần's client (its <c>ip</c>, 1 to <see cref="DragonBalls.Paths"/>,
/// gfDragon.js:13-17, 87): every version draws both, each client reads its own. Its fish id is the phase's last, which no arrival
/// reaches.
/// </summary>
public sealed record DragonVisit(long FishId, long AtMs, bool FromLeft, int Path)
{
    /// <summary>When the client's dragon has swum out.</summary>
    public long EndMs => AtMs + DragonBalls.StaysMs;

    /// <summary>The last moment a hit on it counts.</summary>
    public long UntilMs => EndMs + FishSchedule.HitMarginMs;

    /// <summary>When its warning (2044) is told.</summary>
    public long WarnAtMs => AtMs - DragonBalls.WarningMs;
}

/// <summary>
/// A god's visit in a normal phase of Hải Thần's room 4 (<see cref="Gods"/>): <see cref="Gods.ArrivesAtMs"/> into the phase, the
/// golden god (<see cref="FishKinds.GoldenGod"/>) on its client path <see cref="Path"/> (<c>ip</c> 1 to 12) for that path's length, or
/// the silver god (<see cref="FishKinds.SilverGod"/>) along <see cref="Points"/> — two at one height, from beyond one side of the widest
/// screen to beyond the other — for <see cref="Gods.SilverStaysMs"/>. Its fish id is the phase's last, which no arrival reaches.
/// </summary>
/// <param name="DurationMs">Its <c>dur</c> on the wire: how long the client's god swims.</param>
/// <param name="Path">The golden god's <c>ip</c>; 0 for the silver god.</param>
/// <param name="Points">The silver god's <c>pos</c>; none for the golden god.</param>
public sealed record GodVisit(long FishId, int Kind, long AtMs, int DurationMs, int Path, IReadOnlyList<PathPoint> Points)
{
    public bool Golden => Kind == FishKinds.GoldenGod;

    /// <summary>When the client's god has swum out.</summary>
    public long EndMs => AtMs + DurationMs;

    /// <summary>The last moment a hit on it counts.</summary>
    public long UntilMs => EndMs + FishSchedule.HitMarginMs;

    /// <summary>When its warning (2044) is told.</summary>
    public long WarnAtMs => AtMs - Gods.WarningMs;
}

/// <summary>A fish as the server knows it: its kind and the window in which a hit on it counts.</summary>
public sealed record FishSighting(long FishId, int Kind, long FromMs, long UntilMs, bool InParade)
{
    /// <summary>The fish's times (<see cref="Spawn.Lucky"/>): 1 but for a lucky fish of a normal phase.</summary>
    public int Lucky { get; init; } = LuckyFish.None;
}

/// <summary>
/// A desk's fish world: a pure function of its seed, its version's rules and its room's plan (docs/THIET-KE-BAN-CA.md §2.4), so every host draws
/// the same fish — after a reconnection, a colour switch or a restart. Times are milliseconds of the world, from its start.
/// Normal phases and parades alternate, the world opening on a normal phase; each phase draws from a stream of its own, so
/// any phase is drawn without the ones before it. Fish ids are the phase's index × 10 000 + its arrival's rank + 1: always
/// at least 1 (FishID 0 means "no catch" to the client, FishManager1993.ts:97) and unique in the desk's life. The generator
/// is <see cref="WorldRandom"/>: it decides no money.
/// </summary>
public sealed class FishSchedule
{
    /// <summary>Ids a phase may use: an arrival beyond these would collide with the next phase's.</summary>
    public const int FishIdsPerPhase = 10_000;

    /// <summary>After a parade's anchor the fish before it have fled the screen (≈ 2 s, gfBaseFish.ts:263-287); a margin on top.</summary>
    public const int FleeMs = 3_000;

    /// <summary>How long after the client's end of a fish a hit on it may still arrive.</summary>
    public const int HitMarginMs = 1_500;

    /// <summary>After a parade's last choreography, before 2028 and the next normal phase.</summary>
    public const int ParadeTailMs = 3_000;

    /// <summary>The backgrounds: SceneKind 0..3 (bg01..bg04 of BackgroundController1993).</summary>
    public const int SceneKinds = 4;

    /// <summary>How far outside the widest screen a path starts and ends: more than half the biggest fish.</summary>
    private const double OffScreen = 220;

    /// <summary>
    /// The first of the lucky fish's streams, one a normal phase below it (<see cref="LuckOf"/>): the arrivals draw from the phases'
    /// indexes, the parades from −1, the scenes from −2, the dragons from −3 − index (never below −2^31 − 2) — none of them here.
    /// </summary>
    private const long LuckyStreams = -(1L << 32);

    /// <summary>The first of the gods' streams, one a normal phase below it (<see cref="GodOf"/>): below every other stream, the lucky fish's too.</summary>
    private const long GodStreams = -(1L << 34);

    /// <summary>The silver god's height on the screen: well inside it, its picture (240 high) whole.</summary>
    private const int SilverLowest = 200;

    private const int SilverHighest = 520;

    private const int CachedPhases = 8;

    /// <summary>The space between the members of a school, sideways.</summary>
    private const double SchoolSpacing = 34;

    /// <summary>How far a school's crossing keeps from the edges: more than its widest shift (3 places × 34 px).</summary>
    private const int SchoolInset = 120;

    /// <summary>The king's path keeps away from the edges by its soldiers' widest shift: four places of <see cref="SchoolSpacing"/>.</summary>
    private const int KingInset = 150;

    private readonly object _gate = new();
    private readonly List<long> _phaseStarts = [0];
    private readonly Dictionary<int, WorldPhase> _phases = [];
    private readonly Queue<int> _drawn = new();
    private readonly int _paradeOffset;
    private readonly int _sceneOffset;
    private readonly int _totalWeight;

    public FishSchedule(long seed, BanCaRules rules, WorldPlan plan)
    {
        Check(rules, plan);
        Seed = seed;
        Rules = rules;
        Plan = plan;
        _totalWeight = plan.Kinds.Sum(kind => kind.Weight);
        _paradeOffset = new WorldRandom(seed, -1).Below(plan.ParadeKinds.Count);
        _sceneOffset = new WorldRandom(seed, -2).Below(SceneKinds);
    }

    public long Seed { get; }

    /// <summary>The version's rules: its fish and its parades.</summary>
    public BanCaRules Rules { get; }

    public WorldPlan Plan { get; }

    /// <summary>Whether a plan is whole and draws only what the version's client does: kinds that swim, parades it has.</summary>
    internal static void Check(BanCaRules rules, WorldPlan plan)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Kinds.Count == 0 || plan.ParadeKinds.Count == 0 || plan.NormalMs <= 0 || plan.LeastGapMs <= 0
            || plan.MostGapMs < plan.LeastGapMs || plan.SchoolLeast < 1 || plan.SchoolMost < plan.SchoolLeast
            || plan.LuckyPercent is < 0 or > 100)
        {
            throw new ArgumentException("An incomplete world plan.", nameof(plan));
        }

        foreach (var weight in plan.Kinds)
        {
            var kind = rules.KindOf(weight.Kind);
            if (kind.Role is not (FishRole.Fixed or FishRole.Ranged or FishRole.LaserSquid or FishRole.BombFish or FishRole.KingFish) || weight.Weight <= 0)
            {
                throw new ArgumentException($"Fish kind {weight.Kind} cannot swim in a normal phase.", nameof(plan));
            }
        }

        foreach (var parade in plan.ParadeKinds)
        {
            _ = rules.ParadeOf(parade);
        }

        if (plan.Boss == RoomBoss.Dragon && !rules.HasKind(FishKinds.Dragon))
        {
            throw new ArgumentException("The dragon visits a world whose client draws none.", nameof(plan));
        }

        if (plan.Boss == RoomBoss.Gods
            && (!rules.HasKind(FishKinds.GoldenGod) || !rules.HasKind(FishKinds.SilverGod) || Gods.ArrivesAtMs + Gods.LongestMs + HitMarginMs > plan.NormalMs))
        {
            throw new ArgumentException("The gods visit a world whose client draws them, and leave before its normal phase ends.", nameof(plan));
        }
    }

    /// <summary>The phase a fish id belongs to.</summary>
    public static int PhaseOf(long fishId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(fishId, 1);
        return checked((int)((fishId - 1) / FishIdsPerPhase));
    }

    /// <summary>The phase under way at <paramref name="ms"/> of the world.</summary>
    public WorldPhase PhaseAt(long ms)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ms);
        lock (_gate)
        {
            while (_phaseStarts[^1] <= ms)
            {
                StartOf(_phaseStarts.Count);
            }

            // The last phase that starts at or before ms: the starts are strictly rising.
            var found = _phaseStarts.BinarySearch(ms);
            return PhaseLocked(found >= 0 ? found : ~found - 1);
        }
    }

    public WorldPhase Phase(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        lock (_gate)
        {
            return PhaseLocked(index);
        }
    }

    /// <summary>The fish <paramref name="fishId"/> names, or null if no phase of this world holds it.</summary>
    public FishSighting? Find(long fishId)
    {
        if (fishId < 1)
        {
            return null;
        }

        var phase = Phase(PhaseOf(fishId));
        var rank = (int)((fishId - 1) % FishIdsPerPhase);
        if (phase.Parade is { } parade)
        {
            return rank < parade.Slots.Count ? new FishSighting(fishId, parade.Slots[rank].Kind, parade.FromMs, parade.UntilMs, InParade: true) : null;
        }

        if (phase.Dragon is { } dragon && dragon.FishId == fishId)
        {
            return new FishSighting(fishId, FishKinds.Dragon, dragon.AtMs, dragon.UntilMs, InParade: false);
        }

        if (phase.God is { } god && god.FishId == fishId)
        {
            return new FishSighting(fishId, god.Kind, god.AtMs, god.UntilMs, InParade: false);
        }

        return rank < phase.Spawns.Count
            ? new FishSighting(fishId, phase.Spawns[rank].Kind, phase.Spawns[rank].AtMs, phase.Spawns[rank].UntilMs, InParade: false) { Lucky = phase.Spawns[rank].Lucky }
            : null;
    }

    /// <summary>
    /// The fish <paramref name="fishId"/> names if its phase is no later than <paramref name="latestPhase"/>, or null. For an id a client
    /// sent: a far one never makes the schedule draw every phase up to it (an id of 2^40 would be a hundred million phases).
    /// </summary>
    public FishSighting? FindUpTo(long fishId, int latestPhase) =>
        fishId >= 1 && (fishId - 1) / FishIdsPerPhase <= latestPhase ? Find(fishId) : null;

    /// <summary>The fish of normal phases still on their paths at <paramref name="ms"/>: what a player joining then is sent (2002 RoomData).</summary>
    public IReadOnlyList<Spawn> SwimmingAt(long ms)
    {
        var phase = PhaseAt(ms);
        return phase.Kind == PhaseKind.Normal ? [.. phase.Spawns.Where(spawn => spawn.AtMs <= ms && ms < spawn.EndMs)] : [];
    }

    private long StartOf(int index)
    {
        while (_phaseStarts.Count <= index)
        {
            var previous = _phaseStarts.Count - 1;
            _phaseStarts.Add(_phaseStarts[previous] + LengthOf(previous));
        }

        return _phaseStarts[index];
    }

    private long LengthOf(int index) => index % 2 == 0 ? Plan.NormalMs : ParadeOf(index).DurationMs + ParadeTailMs;

    private ParadeShape ParadeOf(int index) => Rules.ParadeOf(Plan.ParadeKinds[((index / 2) + _paradeOffset) % Plan.ParadeKinds.Count]);

    /// <summary>A normal phase 2j shows background j; the parade after it changes to j + 1, which the next normal phase keeps.</summary>
    private int SceneOf(int index) => (_sceneOffset + ((index + 1) / 2)) % SceneKinds;

    private WorldPhase PhaseLocked(int index)
    {
        if (_phases.TryGetValue(index, out var cached))
        {
            return cached;
        }

        var start = StartOf(index);
        var end = StartOf(index + 1);
        var phase = index % 2 == 0
            ? new WorldPhase(index, PhaseKind.Normal, start, end, SceneOf(index), DrawArrivals(index, start, end), null)
            {
                Dragon = Plan.Boss == RoomBoss.Dragon ? DragonOf(index, start) : null,
                God = Plan.Boss == RoomBoss.Gods ? GodOf(index, start) : null,
            }
            : new WorldPhase(index, PhaseKind.Parade, start, end, SceneOf(index), [], DrawParade(index, start));
        _phases[index] = phase;
        _drawn.Enqueue(index);
        if (_drawn.Count > CachedPhases)
        {
            _phases.Remove(_drawn.Dequeue());
        }

        return phase;
    }

    /// <summary>
    /// The dragon of normal phase <paramref name="index"/>: its side, then its path, from a stream of its own — the arrivals' untouched,
    /// and the path drawn after the side, so the side is what it was before the path came (step B3, WorldGoldenTests).
    /// </summary>
    private DragonVisit DragonOf(int index, long start)
    {
        var random = new WorldRandom(Seed, unchecked(-3 - index));
        var fromLeft = random.Chance(50);
        return new(FishIdOf(index, FishIdsPerPhase - 1), start + DragonBalls.ArrivesAtMs, fromLeft, random.Between(1, DragonBalls.Paths));
    }

    /// <summary>
    /// The god of normal phase <paramref name="index"/>, from a stream of its own (the arrivals and the luck untouched): golden or
    /// silver, then the golden god's path, or the silver god's side and height.
    /// </summary>
    private GodVisit GodOf(int index, long start)
    {
        var random = new WorldRandom(Seed, GodStreams - index);
        var fishId = FishIdOf(index, FishIdsPerPhase - 1);
        var at = start + Gods.ArrivesAtMs;
        if (random.Chance(Gods.GoldenPercent))
        {
            var path = random.Between(1, Gods.GoldenPaths);
            return new GodVisit(fishId, FishKinds.GoldenGod, at, Gods.GoldenDurationMs(path), path, []);
        }

        var fromLeft = random.Chance(50);
        var height = random.Between(SilverLowest, SilverHighest);
        PathPoint left = new(Screen.WidestLeft - OffScreen, height);
        PathPoint right = new(Screen.WidestRight + OffScreen, height);
        return new GodVisit(fishId, FishKinds.SilverGod, at, Gods.SilverStaysMs, 0, fromLeft ? [left, right] : [right, left]);
    }

    private ParadeRun DrawParade(int index, long anchor)
    {
        var shape = ParadeOf(index);
        var slots = new ParadeFish[shape.SlotKinds.Count];
        for (var slot = 0; slot < slots.Length; slot++)
        {
            slots[slot] = new ParadeFish(FishIdOf(index, slot), shape.SlotKinds[slot]);
        }

        return new ParadeRun(shape, anchor, slots);
    }

    private List<Spawn> DrawArrivals(int index, long start, long end)
    {
        var random = new WorldRandom(Seed, index);
        var spawns = new List<Spawn>();
        var at = start + random.Between(0, Plan.LeastGapMs);
        while (at < end)
        {
            var kind = Rules.KindOf(PickKind(random));
            if (kind.Role == FishRole.KingFish)
            {
                DrawKing(random, index, at, end, spawns);
                at += random.Between(Plan.LeastGapMs, Plan.MostGapMs);
                continue;
            }

            var count = kind.Role is FishRole.Fixed or FishRole.Ranged && kind.MaxMultiplier <= Plan.SchoolMostMultiplier && random.Chance(Plan.SchoolPercent)
                ? random.Between(Plan.SchoolLeast, Plan.SchoolMost)
                : 1;
            // A school's members swim beside the leader: its path keeps away from the edges by the widest of their shifts.
            var path = DrawPath(random, count > 1 ? SchoolInset : 0);
            var member = at;
            // A member due after the phase would arrive in the middle of the parade: the school ends with the phase.
            for (var rank = 0; rank < count && member < end; rank++)
            {
                var points = rank == 0 ? path : Shifted(path, rank);
                var fishPath = FishPath.Of(points, kind.Speed);
                var ends = member + (long)Math.Ceiling(fishPath.Duration * 1000);
                // The next phase is a parade: at its anchor every fish flees and is gone soon after.
                var until = Math.Min(ends + HitMarginMs, end + FleeMs);
                spawns.Add(new Spawn(FishIdOf(index, spawns.Count), kind.Kind, member, fishPath, ends, until));
                member += random.Between(120, 320);
            }

            at += random.Between(Plan.LeastGapMs, Plan.MostGapMs);
        }

        return Plan.LuckyPercent > 0 ? LuckOf(index, spawns) : spawns;
    }

    /// <summary>
    /// The lucky fish of normal phase <paramref name="index"/> (<see cref="LuckyFish"/>): each plain fish in arrival order, by a chance
    /// of <see cref="WorldPlan.LuckyPercent"/>, its times then uniform in [<see cref="LuckyFish.Least"/>, <see cref="LuckyFish.Most"/>] —
    /// from a stream of its own, so that the arrivals are drawn as in a world without them (a plan without luck draws none of it).
    /// </summary>
    private List<Spawn> LuckOf(int index, List<Spawn> spawns)
    {
        var random = new WorldRandom(Seed, LuckyStreams - index);
        for (var rank = 0; rank < spawns.Count; rank++)
        {
            if (Rules.KindOf(spawns[rank].Kind).Role is FishRole.Fixed or FishRole.Ranged && random.Chance(Plan.LuckyPercent))
            {
                spawns[rank] = spawns[rank] with { Lucky = random.Between(LuckyFish.Least, LuckyFish.Most) };
            }
        }

        return spawns;
    }

    /// <summary>
    /// The king and its soldiers (docs/THIET-KE-BAN-CA.md §9.1): the soldiers abreast of it, each on the king's path moved sideways,
    /// all starting together; the king comes after them in the arrival order — the client marks as its soldiers only the ones it
    /// already has when the king comes (LeaderFish1993.ts:82-88), so the narration, which keeps this order, sends them first.
    /// </summary>
    private void DrawKing(WorldRandom random, int index, long at, long end, List<Spawn> spawns)
    {
        var path = DrawPath(random, KingInset);
        var soldier = Rules.KindOf(SpecialFish.SoldierKind);
        for (var rank = 1; rank <= SpecialFish.KingSoldiers; rank++)
        {
            spawns.Add(SpawnOf(index, spawns.Count, soldier, Shifted(path, rank), at, end));
        }

        spawns.Add(SpawnOf(index, spawns.Count, Rules.KindOf(FishKinds.KingFish), path, at, end));
    }

    private static Spawn SpawnOf(int index, int rank, FishKind kind, PathPoint[] points, long at, long end)
    {
        var fishPath = FishPath.Of(points, kind.Speed);
        var ends = at + (long)Math.Ceiling(fishPath.Duration * 1000);
        return new Spawn(FishIdOf(index, rank), kind.Kind, at, fishPath, ends, Math.Min(ends + HitMarginMs, end + FleeMs));
    }

    private static long FishIdOf(int index, int rank) =>
        rank < FishIdsPerPhase ? ((long)index * FishIdsPerPhase) + rank + 1 : throw new InvalidOperationException("A phase drew more fish than its ids.");

    private int PickKind(WorldRandom random)
    {
        var roll = random.Below(_totalWeight);
        foreach (var weight in Plan.Kinds)
        {
            if (roll < weight.Weight)
            {
                return weight.Kind;
            }

            roll -= weight.Weight;
        }

        throw new InvalidOperationException("Unreachable: the weights add up to the roll's bound.");
    }

    /// <summary>
    /// A path from beyond one edge of the widest screen to beyond the opposite one: across (four in five) or up and down,
    /// either way; straight, or one curve, or two, its control points inside the screen so that it always crosses it. Whole
    /// pixels: the wire carries them as small integers, and the server's durations use exactly what the client receives.
    /// <paramref name="inset"/> keeps the crossing that much further from the edges.
    /// </summary>
    private static PathPoint[] DrawPath(WorldRandom random, int inset)
    {
        PathPoint from;
        PathPoint to;
        if (random.Chance(80))
        {
            from = new PathPoint(Screen.WidestLeft - OffScreen, random.Between(60 + inset, 660 - inset));
            to = new PathPoint(Screen.WidestRight + OffScreen, random.Between(60 + inset, 660 - inset));
        }
        else
        {
            from = new PathPoint(random.Between(100 + inset, 1180 - inset), -OffScreen);
            to = new PathPoint(random.Between(100 + inset, 1180 - inset), Screen.Height + OffScreen);
        }

        if (random.Chance(50))
        {
            (from, to) = (to, from);
        }

        var shape = random.Below(10);
        return shape switch
        {
            < 3 => [from, to],
            < 7 => [from, Control(random, from, to, 0.5, inset), to],
            _ => [from, Control(random, from, to, 0.33, inset), Control(random, from, to, 0.67, inset), to],
        };
    }

    /// <summary>A control point near the straight line from <paramref name="from"/> to <paramref name="to"/>, kept inside the screen.</summary>
    private static PathPoint Control(WorldRandom random, PathPoint from, PathPoint to, double share, int inset)
    {
        var x = from.X + ((to.X - from.X) * share) + random.Between(-250, 250);
        var y = from.Y + ((to.Y - from.Y) * share) + random.Between(-200, 200);
        return new PathPoint(Math.Round(Math.Clamp(x, 150 + inset, 1130 - inset)), Math.Round(Math.Clamp(y, 80 + inset, 640 - inset)));
    }

    /// <summary>A school's member: the leader's path moved sideways, alternately to each side, <see cref="SchoolSpacing"/> a place.</summary>
    private static PathPoint[] Shifted(PathPoint[] path, int rank)
    {
        var dx = path[^1].X - path[0].X;
        var dy = path[^1].Y - path[0].Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        var side = (rank % 2 == 1 ? 1 : -1) * ((rank + 1) / 2) * SchoolSpacing;
        var offsetX = Math.Round(-dy / length * side);
        var offsetY = Math.Round(dx / length * side);
        return [.. path.Select(point => new PathPoint(point.X + offsetX, point.Y + offsetY))];
    }
}
