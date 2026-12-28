namespace Games.Slots.Cc30;

/// <summary>
/// The virtual jackpot history of a version of the cc30 slot family (the owner, 2026-12-26: every game's history has its people, the real
/// pops and among them by time the virtual ones): each of its pools of the two tiers the popups list pops now and then for its seed and a
/// little more, a crowd name taking it. A pure function of the version, the names and the business day (<see cref="SlotVirtualBoard"/>), so
/// every host shows the same, every time.
/// </summary>
/// <remarks>
/// 🔴 Display only: no money, no row, no pool moved. The pools of the family are fed by real spins alone and stand close to their seeds, as
/// the lobby and the game show them, so a virtual pop pays close to its seed too (<see cref="GrowthBpPerDay"/>).
/// </remarks>
public static class Cc30VirtualPops
{
    /// <summary>The tiers told of, with a version's pops a day of each on average: those the popups ask for ("GRAND-MAJOR", T244/JackpotHistory.js:11).</summary>
    public static IReadOnlyDictionary<JackpotTier, double> PopsPerDay { get; } = new Dictionary<JackpotTier, double>
    {
        [JackpotTier.Major] = 2,
        [JackpotTier.Grand] = 1,
    };

    /// <summary>A pool's growth a day between two virtual pops, in parts of ten thousand of its seed.</summary>
    public const int GrowthBpPerDay = 40;

    /// <summary>
    /// The version's virtual pops from <see cref="SlotVirtualBoard.Epoch"/> through <paramref name="through"/>, in time order:
    /// <see cref="VirtualWin.Stake"/> the bet of the spin that took it — one that plays for that pool —, <see cref="VirtualWin.Description"/>
    /// the tier's name as the client reads it. None for a version without a jackpot, and none without names.
    /// </summary>
    /// <param name="dayStart">The instant a business day begins.</param>
    public static IReadOnlyList<VirtualWin> Of(ICc30Slot slot, IReadOnlyList<VirtualName> names, DateOnly through, Func<DateOnly, DateTimeOffset> dayStart)
    {
        ArgumentNullException.ThrowIfNull(slot);
        var pools = slot.Bets.All.GroupBy(slot.PoolBet).OrderBy(pool => pool.Min(bet => bet.TotalBet)).ToList();
        return
        [
            .. from tier in slot.Jackpots.Tiers
               where PopsPerDay.ContainsKey(tier)
               let popsPerDay = Shares(pools.Count, PopsPerDay[tier])
               from placed in pools.Select((pool, place) => (Bets: pool.Order(ByTotalBet).ToList(), Bet: pool.Key, Place: place))
               let pool = new VirtualPool(placed.Bets[0].TotalBet, slot.Jackpots.Seed(tier, placed.Bet), placed.Place, (int)tier, GrowthBpPerDay)
               from pop in SlotVirtualBoard.Pops(slot.GameId, popsPerDay, pool, names, through, dayStart)
               orderby pop.At
               select pop with { Stake = placed.Bets[(int)(pop.SessionId % placed.Bets.Count)].TotalBet, Description = JackpotTiers.Name(tier) },
        ];
    }

    private static readonly Comparer<CoinBet> ByTotalBet = Comparer<CoinBet>.Create((one, other) => one.TotalBet.CompareTo(other.TotalBet));

    /// <summary>A tier's pops a day shared out over the version's pools, the cheapest the most: the first, a half of it, a third of it…</summary>
    private static double[] Shares(int pools, double perDay)
    {
        double[] weights = [.. Enumerable.Range(1, pools).Select(place => 1.0 / place)];
        var all = weights.Sum();
        return [.. weights.Select(weight => perDay * weight / all)];
    }
}
