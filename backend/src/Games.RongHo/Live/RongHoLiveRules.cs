using Platform.Core.Live;

namespace Games.RongHo.Live;

/// <summary>
/// The rules of Rồng Hổ Live (gid 320, the C5 table <c>dt_314</c>; docs/THIET-KE-RONG-HO-LIVE.md §3), as the page's own guide says them
/// (c5-rongho-livestream Data/assets_brand_s/Sprites/Popup/spr_introduce.png): Rồng 1:2, Hổ 1:2, Hoà 1:11, Hoà đồng hoa 1:51 — "1:N" being
/// N times the stake back, the stake included, as the family reads its own guide (<see cref="Paytable"/>) — and on a tie "hoàn 1/2 tiền cược ở
/// cửa Rồng và Hổ". A suited tie is a tie too: the tie gate wins on it and Rồng, Hổ get half back — the owner's choice of 2026-11-17 (R1),
/// which is the Dealer's own rule (its 104 of a suited tie says <c>win_options ["tie","suited_tie"]</c>, and its top winners of that round
/// are paid half on Rồng: docs/HOP-DONG-RONG-HO-LIVE.md §10 X3). The family's paytable (Hoà 1:10, a whole stake back, colour gates) is not
/// this one. The result decides every gate by its winning gate alone; the cards play no part. No rake, no gates a player may not mix. Pure.
/// </summary>
public sealed class RongHoLiveRules : ILiveRules
{
    /// <summary>The client's gid of Rồng Hổ Live (c5-rongho-livestream r002/C5_RHLDefine.ts:117).</summary>
    public const short Id = 320;

    /// <summary>A winning Rồng or Hổ: 1:2.</summary>
    public const int SideWinsBp = 2 * LiveSettlement.BasisPoints;

    /// <summary>Rồng or Hổ on a tie, suited or not: half the stake back.</summary>
    public const int SideOnTieBp = LiveSettlement.BasisPoints / 2;

    /// <summary>A winning Hoà: 1:11.</summary>
    public const int TieWinsBp = 11 * LiveSettlement.BasisPoints;

    /// <summary>A winning Hoà đồng hoa: 1:51.</summary>
    public const int SuitedTieWinsBp = 51 * LiveSettlement.BasisPoints;

    /// <summary>
    /// The limits the owner approved on 2026-11-17 (R2): the smallest chip the page has (10K) at least and in whole steps of it — every bet
    /// the page can make is one (r002/C5_RHLDefine.ts:62-73; "Đặt lại" and "X2" repeat or double them) —, 500 million a gate, as the page
    /// itself stops and says (r002/C5_RHLDefine.ts:95, 169), and four of those a round.
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } =
        new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: 2_000_000_000);

    public short GameId => Id;

    public IReadOnlyList<short> Gates { get; } = [.. RongHoLiveGates.All.Select(RongHoLiveGates.IdOf)];

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (RongHoLiveGates.WinnerOf(resultRaw) is not { } winner)
        {
            return null;
        }

        var returns = new Dictionary<short, int>(RongHoLiveGates.All.Count);
        foreach (var gate in RongHoLiveGates.All)
        {
            returns[RongHoLiveGates.IdOf(gate)] = ReturnBp(gate, winner);
        }

        return returns;
    }

    /// <summary>What a bet on <paramref name="gate"/> gets back when <paramref name="winner"/> won, in basis points of its stake.</summary>
    public static int ReturnBp(RongHoLiveGate gate, RongHoLiveGate winner)
    {
        var tie = winner is RongHoLiveGate.Tie or RongHoLiveGate.SuitedTie;
        return gate switch
        {
            RongHoLiveGate.Dragon or RongHoLiveGate.Tiger => tie ? SideOnTieBp : gate == winner ? SideWinsBp : 0,
            RongHoLiveGate.Tie => tie ? TieWinsBp : 0,
            RongHoLiveGate.SuitedTie => winner == RongHoLiveGate.SuitedTie ? SuitedTieWinsBp : 0,
            _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "A Rồng Hổ Live gate is 1 to 4."),
        };
    }

    /// <summary>The gate's name, as the page's own bet history says it.</summary>
    public string GateWords(short gate) =>
        RongHoLiveGates.TryGateOfId(gate, out var known) ? RongHoLiveGates.WordOf(known) : $"Cửa {gate}";

    /// <summary>The winning gate's name; a result these rules cannot read is said as it is.</summary>
    public string ResultWords(string resultRaw) =>
        RongHoLiveGates.WinnerOf(resultRaw) is { } winner ? RongHoLiveGates.WordOf(winner) : resultRaw;
}
