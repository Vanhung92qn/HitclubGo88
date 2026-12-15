namespace Games.BanCa;

/// <summary>
/// The gods of Hải Thần's room 4, "Đón Lộc Thần Tiền" (docs/THIET-KE-BAN-CA.md §2.9; plan approved by the portal lead on 2026-12-15):
/// once each normal phase, <see cref="ArrivesAtMs"/> into it, a god swims the screen — the golden one (79) or the silver one (39), as
/// likely — and every hit on it, its bullet charged as any, returns the room's return on average (<see cref="GoldenGod"/>,
/// <see cref="SilverGod"/>). A god is never caught: it pops its jackpot or swims out. One god at a time at a desk: the client holds one
/// (GodManager1999.js:23, 86-99), and every god leaves before the parade that would chase it off (gfFishManager.js:34-35, 216-220).
/// </summary>
public static class Gods
{
    /// <summary>A god comes this far into a normal phase, as the dragon does in room 3.</summary>
    public const int ArrivesAtMs = 60_000;

    /// <summary>Its warning (2044) comes this long before it.</summary>
    public const int WarningMs = 4_000;

    /// <summary>The share of the visits that are the golden god's, in percent: the rest are the silver god's.</summary>
    public const int GoldenPercent = 50;

    /// <summary>
    /// The golden god's paths on the wire: <c>ip</c> 1 to 12, the client's path <c>ip</c> or <c>ip − 6</c>, mirrored by its seat
    /// (GoldenGod1999.js:42-49, 83-98).
    /// </summary>
    public const int GoldenPaths = 12;

    /// <summary>The client's frames a second along the golden god's paths (GoldenGod1999.js:69).</summary>
    public const int GoldenFramesPerSecond = 30;

    /// <summary>The silver god's time across the screen: its <c>dur</c>, from which the client takes its speed (SilverGod1999.js:15-20).</summary>
    public const int SilverStaysMs = 45_000;

    /// <summary>
    /// The frames of the client's six golden paths, path1 to path6 (SG/_frompack/GodCacheData_6beadcf9.json, counted on 2026-12-15): the
    /// client's god dies at the end of its path or of its <c>dur</c>, whichever comes first (GoldenGod1999.js:121-133).
    /// </summary>
    public static IReadOnlyList<int> GoldenPathFrames { get; } = [1904, 1869, 1614, 1602, 1618, 1990];

    /// <summary>The longest visit, the golden god's longest path: every visit ends before its phase does (<see cref="FishSchedule"/>).</summary>
    public static int LongestMs { get; } = Math.Max(GoldenPathFrames.Max(frames => GoldenDurationOf(frames)), SilverStaysMs);

    /// <summary>The golden god's <c>dur</c> on wire path <paramref name="path"/> (1 to 12): its client path's length, rounded down to the millisecond.</summary>
    public static int GoldenDurationMs(int path)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(path, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(path, GoldenPaths);
        return GoldenDurationOf(GoldenPathFrames[(path > GoldenPathFrames.Count ? path - GoldenPathFrames.Count : path) - 1]);
    }

    private static int GoldenDurationOf(int frames) => frames * 1_000 / GoldenFramesPerSecond;
}

/// <summary>What a hit on a god did.</summary>
public enum GodHitKind
{
    Nothing,

    /// <summary>The golden god dropped one of its items (2042): its multiplier of the bullet.</summary>
    Item,

    /// <summary>The god's jackpot popped (2043): the whole of it.</summary>
    Jackpot,
}

/// <summary>A hit on a god as decided: what happened, and the item it dropped (its ItemID and multiplier; none for the rest).</summary>
public readonly record struct GodHit(GodHitKind Kind, int ItemId, int Multiplier)
{
    public static GodHit Nothing => new(GodHitKind.Nothing, 0, 0);

    public static GodHit Jackpot => new(GodHitKind.Jackpot, 0, 0);
}

/// <summary>
/// Thần Vàng (79; 1999_info_huvang.png: "a random reward in the pot, or the whole pot" — "Lên đến x10", "Lên đến x100", "NỔ HŨ VÀNG").
/// Every hit draws first one of seven items or none, then, if none, the pop:
/// <list type="bullet">
/// <item>item i pays its multiplier of the bullet; its chance is its part of the items' budget × the budget / its multiplier, so the
///   items return their budget exactly — the room's return less the pop's (<see cref="ItemShare"/>); the house pays them (the
///   portal lead's Q1), the jackpot does not move;</item>
/// <item>a hit that dropped none pops the golden jackpot with chance the pop's share over the hits that drop none × bullet / jackpot
///   (<see cref="PopShare"/>): the pop returns its share exactly (the frog's <see cref="GoldenFrog.StageShare"/> does the same).</item>
/// </list>
/// The picture's two cells are items 1–3 ("Lên đến x10") and 4–7 ("Lên đến x100"); the client draws each item by its ItemID
/// (GoldenGodConfig1999.js:17-53) and pays the server's GoldReward (GodEffectLayer1999.js:87-99).
/// </summary>
public static class GoldenGod
{
    /// <summary>The pop's share of a hit, in parts of ten thousand, at most the room's return.</summary>
    public const int PopBasisPoints = 1_000;

    /// <summary>The scale of the items' draw: 100 parts of the budget × 10 000 of the return × the multipliers' least common multiple.</summary>
    public const int ItemDraw = 100 * CatchOdds.RtpScale * MultiplierLcm;

    /// <summary>The least common multiple of the items' multipliers: every item's line is a whole number.</summary>
    private const int MultiplierLcm = 600;

    /// <summary>
    /// The seven items, by ItemID (1999_item_1..7.png: an oval coin, a round coin, a jade cabbage, a string of coins, an ingot, a bag of
    /// money, a heap of ingots): the multiple of the bullet each pays and its part, in hundredths, of the items' budget.
    /// </summary>
    public static IReadOnlyList<(int ItemId, int Multiplier, int BudgetPercent)> Items { get; } =
    [
        (1, 2, 25), (2, 4, 20), (3, 10, 15), (4, 20, 12), (5, 40, 10), (6, 60, 10), (7, 100, 8),
    ];

    /// <summary>The pop's share of a hit at the room's return <paramref name="rtpBasisPoints"/>.</summary>
    public static int PopShare(int rtpBasisPoints)
    {
        CheckReturn(rtpBasisPoints);
        return Math.Min(PopBasisPoints, rtpBasisPoints);
    }

    /// <summary>The items' share of a hit: the return less the pop's.</summary>
    public static int ItemShare(int rtpBasisPoints) => rtpBasisPoints - PopShare(rtpBasisPoints);

    /// <summary>The multiple of the bullet item <paramref name="itemId"/> pays.</summary>
    public static int MultiplierOf(int itemId) =>
        itemId is >= 1 and <= 7 ? Items[itemId - 1].Multiplier : throw new ArgumentOutOfRangeException(nameof(itemId), itemId, "The client draws items 1 to 7.");

    /// <summary>Item <paramref name="itemId"/>'s line in <see cref="ItemDraw"/>: its chance × the draw, exactly.</summary>
    public static int LineOf(int itemId, int rtpBasisPoints)
    {
        var multiplier = MultiplierOf(itemId);
        return Items[itemId - 1].BudgetPercent * ItemShare(rtpBasisPoints) * (MultiplierLcm / multiplier);
    }

    /// <summary>The draws of <see cref="ItemDraw"/> that drop no item.</summary>
    public static int NoItemLine(int rtpBasisPoints) => ItemDraw - Items.Sum(item => LineOf(item.ItemId, rtpBasisPoints));

    /// <summary>One hit on the golden god, its jackpot holding <paramref name="jackpot"/>, a bullet of <paramref name="bet"/>.</summary>
    public static GodHit Hit(long bet, long jackpot, int rtpBasisPoints, IRandomSource random)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(jackpot);
        ArgumentNullException.ThrowIfNull(random);
        var roll = random.NextBelow(ItemDraw);
        foreach (var (itemId, multiplier, _) in Items)
        {
            var line = LineOf(itemId, rtpBasisPoints);
            if (roll < line)
            {
                return new GodHit(GodHitKind.Item, itemId, multiplier);
            }

            roll -= line;
        }

        return BossJackpots.Draws(PopChance(bet, jackpot, rtpBasisPoints), random) ? GodHit.Jackpot : GodHit.Nothing;
    }

    /// <summary>
    /// The pop's chance on a hit that dropped no item (at most certain): the pop's share × bullet / jackpot over the hits that drop
    /// none, so that over every hit the pop returns its share of the bullet.
    /// </summary>
    public static double PopChance(long bet, long jackpot, int rtpBasisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bet);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(jackpot);
        return Math.Min(1.0, (double)PopShare(rtpBasisPoints) * bet * ItemDraw / ((double)CatchOdds.RtpScale * jackpot * NoItemLine(rtpBasisPoints)));
    }

    private static void CheckReturn(int rtpBasisPoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(rtpBasisPoints);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rtpBasisPoints, CatchOdds.RtpScale);
    }
}

/// <summary>
/// Thần Bạc (39; 1999_info_hubac.png: "a chance to win the whole of it when shooting the silver god"): every hit pops the silver
/// jackpot with chance the room's return × bullet / jackpot (<see cref="BossJackpots.Pops"/>), as the frog's last stage does.
/// </summary>
public static class SilverGod
{
    /// <summary>One hit on the silver god, its jackpot holding <paramref name="jackpot"/>, a bullet of <paramref name="bet"/>.</summary>
    public static GodHit Hit(long bet, long jackpot, int rtpBasisPoints, IRandomSource random) =>
        BossJackpots.Pops(bet, jackpot, rtpBasisPoints, random) ? GodHit.Jackpot : GodHit.Nothing;
}
