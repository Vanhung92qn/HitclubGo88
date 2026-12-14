namespace Games.BanCa;

/// <summary>
/// A fish a catch takes along — a bomb's, a laser's, the king's soldier, a leader's follower, the mini boss's guard — and what it pays,
/// in bullets: a lucky fish's (a laser's only) its multiplier times its <see cref="Lucky"/>.
/// </summary>
public readonly record struct Victim(long FishId, int Kind, int Multiplier)
{
    /// <summary>The fish's times (<see cref="LuckyFish"/>), already in <see cref="Multiplier"/>: 1 for a fish that is not lucky.</summary>
    public int Lucky { get; init; } = LuckyFish.None;
}

/// <summary>
/// The special fish (docs/THIET-KE-BAN-CA.md §9.1, approved by the owner on 2026-11-07; Q6). The client holds none of these numbers:
/// its feature page (Info_TinhNang.png) says only what each does, its fish page (Info_HSC.png) the leaders' ×4 · ×6 · ×8 · ×16 · ×30.
/// <list type="bullet">
/// <item>Mực Laser (27): ×50 of its own, and a laser that kills plain fish in its beam until a budget of ×100 is spent.</item>
/// <item>Cá Bom (43): ×30 of its own, and a blast that kills plain fish on the screen until a budget drawn uniformly in ×100–×500 is spent.</item>
/// <item>Vua Cá (911): its payout starts at ×50 and grows by one with every hit that does not catch it, up to ×268; its catch takes
/// its eight soldiers (kind 11, ×18) along.</item>
/// <item>Cá Đầu Đàn (90 · 91 · 92 · 96 · 910): its own multiplier, and its catch takes its school along (parade 4).</item>
/// </list>
/// Each catch is decided on what the hit is worth in all (<see cref="CatchOdds.CatchesWorth"/>): every hit is worth exactly the
/// return on the king and the leaders, and at most the return on the squid and the bomb, whose budgets may be left unspent.
/// </summary>
public static class SpecialFish
{
    public const int SquidMultiplier = 50;

    public const int LaserBudget = 100;

    public const int BombMultiplier = 30;

    public const int BombLeastBudget = 100;

    public const int BombMostBudget = 500;

    /// <summary>What a hit on the bomb is worth: its own and the mean of its budget (the budget's draw is uniform, so the mean is exact).</summary>
    public const int BombWorth = BombMultiplier + ((BombLeastBudget + BombMostBudget) / 2);

    public const int KingFirstPayout = 50;

    public const int KingMostPayout = 268;

    public const int KingSoldiers = 8;

    /// <summary>The king's soldiers' kind: the client marks every fish of it on the screen as a soldier when a king comes (LeaderFish1993.ts:87).</summary>
    public const int SoldierKind = 11;

    /// <summary>
    /// What a hit on the squid is worth: its own, and the laser's budget — unless the shooter holds a laser already, whose catch
    /// of another squid brings no second one (the client shows one laser gun at a time).
    /// </summary>
    public static int SquidWorth(bool holdsLaser) => SquidMultiplier + (holdsLaser ? 0 : LaserBudget);

    /// <summary>What a hit on the king is worth: its payout, and each soldier still alive (the version's soldier's multiplier).</summary>
    public static int KingWorth(BanCaRules rules, int payout, int soldiersAlive)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfLessThan(payout, KingFirstPayout);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(payout, KingMostPayout);
        ArgumentOutOfRangeException.ThrowIfNegative(soldiersAlive);
        return payout + (soldiersAlive * rules.KindOf(SoldierKind).Multiplier);
    }

    /// <summary>The king's payout after <paramref name="hits"/> more hits that did not catch it.</summary>
    public static int KingPayoutAfter(int payout, int hits)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hits);
        return (int)Math.Min(KingMostPayout, (long)payout + hits);
    }

    /// <summary>The king's level on the wire (2006 <c>lvl</c>, 2055): the client's skins Lv1–Lv4 (LeaderFish1993.ts:88-110); the steps are the server's.</summary>
    public static int KingLevel(int payout) => payout switch
    {
        < 100 => 1,
        < 150 => 2,
        < 200 => 3,
        _ => 4,
    };

    /// <summary>What a hit on a school's leader is worth: its own, and each follower still alive.</summary>
    public static int LeaderWorth(BanCaRules rules, int leaderKind, IEnumerable<int> followersAlive)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(followersAlive);
        var leader = rules.KindOf(leaderKind);
        if (leader.Role != FishRole.SchoolLeader)
        {
            throw new ArgumentOutOfRangeException(nameof(leaderKind), leaderKind, "Not a school's leader.");
        }

        return leader.Multiplier + followersAlive.Sum(kind => rules.KindOf(kind).MultiplierValues.Single());
    }

    /// <summary>
    /// Whether a bomb's blast or a laser's beam kills this kind: plain fish of the version's catalogue only — never a special fish, a
    /// leader, the dragon or the golden frog (Info_TinhNang.png: "Không ảnh hưởng đến cá Tính năng đặc biệt, Thiềm Thừ và Rồng"), nor
    /// Hải Thần's mini boss, whose own rule is its armour's (Info_TranHaiThan_1.png, _2.png) and whose death the 1999 client shows only
    /// from a hit on it (a blast's catch list carries no MiniBossInfo, gfFishManager.js:144-157). Its guards are plain fish.
    /// </summary>
    public static bool Blastable(BanCaRules rules, int kind)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.HasKind(kind) && rules.KindOf(kind).Role is FishRole.Fixed or FishRole.Ranged;
    }

    /// <summary>A bomb's budget: uniform in [<see cref="BombLeastBudget"/>, <see cref="BombMostBudget"/>].</summary>
    public static int DrawBombBudget(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return BombLeastBudget + random.NextBelow(BombMostBudget - BombLeastBudget + 1);
    }

    /// <summary>
    /// A budget spent on candidates in their order: each kills its fish when what it pays — a ranged one's drawn now, as its own
    /// catch would — still fits what is left; one that does not fit is passed over, and the next tried. Candidates must be
    /// <see cref="Blastable"/>; what is left of the budget is lost.
    /// </summary>
    public static IReadOnlyList<Victim> Spend(BanCaRules rules, int budget, IEnumerable<(long FishId, int Kind)> candidates, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        return Spend(rules, budget, candidates.Select(candidate => (candidate.FishId, candidate.Kind, LuckyFish.None)), random);
    }

    /// <summary>
    /// A laser's budget spent on candidates with their times (<see cref="LuckyFish"/>; step B3b, the portal lead's Q3): a lucky fish
    /// kills when its whole pay — its multiplier drawn now, times its times — fits what is left, and then pays all of it; one that
    /// does not fit is passed over as any. A lucky fish never dies for its multiplier alone. A bomb's blast spares lucky fish: its
    /// candidates are all 1.
    /// </summary>
    public static IReadOnlyList<Victim> Spend(BanCaRules rules, int budget, IEnumerable<(long FishId, int Kind, int Lucky)> candidates, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfNegative(budget);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(random);
        var victims = new List<Victim>();
        var left = budget;
        foreach (var (fishId, kind, lucky) in candidates)
        {
            if (!Blastable(rules, kind))
            {
                throw new ArgumentException($"Fish kind {kind} is not one a blast or a beam kills.", nameof(candidates));
            }

            if (lucky is < LuckyFish.None or > LuckyFish.Most)
            {
                throw new ArgumentException($"Fish {fishId}: times {lucky}, not 1 to {LuckyFish.Most}.", nameof(candidates));
            }

            var values = rules.KindOf(kind).MultiplierValues;
            var multiplier = checked((values.Count == 1 ? values[0] : values[random.NextBelow(values.Count)]) * lucky);
            if (multiplier <= left)
            {
                victims.Add(new Victim(fishId, kind, multiplier) { Lucky = lucky });
                left -= multiplier;
            }
        }

        return victims;
    }

    /// <summary>The items in a random order, every order equally likely (Fisher–Yates on <paramref name="random"/>).</summary>
    public static List<T> Shuffled<T>(IReadOnlyList<T> items, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(random);
        var shuffled = items.ToList();
        for (var i = shuffled.Count - 1; i > 0; i--)
        {
            var j = random.NextBelow(i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }

        return shuffled;
    }
}
