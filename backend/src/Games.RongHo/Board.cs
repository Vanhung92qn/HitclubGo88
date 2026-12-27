namespace Games.RongHo;

/// <summary>
/// What one VERSION of Rồng Hổ puts on the table: how many gates it has, what a gate can return, how a round settles and how
/// its cards are drawn. The family owns the cards, the comparison and the shape of a round (<see cref="Coup"/>,
/// <see cref="PlacedBet"/>, <see cref="RoundOutcome"/>); a version owns its gate table and its paytable, and the two versions
/// do NOT share one — the Dual bundle has seven gates (<see cref="Gate"/>) and the Ktek bundle nineteen in another order
/// (<see cref="Ktek.RongHoKtekGate"/>). Everything that holds a round — the round store, the bet admission, the gate limits —
/// asks the board instead of naming a version, so one store serves both (CLAUDE.md §2, "họ game và bản game").
/// <para>Pure: no I/O, no clock, no randomness of its own.</para>
/// </summary>
public interface IRongHoBoard
{
    /// <summary>The gates, numbered 1 to this.</summary>
    int GateCount { get; }

    /// <summary>Whether <paramref name="gateId"/> is one of this version's gates.</summary>
    bool IsValid(int gateId);

    /// <summary>The most a stake of <paramref name="amount"/> on <paramref name="gateId"/> can ever get back.</summary>
    Int128 MostReturned(int gateId, long amount);

    /// <summary>What the round pays, bet by bet, on <paramref name="coup"/>.</summary>
    RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Coup coup);

    /// <summary>The coup that keeps the house the most over <paramref name="bets"/> — admin "auto thua".</summary>
    Coup Worst(IReadOnlyList<PlacedBet> bets, IRandomSource source);

    /// <summary>One deal of this version's shoe.</summary>
    Coup Deal(IRandomSource source);

    /// <summary>One deal of <paramref name="kind"/>, every physical deal of that kind equally likely — what a set result lays.</summary>
    Coup DealOf(CoupKind kind, IRandomSource source);
}

/// <summary>The Dual bundle (gid 507): seven gates, eight decks, the jackpot's five gems.</summary>
public sealed class DualBoard : IRongHoBoard
{
    public static DualBoard Instance { get; } = new();

    public int GateCount => Gates.Count;

    public bool IsValid(int gateId) => Gates.IsValid(gateId);

    public Int128 MostReturned(int gateId, long amount) => RoundRules.MostReturned(gateId, amount);

    public RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Coup coup) => RoundRules.Settle(bets, coup);

    public Coup Worst(IReadOnlyList<PlacedBet> bets, IRandomSource source) => AutoLose.Worst(bets, source);

    public Coup Deal(IRandomSource source) => Shoe.Deal(source);

    public Coup DealOf(CoupKind kind, IRandomSource source) => Shoe.DealOf(kind, source);
}
