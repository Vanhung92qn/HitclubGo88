namespace Games.BanCa;

/// <summary>What catching a fish of a kind does beyond paying its multiplier (docs/HOP-DONG-BAN-CA.md §5.7, §9).</summary>
public enum FishRole
{
    /// <summary>Pays one fixed multiplier of the bullet's bet.</summary>
    Fixed,

    /// <summary>Pays a multiplier drawn when it is caught, from its range (the info page's "x20~x60").</summary>
    Ranged,

    /// <summary>Mực Laser (27): its catch grants the laser gun (docs/THIET-KE-BAN-CA.md §9, second batch).</summary>
    LaserSquid,

    /// <summary>Cá Bom (43): its catch blows up the fish around it (second batch).</summary>
    BombFish,

    /// <summary>Vua Cá (911): its payout grows with every hit; its catch takes its soldiers (kind 11) along (second batch).</summary>
    KingFish,

    /// <summary>Cá Đầu Đàn (90, 91, 92, 96, 910): its catch takes its school along (second batch).</summary>
    SchoolLeader,

    /// <summary>A jackpot boss — the dragon (32, room 3) or the golden frog (64, room 4): a hit never catches it.</summary>
    Boss,
}

/// <summary>
/// One kind of fish as the client draws it: its speed in design pixels a second (client-side, NodePoolConfig1993.ts:35-315 — no
/// wire field sets it), and its multiplier as the info page prints it (Info_HSC.png; the client's code holds none).
/// </summary>
public sealed class FishKind
{
    /// <summary>A ranged multiplier is drawn among the multiples of this step in its range (Q6).</summary>
    public const int RangeStep = 10;

    private readonly int[]? _values;

    /// <param name="multiplier">The fixed multiplier, or the lowest of a range; 0 where the info page prints none.</param>
    /// <param name="maxMultiplier">The highest of a range; equal to <paramref name="multiplier"/> for a fixed one.</param>
    public FishKind(int kind, double speed, FishRole role, int multiplier, int maxMultiplier)
    {
        Kind = kind;
        Speed = speed;
        Role = role;
        Multiplier = multiplier;
        MaxMultiplier = maxMultiplier;
        _values = role switch
        {
            FishRole.Fixed => [multiplier],
            FishRole.Ranged => [.. Enumerable.Range(0, ((maxMultiplier - multiplier) / RangeStep) + 1).Select(step => multiplier + (step * RangeStep))],
            _ => null,
        };
        MultiplierSum = _values?.Sum(value => (long)value) ?? 0;
    }

    public int Kind { get; }

    public double Speed { get; }

    public FishRole Role { get; }

    public int Multiplier { get; }

    public int MaxMultiplier { get; }

    /// <summary>The multipliers a catch may pay, each equally likely: one for a fixed kind, the range by steps of ten.</summary>
    public IReadOnlyList<int> MultiplierValues => _values ?? throw new NotSupportedException($"Fish kind {Kind} ({Role}) pays no plain multiplier.");

    /// <summary>The sum of <see cref="MultiplierValues"/>; 0 for a kind that pays none.</summary>
    public long MultiplierSum { get; }
}

/// <summary>
/// Every kind the client can draw (docs/HOP-DONG-BAN-CA.md §5.7). A kind with no client config is dropped by the client
/// (NodePoolConfig1993.ts:399-402), so nothing else may ever be spawned.
/// </summary>
public static class FishKinds
{
    public const int LaserSquid = 27;
    public const int BombFish = 43;
    public const int KingFish = 911;
    public const int KingFishSoldier = 11;
    public const int Dragon = 32;
    public const int GoldenFrog = 64;

    /// <summary>The info page's ranges, in steps of ten: "x20~x60", "x30~x100", "x60~x200", "x100~x500".</summary>
    private static readonly FishKind[] Kinds =
    [
        Fixed(0, 100.5, 2),
        Fixed(1, 100.5, 3),
        Fixed(2, 80.4, 4),
        Fixed(3, 80.4, 5),
        Fixed(4, 40.2, 6),
        Fixed(5, 80.4, 7),
        Fixed(6, 80.4, 8),
        Fixed(7, 60.3, 9),
        Fixed(8, 60.3, 10),
        Fixed(9, 60.3, 12),
        Fixed(10, 60.3, 15),
        Fixed(11, 60.3, 18),
        Fixed(12, 60.3, 20),
        Fixed(13, 20.1, 25),
        Fixed(14, 40.2, 30),
        Ranged(15, 40.2, 20, 60),
        Fixed(16, 60.3, 50),
        Ranged(17, 40.2, 30, 100),
        Fixed(18, 40.2, 80),
        Fixed(19, 40.2, 100),
        Ranged(20, 40.2, 60, 200),
        Fixed(21, 40.2, 150),
        Fixed(22, 20.1, 180),
        Fixed(23, 20.1, 220),
        Ranged(24, 20.1, 100, 500),
        Fixed(25, 20.1, 300),
        new(LaserSquid, 20.1, FishRole.LaserSquid, 0, 0),
        Ranged(30, 20.1, 100, 500),
        Ranged(31, 20.1, 100, 500),
        new(BombFish, 20.1, FishRole.BombFish, 0, 0),
        new(KingFish, 60.3, FishRole.KingFish, 0, 0),
        // The school leaders' own multipliers: the info page's "Cá đặc biệt" row in its order, each twice its school's fish.
        new(90, 100.5, FishRole.SchoolLeader, 4, 4),
        new(91, 100.5, FishRole.SchoolLeader, 6, 6),
        new(92, 80.4, FishRole.SchoolLeader, 8, 8),
        new(96, 80.4, FishRole.SchoolLeader, 16, 16),
        new(910, 60.3, FishRole.SchoolLeader, 30, 30),
        // Bosses move by their own animation (gfDragon.ts:28-32), or not at all (the frog): no speed.
        new(Dragon, 0, FishRole.Boss, 0, 0),
        new(GoldenFrog, 0, FishRole.Boss, 0, 0),
    ];

    private static readonly Dictionary<int, FishKind> ByKind = Kinds.ToDictionary(kind => kind.Kind);

    public static IReadOnlyList<FishKind> All => Kinds;

    public static FishKind Of(int kind) =>
        ByKind.TryGetValue(kind, out var found) ? found : throw new ArgumentOutOfRangeException(nameof(kind), kind, "The client draws no such fish.");

    public static bool Exists(int kind) => ByKind.ContainsKey(kind);

    private static FishKind Fixed(int kind, double speed, int multiplier) => new(kind, speed, FishRole.Fixed, multiplier, multiplier);

    private static FishKind Ranged(int kind, double speed, int lowest, int highest) => new(kind, speed, FishRole.Ranged, lowest, highest);
}
