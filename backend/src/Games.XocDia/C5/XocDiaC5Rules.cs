using Platform.Core.Live;

namespace Games.XocDia.C5;

/// <summary>
/// What Xóc Đĩa's two C5 versions share in their rules (docs/THIET-KE-XOC-DIA-C5.md §3): the seven gates (<see cref="XocDiaC5Gates"/>),
/// the Dealer's result read as the count of red faces, the limits, no rake and no gates a player may not mix — the page lets a player bet
/// Chẵn and Lẻ in one round (r005/C5XDLTableManager.ts:157-176), the owner kept it so (XC3, 2026-11-17). What a winning gate returns is each
/// version's own table, as its bet table shows it (<see cref="WinningReturnBp"/>). Pure: the result comes from the Dealer.
/// </summary>
public abstract class XocDiaC5Rules : ILiveRules
{
    /// <summary>
    /// The limits the owner approved on 2026-11-17 (XC3): the smallest chip the page shows (10K) at least and in whole steps of it — every bet
    /// the page can make is one (r000/C5XDLDataManager.ts:112, r005/C5XDLChipController.ts:92) —, 500 million a gate, as the page itself
    /// stops (<c>MAX_BET_MONEY_PER_TYPE</c>: r007/C5XDLConfig.ts:46, r005/C5XDLTableManager.ts:157-176), and seven of those a round.
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } = new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: 3_500_000_000);

    public abstract short GameId { get; }

    public IReadOnlyList<short> Gates => XocDiaC5Gates.Stored;

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    /// <summary>No rake (the owner's choice of 2026-11-12 for every live game).</summary>
    public int RakeBp => 0;

    /// <summary>What each gate returns on the Dealer's plain result (<see cref="XocDiaC5Gates.TryReadReds"/>); null on any other string.</summary>
    public virtual IReadOnlyDictionary<short, int>? Returns(string resultRaw) =>
        XocDiaC5Gates.TryReadReds(resultRaw, out var reds) ? ReturnsOn(reds) : null;

    public string GateWords(short gate) =>
        XocDiaC5Gates.TryGateOf(gate, out var named)
            ? XocDiaC5Gates.Words(named)
            : "Cửa " + gate.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The result as the page's bet history writes it ("Chẵn,Sấp Đôi", <see cref="XocDiaC5Gates.ResultWords"/>), read from either stored form
    /// (<see cref="XocDiaC5Gates.TryReadRedsInEitherForm"/>); any other string as it is.
    /// </summary>
    public string ResultWords(string resultRaw) =>
        XocDiaC5Gates.TryReadRedsInEitherForm(resultRaw, out var reds) ? XocDiaC5Gates.ResultWords(reds) : resultRaw;

    /// <summary>What each of the seven gates returns on <paramref name="reds"/> red faces by the version's own table.</summary>
    protected Dictionary<short, int> ReturnsOn(int reds)
    {
        var returns = new Dictionary<short, int>(XocDiaC5Gates.All.Count);
        foreach (var gate in XocDiaC5Gates.All)
        {
            returns[XocDiaC5Gates.GateOf(gate)] = XocDiaC5Gates.Wins(gate, reds) ? WinningReturnBp(gate) : 0;
        }

        return returns;
    }

    /// <summary>What <paramref name="gate"/> returns when it wins, the stake included, in basis points: the version's own table.</summary>
    protected abstract int WinningReturnBp(Gate gate);
}
