namespace Games.RongHo.Ktek;

/// <summary>The Ktek bundle (gid 2507): nineteen gates, one deck reshuffled each round, no jackpot.</summary>
public sealed class RongHoKtekBoard : IRongHoBoard
{
    public static RongHoKtekBoard Instance { get; } = new();

    public int GateCount => RongHoKtekGates.Count;

    public bool IsValid(int gateId) => RongHoKtekGates.IsValid(gateId);

    public Int128 MostReturned(int gateId, long amount) => RongHoKtekPaytable.MostReturned(gateId, amount);

    public RoundOutcome Settle(IReadOnlyList<PlacedBet> bets, Coup coup) => RongHoKtekRules.Settle(bets, coup);

    public Coup Worst(IReadOnlyList<PlacedBet> bets, IRandomSource source) => RongHoKtekAutoLose.Worst(bets, source);

    public Coup Deal(IRandomSource source) => RongHoKtekShoe.Deal(source);

    /// <summary>
    /// One deal of <paramref name="kind"/> — who wins and the winner's colour — every deal of that kind equally likely, so a
    /// set result looks like any other round. The nineteen gates make finer kinds possible, but the admin page sets the same
    /// five the Dual version's does (docs/THIET-KE-ADMIN-CAN-THIEP.md §3.2).
    /// </summary>
    public Coup DealOf(CoupKind kind, IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "A coup kind is 0 to 4.");
        }

        var deals = DealsOf(kind);
        return RongHoKtekShoe.DealAmong(deals, source);
    }

    /// <summary>Every deal of <paramref name="kind"/>, by index into the shoe's <see cref="RongHoKtekShoe.Deals"/>.</summary>
    public static IReadOnlyList<int> DealsOf(CoupKind kind) => Catalogue[(int)kind];

    private static readonly IReadOnlyList<IReadOnlyList<int>> Catalogue = Sort();

    private static IReadOnlyList<IReadOnlyList<int>> Sort()
    {
        var kinds = Enum.GetValues<CoupKind>();
        var sorted = new List<int>[kinds.Length];
        for (var i = 0; i < sorted.Length; i++)
        {
            sorted[i] = [];
        }

        for (var index = 0; index < RongHoKtekShoe.Deals; index++)
        {
            sorted[(int)RongHoKtekShoe.DealAt(index).Kind].Add(index);
        }

        return [.. sorted];
    }
}
