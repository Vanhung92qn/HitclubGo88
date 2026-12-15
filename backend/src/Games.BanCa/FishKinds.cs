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

    /// <summary>
    /// A jackpot boss — the dragon (32, room 3), Thiềm Thừ's golden frog (64, room 4), Hải Thần's golden and silver gods (79, 39, room 4;
    /// <see cref="Gods"/>): a hit never catches it.
    /// </summary>
    Boss,

    /// <summary>
    /// Trấn Hải Thần (33, Hải Thần's parade 0): every hit may break its next armour piece, drop a fin or strike its gem — the gem
    /// catches it, and its guards still alive die with it (<see cref="MiniBoss"/>; step B3b).
    /// </summary>
    MiniBoss,
}

/// <summary>
/// One kind of fish as a version's client draws it: its speed in design pixels a second (client-side — no wire field sets it), and
/// its multiplier as the version's info page prints it (the client's code holds none). A version's kinds: its <see cref="BanCaRules"/>.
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

    /// <summary>A kind that pays one multiplier.</summary>
    public static FishKind Fixed(int kind, double speed, int multiplier) => new(kind, speed, FishRole.Fixed, multiplier, multiplier);

    /// <summary>A kind whose multiplier is drawn from a range, in steps of <see cref="RangeStep"/>.</summary>
    public static FishKind Ranged(int kind, double speed, int lowest, int highest) => new(kind, speed, FishRole.Ranged, lowest, highest);
}

/// <summary>
/// The kind numbers the family's own rules name (<see cref="SpecialFish"/>, <see cref="DragonBalls"/>, <see cref="GoldenFrog"/>): the
/// same number on every version's client. Which kinds a version's client draws, and how, is its rules' catalogue
/// (<see cref="BanCaRules.Kinds"/>): a kind no catalogue holds is dropped by the client, so nothing else may ever be spawned.
/// </summary>
public static class FishKinds
{
    public const int LaserSquid = 27;
    public const int BombFish = 43;
    public const int KingFish = 911;
    public const int KingFishSoldier = 11;
    public const int Dragon = 32;
    public const int GoldenFrog = 64;

    /// <summary>Trấn Hải Thần, Hải Thần's mini boss (gfMiniBoss33.js): its guards are <see cref="MiniBoss.GuardKinds"/>.</summary>
    public const int MiniBoss = 33;

    /// <summary>Thần Vàng, the golden god of Hải Thần's room 4 (GoldenGodConfig1999.js:126-129: BOSS_CONFIG.GOLDEN_GOD): <see cref="Gods"/>.</summary>
    public const int GoldenGod = 79;

    /// <summary>Thần Bạc, the silver god of Hải Thần's room 4 (GoldenGodConfig1999.js:126-129: BOSS_CONFIG.SILVER_GOD).</summary>
    public const int SilverGod = 39;
}
