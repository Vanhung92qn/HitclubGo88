namespace Games.Slots.Cc30;

/// <summary>
/// The family's four jackpots, ascending. The client names a pool <c>"&lt;game&gt;_&lt;betKey&gt;_&lt;TYPE&gt;"</c> (Jackpot.ts:117-120)
/// with TYPE one of <see cref="JackpotTiers.Name"/>; a version may run fewer (docs/HOP-DONG-SLOT-CC30.md §10, §15.9).
/// </summary>
public enum JackpotTier : short
{
    Mini = 1,
    Minor = 2,
    Major = 3,
    Grand = 4,
}

public static class JackpotTiers
{
    /// <summary>The tiers, ascending.</summary>
    public static IReadOnlyList<JackpotTier> All { get; } = [JackpotTier.Mini, JackpotTier.Minor, JackpotTier.Major, JackpotTier.Grand];

    /// <summary>The tier's name in the client's pool keys.</summary>
    public static string Name(JackpotTier tier) => tier switch
    {
        JackpotTier.Mini => "MINI",
        JackpotTier.Minor => "MINOR",
        JackpotTier.Major => "MAJOR",
        JackpotTier.Grand => "GRAND",
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Not a jackpot tier."),
    };
}

/// <summary>A jackpot a step pops: its tier, and what the house adds on top of what the pool holds (Na Tra's "Thưởng Thêm").</summary>
/// <param name="Tier">The pool of the step's bet level that pops: it pays all it holds and goes back to its seed.</param>
/// <param name="Boost">Paid by the house, not the pool; zero for most pops.</param>
public sealed record JackpotPop(JackpotTier Tier, long Boost);

/// <summary>
/// A version's jackpots: one pool per (bet level, tier), each refilled to a seed of so many coins of its bet level, and fed
/// a share of each paid spin's bet (docs/THIET-KE-SLOT-CC30.md Q3). Data, read the same way by every version.
/// </summary>
public sealed class JackpotLadder
{
    private readonly Dictionary<JackpotTier, (long SeedCoins, int ContributionBp)> _tiers;

    /// <param name="tiers">Each tier the version runs: its seed in coins of the bet level, and its share of a paid spin's bet in parts of ten thousand.</param>
    public JackpotLadder(IEnumerable<(JackpotTier Tier, long SeedCoins, int ContributionBp)> tiers)
    {
        ArgumentNullException.ThrowIfNull(tiers);
        _tiers = [];
        foreach (var (tier, seedCoins, contributionBp) in tiers)
        {
            if (seedCoins < 1 || contributionBp < 0 || !_tiers.TryAdd(tier, (seedCoins, contributionBp)))
            {
                throw new ArgumentException("Each tier once, with a seed above zero and a share not below zero.", nameof(tiers));
            }
        }

        if (_tiers.Count == 0 || _tiers.Values.Sum(entry => entry.ContributionBp) >= PayRates.Scale)
        {
            throw new ArgumentException("A version has a jackpot, fed less than the whole bet.", nameof(tiers));
        }

        Tiers = [.. _tiers.Keys.Order()];
    }

    private JackpotLadder()
    {
        _tiers = [];
        Tiers = [];
    }

    /// <summary>
    /// A version that runs NO jackpot: its client reads no pool key, its lobby tile shows no row, and it keeps no row of
    /// game.cc30_slot_pool — so a paid spin of it feeds nothing and can pop nothing, and the whole bet less what it pays goes
    /// to the house (Khủng Long 9809, whose bundle has no Jackpot class and whose tile's jackPotType is empty:
    /// docs/cong/go88/HOP-DONG-KHUNG-LONG.md §7). Every reader of a ladder already answers for an empty one — the join's
    /// jackpots, the trial's trialJpl and the jackpot history all come out empty, and the session store's pool loop runs no
    /// turn — so this is the only thing the family needed for such a version.
    /// </summary>
    public static JackpotLadder None { get; } = new();

    /// <summary>The tiers the version runs, ascending.</summary>
    public IReadOnlyList<JackpotTier> Tiers { get; }

    /// <summary>What the tier's pool of this bet goes back to after a pop: so many coins of the bet level.</summary>
    public long Seed(JackpotTier tier, CoinBet bet) => checked(_tiers[tier].SeedCoins * bet.Coin);

    /// <summary>The seed in coins, the same at every bet level.</summary>
    public long SeedCoins(JackpotTier tier) => _tiers[tier].SeedCoins;

    /// <summary>The tier's share of a paid spin's bet, in parts of ten thousand.</summary>
    public int ContributionBp(JackpotTier tier) => _tiers[tier].ContributionBp;

    /// <summary>
    /// What a paid spin of this bet feeds the tier's pool: its share, rounded down. What the rounding leaves stays with the
    /// house (CLAUDE.md rule 8): the house account is named, and takes the bet less what the pools take.
    /// </summary>
    public long Contribution(JackpotTier tier, CoinBet bet) => checked(bet.TotalBet * _tiers[tier].ContributionBp) / PayRates.Scale;
}
