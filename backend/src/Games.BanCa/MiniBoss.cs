namespace Games.BanCa;

/// <summary>
/// Trấn Hải Thần's armour as the 1999 client numbers it (its ItemID, gfMiniBoss33.js:298-351; the rule pages Info_TranHaiThan_1.png
/// and Info_TranHaiThan_2.png): a fin drops off a hit and changes nothing; the four pieces break once each, in
/// <see cref="MiniBoss.BreakOrder"/>; the gem is the weak point — struck, the boss dies.
/// </summary>
public enum MiniBossItem
{
    None = 0,

    /// <summary>A fish scale (×2–×10): the client drops a fin (MINIBOSS_DROP_FIN) and the boss stays as it was (only ItemID > 1 counts, :353).</summary>
    Fin = 1,

    /// <summary>The golden bracer (×60): the client's shoulder (U.Shoulder) and its arm.</summary>
    Shoulder = 2,

    /// <summary>The golden helmet (×30): the client's hat (U.Hat).</summary>
    Hat = 3,

    /// <summary>The golden trident (×90).</summary>
    Trident = 4,

    /// <summary>The golden shield (×120).</summary>
    Shield = 5,

    /// <summary>The soul gem (×150), the weak point: struck, the boss dies and its guards still alive with it.</summary>
    Gem = 6,
}

/// <summary>What one hit on the boss did — nothing, a fin, its next piece broken or its gem struck — and the multiplier of the bullet it pays.</summary>
public readonly record struct MiniBossHit(MiniBossItem Item, int Multiplier)
{
    public static MiniBossHit Nothing => default;

    /// <summary>Whether the hit caught the boss: its gem struck. Its guards still alive die with it, each paying its own multiplier.</summary>
    public bool Dies => Item == MiniBossItem.Gem;
}

/// <summary>
/// Trấn Hải Thần, Hải Thần's mini boss (33; docs/THIET-KE-BAN-CA.md §2.8, approved by the portal lead on 2026-12-15). The rule pages
/// say what it does — it marches in a parade with its four guards (×5 · ×20 · ×40 · ×80), its armour breaks in order, the fewer pieces
/// left the easier it dies, its killer takes a reward for each guard — and the multipliers of its pieces; the client holds no odds.
/// Every hit on it picks one of three outcomes by fixed weights out of <see cref="WeightScale"/> — a fin (<see cref="FinWeight"/>),
/// the gem (<see cref="GemWeights"/>, by the pieces already broken), the next piece (the rest) — then draws that outcome as a fish
/// worth what it pays (<see cref="CatchOdds.CatchesWorth"/>): each hit is worth exactly the room's return, at every stage and with any
/// guards alive. The weights only say how soon the boss tends to die.
/// </summary>
public static class MiniBoss
{
    public const int Kind = FishKinds.MiniBoss;

    /// <summary>The weights' scale: an outcome of weight w is picked by w hits in a hundred.</summary>
    public const int WeightScale = 100;

    /// <summary>A fin's weight, at every stage.</summary>
    public const int FinWeight = 6;

    public const int FinLeast = 2;

    public const int FinMost = 10;

    /// <summary>The gem's multiplier, its guards' own on top (<see cref="GemWorth"/>).</summary>
    public const int GemMultiplier = 150;

    /// <summary>The fin's values, each equally likely: <see cref="FinLeast"/> to <see cref="FinMost"/>.</summary>
    private const int FinValues = FinMost - FinLeast + 1;

    /// <summary>The sum of the fin's values.</summary>
    private const int FinSum = (FinLeast + FinMost) * FinValues / 2;

    /// <summary>The four guards, one of each kind in parade 0's slots 1 to 4 (the auto-fire popup: 34 ×80, 35 ×20, 36 ×5, 37 ×40).</summary>
    public static IReadOnlyList<int> GuardKinds { get; } = [34, 35, 36, 37];

    /// <summary>The order the pieces break in (the rule page's; the client aims at them so, gfMiniBoss33.js:514-533): then the gem.</summary>
    public static IReadOnlyList<MiniBossItem> BreakOrder { get; } = [MiniBossItem.Shield, MiniBossItem.Trident, MiniBossItem.Shoulder, MiniBossItem.Hat];

    /// <summary>The gem's weight by the pieces already broken, 0 to 4: the fewer left, the likelier — with none left, every hit but a fin's.</summary>
    public static IReadOnlyList<int> GemWeights { get; } = [4, 8, 15, 30, 94];

    /// <summary>A piece's multiplier, or the gem's (Info_TranHaiThan_2.png).</summary>
    public static int MultiplierOf(MiniBossItem item) => item switch
    {
        MiniBossItem.Shield => 120,
        MiniBossItem.Trident => 90,
        MiniBossItem.Shoulder => 60,
        MiniBossItem.Hat => 30,
        MiniBossItem.Gem => GemMultiplier,
        _ => throw new ArgumentOutOfRangeException(nameof(item), item, "A piece of the armour, or the gem."),
    };

    /// <summary>What a hit breaks next with <paramref name="broken"/> pieces already broken: a piece, or with none left the gem.</summary>
    public static MiniBossItem NextOf(int broken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(broken);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(broken, BreakOrder.Count);
        return broken < BreakOrder.Count ? BreakOrder[broken] : MiniBossItem.Gem;
    }

    /// <summary>
    /// The items still on the boss with <paramref name="broken"/> pieces broken, in their numbers' order: the four pieces not broken yet,
    /// then the gem (the 1999 client drops every other of 2..6 when the boss comes, gfMiniBoss33.js:182-185).
    /// </summary>
    public static IReadOnlyList<int> ItemsLeft(int broken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(broken);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(broken, BreakOrder.Count);
        var gone = BreakOrder.Take(broken).ToHashSet();
        return [.. new[] { MiniBossItem.Shoulder, MiniBossItem.Hat, MiniBossItem.Trident, MiniBossItem.Shield, MiniBossItem.Gem }
            .Where(item => !gone.Contains(item)).Select(item => (int)item)];
    }

    /// <summary>What striking the gem is worth: its own and each guard still alive (the version's guard's multiplier).</summary>
    public static int GemWorth(BanCaRules rules, IEnumerable<int> guardsAlive)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(guardsAlive);
        var seen = new HashSet<int>();
        var worth = GemMultiplier;
        foreach (var guard in guardsAlive)
        {
            if (!GuardKinds.Contains(guard) || !seen.Add(guard))
            {
                throw new ArgumentException($"Fish kind {guard} is not a guard, or comes twice.", nameof(guardsAlive));
            }

            worth += rules.KindOf(guard).MultiplierValues.Single();
        }

        return worth;
    }

    /// <summary>One hit on the boss with <paramref name="broken"/> pieces broken, its gem worth <paramref name="gemWorth"/> (<see cref="GemWorth"/>).</summary>
    public static MiniBossHit Hit(int broken, int gemWorth, int rtpBasisPoints, IRandomSource random)
    {
        var next = NextOf(broken);
        ArgumentOutOfRangeException.ThrowIfLessThan(gemWorth, GemMultiplier);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(gemWorth, CatchOdds.MostMultiplier);
        ArgumentOutOfRangeException.ThrowIfNegative(rtpBasisPoints);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rtpBasisPoints, CatchOdds.RtpScale);
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.NextBelow(WeightScale);
        if (roll < FinWeight)
        {
            // A fish of FinValues multipliers, each equally likely: caught with rtp · count / (10000 · their sum), as CatchOdds.Odds.
            return random.NextBelow(CatchOdds.RtpScale * FinSum) < rtpBasisPoints * FinValues
                ? new MiniBossHit(MiniBossItem.Fin, FinLeast + random.NextBelow(FinValues))
                : MiniBossHit.Nothing;
        }

        if (roll < FinWeight + GemWeights[broken])
        {
            return CatchOdds.CatchesWorth(gemWorth, rtpBasisPoints, random) ? new MiniBossHit(MiniBossItem.Gem, GemMultiplier) : MiniBossHit.Nothing;
        }

        return CatchOdds.CatchesWorth(MultiplierOf(next), rtpBasisPoints, random) ? new MiniBossHit(next, MultiplierOf(next)) : MiniBossHit.Nothing;
    }
}
