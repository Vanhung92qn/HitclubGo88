namespace Games.RongHo.Ktek;

/// <summary>
/// The nineteen betting gates of the Ktek bundle (<c>ktek_rng_3919</c>, canonical id 2507). The value is the client's bet id:
/// scripts/T367/GameDefine3919.js:18-38 MAP_GATE_ID, in its own order. 🔴 Not the Dual version's seven gates
/// (<see cref="Games.RongHo.Gate"/>), which number the colour gates differently.
/// <para>
/// Three MAIN gates stand on who wins; the sixteen SIDE gates stand on ONE side's own card alone, whether that side wins or
/// not (the bundle's rules image, subgames/ktek_rng_3919/Sprites/content_info1.png: "Tụ phụ được tính thắng khi điểm hoặc
/// chất của tụ chính mà người chơi đã cược").
/// </para>
/// </summary>
public enum RongHoKtekGate
{
    /// <summary>Rồng: the Dragon's card is higher.</summary>
    Dragon = 1,

    /// <summary>Hổ: the Tiger's card is higher.</summary>
    Tiger = 2,

    /// <summary>Hòa: equal ranks.</summary>
    Tie = 3,

    /// <summary>The Dragon's card is black (♣ ♠).</summary>
    DragonBlack = 4,

    /// <summary>The Dragon's card is red (♥ ♦).</summary>
    DragonRed = 5,

    /// <summary>The Tiger's card is black.</summary>
    TigerBlack = 6,

    /// <summary>The Tiger's card is red.</summary>
    TigerRed = 7,

    /// <summary>Tài on the Dragon: its card counts 8 to 13 (8, 9, 10, J, Q, K).</summary>
    DragonHigh = 8,

    /// <summary>Xỉu on the Dragon: its card counts 1 to 6 (A to 6). A 7 loses both.</summary>
    DragonLow = 9,

    /// <summary>Tài on the Tiger.</summary>
    TigerHigh = 10,

    /// <summary>Xỉu on the Tiger.</summary>
    TigerLow = 11,

    DragonHeart = 12,
    TigerHeart = 13,
    DragonDiamond = 14,
    TigerDiamond = 15,
    DragonClub = 16,
    TigerClub = 17,
    DragonSpade = 18,
    TigerSpade = 19,
}

/// <summary>Which card a gate is decided by.</summary>
public enum RongHoKtekSide
{
    /// <summary>Both cards: the three main gates.</summary>
    Both = 0,
    Dragon = 1,
    Tiger = 2,
}

/// <summary>The nineteen gates by id (1..19), and what each one asks of a coup.</summary>
public static class RongHoKtekGates
{
    public const int Count = 19;

    /// <summary>The lowest card count a Tài gate takes (the rules image: 8, 9, 10, J, Q, K).</summary>
    public const int HighFrom = 8;

    /// <summary>The highest card count a Xỉu gate takes (A, 2, 3, 4, 5, 6). 🔴 A 7 loses Tài AND Xỉu.</summary>
    public const int LowTo = 6;

    /// <summary>Every gate, by ascending id.</summary>
    public static IReadOnlyList<RongHoKtekGate> All { get; } = [.. Enumerable.Range(1, Count).Select(id => (RongHoKtekGate)id)];

    public static bool IsValid(int id) => id is >= 1 and <= Count;

    public static RongHoKtekGate Of(int id) =>
        IsValid(id) ? (RongHoKtekGate)id : throw new ArgumentOutOfRangeException(nameof(id), id, "A gate id is 1 to 19.");

    /// <summary>Which card decides <paramref name="gate"/>.</summary>
    public static RongHoKtekSide SideOf(RongHoKtekGate gate) => gate switch
    {
        RongHoKtekGate.Dragon or RongHoKtekGate.Tiger or RongHoKtekGate.Tie => RongHoKtekSide.Both,
        RongHoKtekGate.DragonBlack or RongHoKtekGate.DragonRed or RongHoKtekGate.DragonHigh or RongHoKtekGate.DragonLow
            or RongHoKtekGate.DragonHeart or RongHoKtekGate.DragonDiamond or RongHoKtekGate.DragonClub or RongHoKtekGate.DragonSpade
            => RongHoKtekSide.Dragon,
        RongHoKtekGate.TigerBlack or RongHoKtekGate.TigerRed or RongHoKtekGate.TigerHigh or RongHoKtekGate.TigerLow
            or RongHoKtekGate.TigerHeart or RongHoKtekGate.TigerDiamond or RongHoKtekGate.TigerClub or RongHoKtekGate.TigerSpade
            => RongHoKtekSide.Tiger,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate id is 1 to 19."),
    };

    /// <summary>
    /// Whether <paramref name="gate"/> hits on <paramref name="coup"/> — the question the paytable asks. A main gate hits when
    /// its side wins (the tie gate on a tie); a side gate hits on its own card, whatever the coup's winner.
    /// </summary>
    public static bool Hits(RongHoKtekGate gate, Coup coup)
    {
        var card = SideOf(gate) switch
        {
            RongHoKtekSide.Dragon => coup.DragonCard,
            RongHoKtekSide.Tiger => coup.TigerCard,
            _ => default,
        };

        return gate switch
        {
            RongHoKtekGate.Dragon => coup.Winner == Winner.Dragon,
            RongHoKtekGate.Tiger => coup.Winner == Winner.Tiger,
            RongHoKtekGate.Tie => coup.Winner == Winner.Tie,
            RongHoKtekGate.DragonBlack or RongHoKtekGate.TigerBlack => card.IsBlack,
            RongHoKtekGate.DragonRed or RongHoKtekGate.TigerRed => !card.IsBlack,
            RongHoKtekGate.DragonHigh or RongHoKtekGate.TigerHigh => card.Rank >= HighFrom,
            RongHoKtekGate.DragonLow or RongHoKtekGate.TigerLow => card.Rank <= LowTo,
            RongHoKtekGate.DragonHeart or RongHoKtekGate.TigerHeart => card.Suit == Suit.Hearts,
            RongHoKtekGate.DragonDiamond or RongHoKtekGate.TigerDiamond => card.Suit == Suit.Diamonds,
            RongHoKtekGate.DragonClub or RongHoKtekGate.TigerClub => card.Suit == Suit.Clubs,
            RongHoKtekGate.DragonSpade or RongHoKtekGate.TigerSpade => card.Suit == Suit.Spades,
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A gate id is 1 to 19."),
        };
    }

    /// <summary>
    /// The gates <paramref name="coup"/> WINS, ascending — what the client's <c>gwr</c> lights and what the bet history calls a
    /// win. A gate that only gets its stake back (Rồng or Hổ on a tie) does not win: winning is getting back MORE than the
    /// stake, which is the one place that rule lives (<see cref="RongHoKtekPaytable.ReturnedUnits"/>).
    /// </summary>
    public static IReadOnlyList<int> Winning(Coup coup) =>
        [.. All.Where(gate => RongHoKtekPaytable.ReturnedUnits(gate, coup) > RongHoKtekPaytable.Unit).Select(gate => (int)gate)];
}
