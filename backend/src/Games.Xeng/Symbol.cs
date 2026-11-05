namespace Games.Xeng;

/// <summary>
/// What a cell of the ring shows, numbered as the client numbers it (<c>MAP_RESULT_BOX</c>, Config3985.ts:117-140): the type
/// in the table's <c>s</c>, in the history's <c>rh</c> and in the history popup's <c>commonSIds</c>. The "x3" kinds are the small
/// pictures of a fruit, paying 3; the three BARs pay 25, 50 and 100.
/// </summary>
public enum SymbolKind
{
    Mango = 1,
    MangoX3 = 2,
    Watermelon = 3,
    WatermelonX3 = 4,
    Apple = 5,
    AppleX3 = 6,
    Orange = 7,
    OrangeX3 = 8,
    Bell = 9,
    BellX3 = 10,
    BarX100 = 11,
    BarX50 = 12,
    BarX25 = 13,
    Star = 14,
    StarX3 = 15,
    TripleSeven = 16,
    TripleSevenX3 = 17,
    Jackpot = 18,
    Lucky = 19,
}

/// <summary>
/// The Tai/Xiu side of a score, numbered as the client numbers it (<c>SCORE_TYPE</c>, Config3985.ts:88-92): 1..6 is Xiu
/// (small), 7 is a tie that loses both, 8..13 is Tai (big).
/// </summary>
public enum ScoreSide
{
    Small = 20,
    Tie = 21,
    Big = 22,
}

/// <summary>
/// A betting gate, numbered as the client's ten boxes (<c>MAP_BET_BOX</c>, Config3985.ts:76-87; the boxes of R3985L.scene in
/// that order): the <c>type</c> of a bet, the keys of <c>mxa</c>, <c>gr</c>, <c>tbd</c>, <c>gwr</c>.
/// </summary>
public enum Gate
{
    /// <summary>Tai: a score of 8..13.</summary>
    Big = 1,

    /// <summary>Xiu: a score of 1..6.</summary>
    Small = 2,

    Mango = 3,
    Watermelon = 4,
    Apple = 5,
    Orange = 6,
    Bell = 7,
    Bar = 8,
    Star = 9,
    TripleSeven = 10,
}

/// <summary>The ten gates and what each symbol pays to.</summary>
public static class Gates
{
    public const int Count = 10;

    /// <summary>The ten gates in their ids' order.</summary>
    public static IReadOnlyList<Gate> All { get; } = [.. Enum.GetValues<Gate>().OrderBy(gate => (int)gate)];

    public static bool IsValid(int gateId) => gateId is >= 1 and <= Count;

    public static Gate Of(int gateId) =>
        IsValid(gateId) ? (Gate)gateId : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate is 1 to 10.");

    /// <summary>
    /// The gate a symbol pays to: a fruit's small "x3" picture pays its own fruit's gate, every BAR the BAR gate. JACKPOT and
    /// LUCKY pay no gate of their own (<see cref="Paytable"/>).
    /// </summary>
    public static Gate? Of(SymbolKind kind) => kind switch
    {
        SymbolKind.Mango or SymbolKind.MangoX3 => Gate.Mango,
        SymbolKind.Watermelon or SymbolKind.WatermelonX3 => Gate.Watermelon,
        SymbolKind.Apple or SymbolKind.AppleX3 => Gate.Apple,
        SymbolKind.Orange or SymbolKind.OrangeX3 => Gate.Orange,
        SymbolKind.Bell or SymbolKind.BellX3 => Gate.Bell,
        SymbolKind.BarX100 or SymbolKind.BarX50 or SymbolKind.BarX25 => Gate.Bar,
        SymbolKind.Star or SymbolKind.StarX3 => Gate.Star,
        SymbolKind.TripleSeven or SymbolKind.TripleSevenX3 => Gate.TripleSeven,
        SymbolKind.Jackpot or SymbolKind.Lucky => null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a symbol of the ring."),
    };
}
