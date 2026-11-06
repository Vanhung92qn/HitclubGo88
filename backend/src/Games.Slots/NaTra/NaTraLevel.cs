using Games.Slots.Cc30;
using static Games.Slots.NaTra.NaTraSymbols;

namespace Games.Slots.NaTra;

/// <summary>
/// What one extra level of Na Tra plays with (docs/THIET-KE-SLOT-CC30.md §3, Q2): its upgraded symbols, the weights of its
/// reels, the coins its Scatters carry, and the odds of its features. Each extra level has its own weights so that every
/// level returns the approved ~93.5% with the jackpots (the levels pay very differently for their coins: IMG 3), and so
/// that the two free options are worth the same. Data: the client knows none of it; the tests reckon it (NaTraRtpTests).
/// Weights are parts of ten thousand of a cell; odds per million where noted.
/// </summary>
public sealed class NaTraLevel
{
    private NaTraLevel(
        int extra,
        int coins,
        short[] characters,
        WeightedSymbols edge,
        WeightedSymbols middle,
        WeightedSymbols free,
        WeightedSymbols scatterValues,
        int pickPerWildPpm,
        WeightedSymbols pickWinners,
        int spiritPopPpm,
        WeightedSymbols topUpCell)
    {
        Extra = extra;
        Coins = coins;
        Characters = characters;
        Edge = edge;
        Middle = middle;
        Free = free;
        ScatterValues = scatterValues;
        PickPerWildPpm = pickPerWildPpm;
        PickWinners = pickWinners;
        SpiritPopPpm = spiritPopPpm;
        TopUpCell = topUpCell;
        PickBoard = PickBoardOf(extra);
    }

    /// <summary>The extra level's key, 1 to 5.</summary>
    public int Extra { get; }

    /// <summary>The coins a spin of this level costs (IMG 3: 8, 18, 38, 68, 88).</summary>
    public int Coins { get; }

    /// <summary>The four characters as this level shows them, fat to ring: upgraded from 18 coins on (IMG 3).</summary>
    public IReadOnlyList<short> Characters { get; }

    /// <summary>The table of each cell of reels 1 and 5: no Wild (NORMAL_SYMBOLS, Config9929.ts:223).</summary>
    public WeightedSymbols Edge { get; }

    /// <summary>The table of each cell of reels 2 to 4: the Wild among them.</summary>
    public WeightedSymbols Middle { get; }

    /// <summary>The table of each cell of a free game (Đại Chiến): no Wild, no Scatter, no A K Q; the Spirit (IMG 8).</summary>
    public WeightedSymbols Free { get; }

    /// <summary>The coins a Scatter carries, among this level's values (RANDOM_ACTIVE_SYMBOL, Config9929.ts:114; IMG 3).</summary>
    public WeightedSymbols ScatterValues { get; }

    /// <summary>The odds, per million and per Wild on the grid, that a spin without the free option opens the jackpot pick (Q8).</summary>
    public int PickPerWildPpm { get; }

    /// <summary>Which jackpot a jackpot pick will be won with, drawn when the spin opens it (Q8): only tiers this level unlocks.</summary>
    public WeightedSymbols PickWinners { get; }

    /// <summary>The odds, per million and per Spirit, that a Spirit pops <see cref="TopTier"/> (IMG 8: "% trúng hũ").</summary>
    public int SpiritPopPpm { get; }

    /// <summary>What lands on an empty cell of a top-up spin (Luyện Công): <see cref="TopUp"/>'s landings.</summary>
    public WeightedSymbols TopUpCell { get; }

    /// <summary>The fifteen values of this level's jackpot pick board, as the client builds it (MiniTable9929.ts:116-149).</summary>
    public IReadOnlyList<short> PickBoard { get; }

    /// <summary>
    /// The jackpot of fifteen Scatters, of a full top-up board and of a Spirit's pop: Tử Hỏa (Minor) at 8 and 18 coins, Lam Hỏa
    /// (Grand) from 38 (IMG 5, 7, 8; Q9).
    /// </summary>
    public JackpotTier TopTier => Extra <= 2 ? JackpotTier.Minor : JackpotTier.Grand;

    /// <summary>Whether a jackpot pick of this level can be won with the tier: Major and Grand are locked below 38 coins (IMG 3).</summary>
    public bool Unlocks(JackpotTier tier) => Extra >= 3 || tier <= JackpotTier.Minor;

    /// <summary>The bonus percent a pick board value adds when revealed: 5, 6, 7 are 25%, 50%, 100% (IMG 4); the rest, nothing.</summary>
    public static int BonusPercentOf(short value) => value switch
    {
        5 => 25,
        6 => 50,
        7 => 100,
        _ => 0,
    };

    /// <summary>The tier a pick board value counts towards, locked or not; null for a bonus value.</summary>
    public static JackpotTier? TierOf(short value) => value switch
    {
        1 => JackpotTier.Mini,
        2 => JackpotTier.Minor,
        3 or 33 => JackpotTier.Major,
        4 or 44 => JackpotTier.Grand,
        _ => null,
    };

    /// <summary>Whether a pick board value is a tier that can win: 33 and 44 are Major and Grand locked (MINI_VALUE_1, Config9929.ts:82-94).</summary>
    public static bool IsOpenTier(short value) => value is >= 1 and <= 4;

    /// <summary>Na Tra's five levels, by key: <c>Levels[extra − 1]</c>.</summary>
    public static IReadOnlyList<NaTraLevel> Levels { get; } =
    [
        new(
            extra: 1,
            coins: 8,
            characters: [Fat, Tower, Woman, Ring],
            edge: new((Ribbon, 1196), (Fat, 796), (Tower, 895), (Woman, 995), (Ring, 1094), (Ace, 1293), (King, 1293), (Queen, 1293), (Scatter, 1145)),
            middle: new((Ribbon, 1155), (Fat, 768), (Tower, 864), (Woman, 960), (Ring, 1056), (Ace, 1248), (King, 1248), (Queen, 1248), (Scatter, 1145), (Wild, 308)),
            free: new((Ribbon, 2316), (Fat, 1544), (Tower, 1737), (Woman, 1930), (Ring, 2123), (Spirit, 350)),
            scatterValues: new((8, 1)),
            pickPerWildPpm: 3044,
            pickWinners: new(((short)JackpotTier.Mini, 85), ((short)JackpotTier.Minor, 15)),
            spiritPopPpm: 300,
            topUpCell: TopUp.Cell(blueBp: 536)),
        new(
            extra: 2,
            coins: 18,
            characters: [Fat, Tower, Woman, GoldRing],
            edge: new((Ribbon, 1189), (Fat, 792), (Tower, 891), (Woman, 990), (GoldRing, 1089), (Ace, 1287), (King, 1287), (Queen, 1287), (Scatter, 1188)),
            middle: new((Ribbon, 1088), (Fat, 724), (Tower, 815), (Woman, 906), (GoldRing, 996), (Ace, 1177), (King, 1177), (Queen, 1177), (Scatter, 1188), (Wild, 752)),
            free: new((Ribbon, 2292), (Fat, 1528), (Tower, 1719), (Woman, 1910), (GoldRing, 2101), (Spirit, 450)),
            scatterValues: new((8, 70), (18, 30)),
            pickPerWildPpm: 2862,
            pickWinners: new(((short)JackpotTier.Mini, 85), ((short)JackpotTier.Minor, 15)),
            spiritPopPpm: 300,
            topUpCell: TopUp.Cell(blueBp: 684)),
        new(
            extra: 3,
            coins: 38,
            characters: [Fat, Tower, GoldWoman, GoldRing],
            edge: new((Ribbon, 1184), (Fat, 789), (Tower, 888), (GoldWoman, 986), (GoldRing, 1085), (Ace, 1282), (King, 1282), (Queen, 1282), (Scatter, 1222)),
            middle: new((Ribbon, 1023), (Fat, 680), (Tower, 765), (GoldWoman, 850), (GoldRing, 935), (Ace, 1105), (King, 1105), (Queen, 1105), (Scatter, 1222), (Wild, 1210)),
            free: new((Ribbon, 2268), (Fat, 1512), (Tower, 1701), (GoldWoman, 1890), (GoldRing, 2079), (Spirit, 550)),
            scatterValues: new((8, 55), (18, 30), (38, 15)),
            pickPerWildPpm: 776,
            pickWinners: OpenWinners,
            spiritPopPpm: 50,
            topUpCell: TopUp.Cell(blueBp: 726)),
        new(
            extra: 4,
            coins: 68,
            characters: [Fat, GoldTower, GoldWoman, GoldRing],
            edge: new((Ribbon, 1183), (Fat, 788), (GoldTower, 887), (GoldWoman, 985), (GoldRing, 1084), (Ace, 1281), (King, 1281), (Queen, 1281), (Scatter, 1230)),
            middle: new((Ribbon, 969), (Fat, 647), (GoldTower, 727), (GoldWoman, 808), (GoldRing, 889), (Ace, 1051), (King, 1051), (Queen, 1051), (Scatter, 1230), (Wild, 1577)),
            free: new((Ribbon, 2244), (Fat, 1496), (GoldTower, 1683), (GoldWoman, 1870), (GoldRing, 2057), (Spirit, 650)),
            scatterValues: new((8, 40), (18, 30), (38, 18), (68, 12)),
            pickPerWildPpm: 848,
            pickWinners: OpenWinners,
            spiritPopPpm: 50,
            topUpCell: TopUp.Cell(blueBp: 806)),
        new(
            extra: 5,
            coins: 88,
            characters: [GoldFat, GoldTower, GoldWoman, GoldRing],
            edge: new((Ribbon, 1182), (GoldFat, 789), (GoldTower, 887), (GoldWoman, 986), (GoldRing, 1085), (Ace, 1282), (King, 1282), (Queen, 1282), (Scatter, 1225)),
            middle: new((Ribbon, 962), (GoldFat, 641), (GoldTower, 721), (GoldWoman, 802), (GoldRing, 882), (Ace, 1042), (King, 1042), (Queen, 1042), (Scatter, 1225), (Wild, 1641)),
            free: new((Ribbon, 2244), (GoldFat, 1496), (GoldTower, 1683), (GoldWoman, 1870), (GoldRing, 2057), (Spirit, 650)),
            scatterValues: new((8, 32), (18, 30), (38, 20), (68, 11), (168, 7)),
            pickPerWildPpm: 758,
            pickWinners: OpenWinners,
            spiritPopPpm: 50,
            topUpCell: TopUp.Cell(blueBp: 781)),
    ];

    /// <summary>The level of an extra key; null for a key Na Tra does not have.</summary>
    public static NaTraLevel? Of(int extra) => extra >= 1 && extra <= Levels.Count ? Levels[extra - 1] : null;

    // From 38 coins every tier can be won; the pick is mostly won with Xích Hỏa, rarely with Lam Hỏa (Q8: the server draws it).
    private static WeightedSymbols OpenWinners =>
        new(((short)JackpotTier.Mini, 160), ((short)JackpotTier.Minor, 34), ((short)JackpotTier.Major, 5), ((short)JackpotTier.Grand, 1));

    // MiniTable9929.updateCurrentMatrix: three cells of each jackpot (Major and Grand locked as 33, 44 below 38 coins), then
    // the three bonus cells (55, 66, 77 locked; 5, 6, 7 open).
    private static short[] PickBoardOf(int extra)
    {
        short[] jackpots = extra < 3 ? [1, 1, 1, 2, 2, 2, 33, 33, 33, 44, 44, 44] : [1, 1, 1, 2, 2, 2, 3, 3, 3, 4, 4, 4];
        short[] bonuses = extra switch
        {
            3 => [5, 66, 77],
            4 => [5, 6, 77],
            5 => [5, 6, 7],
            _ => [55, 66, 77],
        };
        return [.. jackpots, .. bonuses];
    }
}
