namespace Games.BanCa;

/// <summary>
/// The two jackpots of rooms 3 and 4 (docs/THIET-KE-BAN-CA.md §10.1, approved by the owner on 2026-11-07; Q7): real money in the
/// ledger, one a room, seeded and seeded again by the house when it pops, fed by a share of every bullet fired in its room.
/// A pop is drawn against the jackpot's size — a hit that may pop it does so with chance rtp × bullet / jackpot — so its expected
/// pay is the room's return of the bullet, as any fish's: a bigger jackpot pops rarer, a bigger bullet likelier.
/// </summary>
public static class BossJackpots
{
    /// <summary>
    /// Thiềm Thừ's seed (400, V343). A version's seed is its row's in game.banca_jackpot, which the store reads: Hải Thần's room 3 is
    /// 5 000 000 (V600).
    /// </summary>
    public const long Seed = 50_000_000;

    /// <summary>A bullet's share into its room's jackpot, in parts of ten thousand: 1%, rounded down.</summary>
    public const int ContributionBasisPoints = 100;

    /// <summary>The scale of a pop's draw: 2^30 parts, against a chance computed exactly from whole numbers.</summary>
    private const int PopScale = 1 << 30;

    /// <summary>What a bullet of <paramref name="bet"/> puts into its room's jackpot (rounded down: the rest stays the house's).</summary>
    public static long ContributionOf(long bet)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        return checked(bet * ContributionBasisPoints) / CatchOdds.RtpScale;
    }

    /// <summary>
    /// Whether a hit that may pop the jackpot pops it: chance <paramref name="share"/> parts of ten thousand × bullet / jackpot (at
    /// most certain), drawn to 2^-30 — the expected pay of the hit is <paramref name="share"/> of its bullet.
    /// </summary>
    public static bool Pops(long bet, long jackpot, int share, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(jackpot);
        ArgumentOutOfRangeException.ThrowIfNegative(share);
        ArgumentNullException.ThrowIfNull(random);
        var chance = Math.Min(1.0, (double)share * bet / ((double)CatchOdds.RtpScale * jackpot));
        return Draws(chance, random);
    }

    /// <summary>
    /// What a batch puts into a jackpot that is full at <paramref name="fullAt"/> (Hải Thần's gods, the portal lead's Q5 of 2026-12-15:
    /// "đầy ở X" is a ceiling): its bullets' <paramref name="share"/>, as much of it as the jackpot, holding <paramref name="held"/>
    /// under its lock, has room for. The rest stays the house's; a full jackpot takes nothing.
    /// </summary>
    public static long CappedContribution(long share, long held, long fullAt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(share);
        ArgumentOutOfRangeException.ThrowIfNegative(held);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(fullAt);
        return held >= fullAt ? 0 : Math.Min(share, fullAt - held);
    }

    /// <summary>A draw that comes true with <paramref name="chance"/> (0 to 1), to 2^-30 — rounded down: never likelier than the chance.</summary>
    internal static bool Draws(double chance, IRandomSource random) => random.NextBelow(PopScale) < (long)Math.Floor(chance * PopScale);
}

/// <summary>
/// The dragon of room 3 and its balls (Info_HuRong.png; docs §10.1): every hit on the dragon — its bullet charged as any — drops a
/// ball to its shooter with a chance that grows with the bullet's level (2% at the room's lowest, +0.5% a level: 6.5% at Thiềm Thừ's
/// tenth, 5% at Hải Thần's seventh), and a ball pays at once the room's return of the bullet over that chance (×48 at the lowest at
/// 96%): each hit returns the room's return, rounded down by less than a coin. The seventh ball of a visit is the jackpot itself: it drops by the pop's draw.
/// </summary>
public static class DragonBalls
{
    public const int ForJackpot = 7;

    /// <summary>The dragon's visit: once each normal phase, this far into it, for 42 s (gfDragon.ts:28-32).</summary>
    public const int ArrivesAtMs = 60_000;

    public const int StaysMs = 42_000;

    /// <summary>Hải Thần's client's paths for the dragon: path1..path3 (gfDragon.js:13-17), each ≈ 42 s.</summary>
    public const int Paths = 3;

    /// <summary>The warning (2044) comes this long before the dragon.</summary>
    public const int WarningMs = 4_000;

    public const int LeastChanceBasisPoints = 200;

    /// <summary>A ball the admin's order drops (docs §11): a sure drop, its pay the bullet's return (rtp × bet).</summary>
    public const int SureChanceBasisPoints = 10_000;

    public const int ChanceStepBasisPoints = 50;

    /// <summary>A ball's chance at the bullet's level, its index among the room's levels (0 the lowest), in parts of ten thousand.</summary>
    public static int ChanceOf(int levelIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(levelIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(levelIndex, Rooms.MostBetLevels);
        return LeastChanceBasisPoints + (ChanceStepBasisPoints * levelIndex);
    }

    /// <summary>What a ball pays a bullet of <paramref name="bet"/> dropped at <paramref name="chanceBasisPoints"/>: the return over the chance, rounded down.</summary>
    public static long PayOf(long bet, int chanceBasisPoints, int rtpBasisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chanceBasisPoints);
        ArgumentOutOfRangeException.ThrowIfNegative(rtpBasisPoints);
        return checked((long)rtpBasisPoints * bet) / chanceBasisPoints;
    }

    /// <summary>
    /// The info popup's "Hũ Rồng" page (<c>jpif</c>, six labels for 1 to 6 balls; F/r002/ValuePageInfo1993.ts:26-31): what that many
    /// balls pay at the room's highest level — each the return over its chance. Seven balls is the jackpot itself.
    /// </summary>
    public static IReadOnlyList<long> InfoPage(RoomRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var top = rules.Bets.Count - 1;
        var ball = PayOf(rules.Bets[top], ChanceOf(top), rules.RtpBasisPoints);
        return [.. Enumerable.Range(1, ForJackpot - 1).Select(count => checked(count * ball))];
    }

    /// <summary>Whether a hit on the dragon drops one of the first six balls: a cryptographic draw against its chance.</summary>
    public static bool Drops(int chanceBasisPoints, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return random.NextBelow(CatchOdds.RtpScale) < chanceBasisPoints;
    }
}

/// <summary>The golden frog's stages (<c>stt</c> on the wire): its armor whole, then left, right and the whole armor gone.</summary>
public enum FrogStage
{
    Armored = 0,
    LeftArmorGone = 1,
    RightArmorGone = 2,
    ArmorGone = 3,
}

/// <summary>What a hit on the golden frog did.</summary>
public enum FrogHitKind
{
    Nothing,

    /// <summary>A yin-yang coin dropped: ×3 to ×5 of the bullet.</summary>
    Coin,

    /// <summary>The frog went to its next stage, its reward paid (the first stage's as a roar over the screen's fish).</summary>
    Stage,

    /// <summary>The frog's jackpot popped: by the last stage's draw, or a critical shot at an earlier one.</summary>
    Jackpot,
}

/// <summary>A hit on the frog as decided: what happened, and the multiplier of the bullet it pays (a coin's, a stage's; none for the jackpot).</summary>
public readonly record struct FrogHit(FrogHitKind Kind, int Multiplier, bool Critical)
{
    public static FrogHit Nothing => new(FrogHitKind.Nothing, 0, false);
}

/// <summary>
/// The golden frog of room 4 (Popup_Info_HuThiemThu.png; docs §10.1). It sits in the middle of the screen; every hit on it — the
/// bullet charged as any — returns the room's return of its bullet on average:
/// <list type="bullet">
/// <item>its armor gone, the hit pops the jackpot by the pop's draw (<see cref="BossJackpots.Pops"/>) at the room's return;</item>
/// <item>otherwise, a critical shot — the pop's draw at <see cref="CriticalBasisPoints"/> — pops it at once;</item>
/// <item>otherwise a yin-yang coin, 1 in <see cref="CoinOdds"/>, ×3–×5 of the bullet;</item>
/// <item>otherwise the next stage, at what is left of the return over the stage's worth: the roar's ×60 (the screen's fish, as the
///   bomb's blast), the right armor's ×140, the whole armor's ×220.</item>
/// </list>
/// Popped, its armor comes back after <see cref="ReArmsAfterMs"/>.
/// </summary>
public static class GoldenFrog
{
    /// <summary>A critical shot's share of the return: its pop's draw at 1% of the bullet.</summary>
    public const int CriticalBasisPoints = 100;

    public const int CoinOdds = 100;

    public const int CoinLeast = 3;

    public const int CoinMost = 5;

    public const int ReArmsAfterMs = 30_000;

    /// <summary>What reaching each stage pays, in bullets: the roar's budget, then the right armor, then the whole armor.</summary>
    public static int WorthOf(FrogStage reached) => reached switch
    {
        FrogStage.LeftArmorGone => 60,
        FrogStage.RightArmorGone => 140,
        FrogStage.ArmorGone => 220,
        _ => throw new ArgumentOutOfRangeException(nameof(reached), reached, "A stage the frog reaches by a hit: 1 to 3."),
    };

    /// <summary>
    /// The stages' share of a hit that dropped no coin and was no critical shot: the return less the critical shot's and the coins'
    /// (×4 in one hit of a hundred), over the 99 hits in a hundred that drop no coin, rounded down.
    /// </summary>
    public static int StageShare(int rtpBasisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rtpBasisPoints, CriticalBasisPoints + CoinShare);
        return (int)((long)(rtpBasisPoints - CriticalBasisPoints - CoinShare) * CoinOdds / (CoinOdds - 1));
    }

    /// <summary>One hit on the frog at <paramref name="stage"/>, the jackpot holding <paramref name="jackpot"/>, a bullet of <paramref name="bet"/>.</summary>
    public static FrogHit Hit(FrogStage stage, long bet, long jackpot, int rtpBasisPoints, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        ArgumentNullException.ThrowIfNull(random);
        if (stage == FrogStage.ArmorGone)
        {
            return BossJackpots.Pops(bet, jackpot, rtpBasisPoints, random) ? new FrogHit(FrogHitKind.Jackpot, 0, Critical: false) : FrogHit.Nothing;
        }

        if (BossJackpots.Pops(bet, jackpot, CriticalBasisPoints, random))
        {
            return new FrogHit(FrogHitKind.Jackpot, 0, Critical: true);
        }

        if (random.NextBelow(CoinOdds) == 0)
        {
            return new FrogHit(FrogHitKind.Coin, CoinLeast + random.NextBelow(CoinMost - CoinLeast + 1), Critical: false);
        }

        var next = stage + 1;
        return CatchOdds.CatchesWorth(WorthOf(next), StageShare(rtpBasisPoints), random)
            ? new FrogHit(FrogHitKind.Stage, WorthOf(next), Critical: false)
            : FrogHit.Nothing;
    }

    /// <summary>The coins' share of a hit, in parts of ten thousand: their mean (×4) in one hit of a hundred.</summary>
    private const int CoinShare = CatchOdds.RtpScale * ((CoinLeast + CoinMost) / 2) / CoinOdds;
}

/// <summary>
/// The frog gun the jackpot's winner gets (Popup_Info_HuThiemThu.png; docs §10.1): <see cref="Bullets"/> free bullets for
/// <see cref="LastsMs"/>, at the room's lowest level; a fish it catches pays its multiplier times one drawn from
/// <see cref="Multipliers"/> (2005 <c>sid</c> 64 up, 2007 <c>mulier</c> down). The house pays it, as part of the prize.
/// </summary>
public static class FrogCannon
{
    public const int SkillId = 64;

    public const int Bullets = 100;

    public const int LastsMs = 300_000;

    /// <summary>The gun's multipliers and their weights: ×2 40, ×5 25, ×8 15, ×16 10, ×32 7, ×88 3 (a mean of ×9.73).</summary>
    public static IReadOnlyList<(int Multiplier, int Weight)> Multipliers { get; } = [(2, 40), (5, 25), (8, 15), (16, 10), (32, 7), (88, 3)];

    /// <summary>A catch's multiplier for the gun: drawn by weight.</summary>
    public static int DrawMultiplier(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.NextBelow(Multipliers.Sum(entry => entry.Weight));
        foreach (var (multiplier, weight) in Multipliers)
        {
            if (roll < weight)
            {
                return multiplier;
            }

            roll -= weight;
        }

        throw new InvalidOperationException("The weights did not cover the roll.");
    }
}
