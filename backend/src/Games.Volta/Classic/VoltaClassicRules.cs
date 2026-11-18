using Platform.Core.Live;

namespace Games.Volta.Classic;

/// <summary>
/// The live rules of Volta — Bóng Đá Ảo (gid 313, client bundle <c>volta_game</c>; docs/THIET-KE-VOLTA.md §B.5.2): the family's rules
/// (<see cref="VoltaRules"/>) under this version's gid and rate. No jackpot: the 313 page has none. Pure.
/// </summary>
public sealed class VoltaClassicRules : ILiveRules, ILiveResultDiagnosis
{
    /// <summary>The client's gid of Volta (deploy/client/available-games.json, <c>ico_volta</c>).</summary>
    public const short Id = 313;

    /// <summary>
    /// 1.98 to 1, the stake included (Q-V1, 2026-11-18): the provider's own fixed line for 313 — <c>"1.98*&lt;id&gt;h 1.98*&lt;id&gt;a"</c> in
    /// 8 291 of 8 291 frames of the capture of 2026-11-18 (game-live, H:\game-live\capture\volta-capture-2026-11-18T0311.*), and what the page
    /// shows when it is told nothing (<c>oddsDefault</c>, scene #592).
    /// </summary>
    public const int WinBp = 19_800;

    /// <summary>The rate as the page shows it and sends it back: <c>"1.98"</c>, from <see cref="WinBp"/>.</summary>
    public static string DisplayOdds { get; } = VoltaPaytable.Display(WinBp);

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
