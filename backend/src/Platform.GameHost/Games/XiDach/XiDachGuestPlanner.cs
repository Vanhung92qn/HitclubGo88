using Games.XiDach;
using Platform.Infrastructure.Games.XiDach;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XiDach;

/// <summary>
/// What a public table's guests do at its next round's opening (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q24, Q26): who leaves, who comes
/// with what wallet, who bets what and when its bet shows. Pure: what the opening sees of the table, the crowd's names the game's seats hold now
/// (<see cref="Bots.CrowdNames"/>), the day's fullness and a random source in; the plan out. The store applies it under the table's lock, keeping a
/// seat free and three guests at most whatever the plan asks.
/// </summary>
internal static class XiDachGuestPlanner
{
    /// <summary>A guest bets in this share of rounds, in percent (Q26: about 85 %).</summary>
    public const int BetsPercent = 85;

    /// <summary>A guest's bet in stakes of the table (Q26: 1 to 20), the amounts people pick.</summary>
    public static readonly IReadOnlyList<int> BetStakes = [1, 2, 3, 4, 5, 6, 8, 10, 12, 15, 20];

    /// <summary>When a guest's bet shows: 2 to 12 s after the betting opens (§19.3), in tenths.</summary>
    public static readonly TimeSpan EarliestShown = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan LatestShown = TimeSpan.FromSeconds(12);

    /// <summary>A guest whose wallet falls under this many stakes of the table leaves (§19.3).</summary>
    public const int LeavesUnderStakes = 10;

    /// <summary>The wallets a guest comes with, by the table's tier (Q26): 1K 2–20 M, 100K 50–500 M, 1M 500 M–5 B, evenly on a log scale.</summary>
    public static (long Least, long Most) WalletBand(long stake) => stake switch
    {
        <= 1_000 => (2_000_000, 20_000_000),
        <= 100_000 => (50_000_000, 500_000_000),
        _ => (500_000_000, 5_000_000_000),
    };

    /// <summary>
    /// How many guests a table with a player wants at <paramref name="fullness"/> of the day (BotAudience.OfDay: 0.28 in the small hours, 1 at the
    /// evening's peak): one at the quietest, three at the peak (Q24: 1 to 3).
    /// </summary>
    public static int Wanted(double fullness) => Math.Clamp(1 + (int)Math.Round(2 * (fullness - 0.28) / 0.72), 1, XiDachRoundStore.MostGuests);

    /// <summary>
    /// The plan for the table <paramref name="sight"/> shows: no player, every guest leaves; otherwise a guest no longer held by the game's seats
    /// (<paramref name="held"/>: its stay is over) or too poor leaves, the newest leave while more sit than the hour and the free seats want, and
    /// names held and seated nowhere come, in a random order, with wallets of the table's tier; then each guest bets in
    /// <paramref name="betsPercent"/> of rounds (<see cref="BetsPercent"/>, or the bot settings') — what its wallet holds of a picked amount,
    /// never less than the stake — shown 2 to 12 s in.
    /// </summary>
    public static XiDachGuestPlan Plan(
        XiDachGuestSight sight, IReadOnlySet<long> held, double fullness, IRandomSource random, int betsPercent = BetsPercent)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(random);
        var stake = sight.Table.Stake;
        if (sight.Players == 0)
        {
            return new XiDachGuestPlan([.. sight.Seated.Select(guest => guest.PlayerId)], [], []);
        }

        var wanted = Math.Min(Wanted(fullness), Math.Max(0, sight.Table.Capacity - 1 - sight.Players));
        var leaving = new List<long>();
        var staying = new List<XiDachGuestRow>();
        foreach (var guest in sight.Seated)
        {
            if (held.Contains(guest.PlayerId) && guest.WalletShown >= LeavesUnderStakes * stake)
            {
                staying.Add(guest);
            }
            else
            {
                leaving.Add(guest.PlayerId);
            }
        }

        // The newest go first: those seated longest keep their seats.
        while (staying.Count > wanted)
        {
            leaving.Add(staying[^1].PlayerId);
            staying.RemoveAt(staying.Count - 1);
        }

        var seatedHere = sight.Seated.Select(guest => guest.PlayerId).ToHashSet();
        var candidates = held.Where(name => !seatedHere.Contains(name) && !sight.Elsewhere.Contains(name)).Order().ToList();
        Shuffle(candidates, random);
        var coming = new List<XiDachGuestRow>();
        foreach (var name in candidates)
        {
            if (staying.Count + coming.Count >= wanted)
            {
                break;
            }

            coming.Add(new XiDachGuestRow(name, sight.Clock, Wallet(stake, random)));
        }

        var bets = new List<XiDachGuestBetPlan>();
        foreach (var guest in staying.Concat(coming))
        {
            if (Pick(random, 100) >= betsPercent)
            {
                continue;
            }

            var amount = Math.Min(BetStakes[Pick(random, BetStakes.Count)] * stake, guest.WalletShown / stake * stake);
            if (amount < stake)
            {
                continue;
            }

            var tenths = (int)((LatestShown - EarliestShown).TotalSeconds * 10);
            bets.Add(new XiDachGuestBetPlan(guest.PlayerId, amount, EarliestShown + TimeSpan.FromSeconds(Pick(random, tenths + 1) / 10.0)));
        }

        return new XiDachGuestPlan(leaving, coming, bets);
    }

    /// <summary>A wallet of the table's tier: evenly on a log scale over <see cref="WalletBand"/>, in whole thousands.</summary>
    public static long Wallet(long stake, IRandomSource random)
    {
        var (least, most) = WalletBand(stake);
        const int Steps = 1_000_000;
        var at = Pick(random, Steps + 1) / (double)Steps;
        var wallet = (long)Math.Exp(Math.Log(least) + (at * (Math.Log(most) - Math.Log(least))));
        return Math.Clamp(wallet / 1_000 * 1_000, least, most);
    }

    private static void Shuffle(List<long> names, IRandomSource random)
    {
        for (var index = names.Count - 1; index > 0; index--)
        {
            var other = Pick(random, index + 1);
            (names[index], names[other]) = (names[other], names[index]);
        }
    }

    private static int Pick(IRandomSource random, int exclusiveMax)
    {
        var pick = random.NextBelow(exclusiveMax);
        return pick >= 0 && pick < exclusiveMax ? pick : throw new InvalidOperationException($"The random source drew {pick}, outside [0, {exclusiveMax}).");
    }
}
