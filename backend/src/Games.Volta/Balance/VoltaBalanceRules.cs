using Platform.Core.Live;

namespace Games.Volta.Balance;

/// <summary>
/// The live rules of Volta S — Bóng Đá Ảo (gid 325, client bundle <c>volta_balance</c>; docs/THIET-KE-VOLTA.md §B.5.2): the family's rules
/// (<see cref="VoltaRules"/>) under this version's gid and rate. Its page shows a jackpot — the provider's, display only (Q-V7): these rules are
/// never an <see cref="ILiveJackpotRules"/>, so the core pays no pop on 325 (docs/THIET-KE-LIVE.md §5.14). Pure.
/// </summary>
public sealed class VoltaBalanceRules : ILiveRules, ILiveResultDiagnosis
{
    /// <summary>The client's gid of Volta S (deploy/client/available-games.json, <c>ico_volta-balance</c>).</summary>
    public const short Id = 325;

    /// <summary>
    /// 1.96 to 1, the stake included (Q-V1, 2026-11-18): the provider's own fixed line for 325 — <c>"1.96*Home 1.96*Away"</c> in 2 112 of
    /// 2 112 frames of the capture of 2026-11-18 (game-live, H:\game-live\capture\volta-capture-2026-11-18T0311.*); the lead set 325 at the
    /// provider's number. The 325 page shows no rate and sends none: the win it shows is the server's (PAYOUT <c>"0"</c>, HOP-DONG-VOLTA §13.2).
    /// </summary>
    public const int WinBp = 19_600;

    public short GameId => Id;

    public IReadOnlyList<short> Gates => VoltaRules.Gates;

    public LiveStakeLimits Limits => VoltaRules.StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => VoltaRules.ExclusiveGates;

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => VoltaRules.Returns(resultRaw, WinBp);

    public string GateWords(short gate) => VoltaRules.GateWords(gate);

    public string ResultWords(string resultRaw) => VoltaRules.ResultWords(resultRaw);

    public LiveResultProblem? Diagnose(string resultRaw) => VoltaRules.Diagnose(resultRaw);
}
