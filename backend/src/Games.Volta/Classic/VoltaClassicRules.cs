using Platform.Core.Live;

namespace Games.Volta.Classic;

/// <summary>
/// The live rules of Volta — Bóng Đá Ảo (gid 313, client bundle <c>volta_game</c>; docs/THIET-KE-VOLTA.md §B.5.2): the family's rules
/// (<see cref="VoltaRules"/>) under this version's gid. No jackpot: the 313 page has none. Pure.
/// </summary>
public sealed class VoltaClassicRules : ILiveRules
{
    /// <summary>The client's gid of Volta (deploy/client/available-games.json, <c>ico_volta</c>).</summary>
    public const short Id = 313;

    public short GameId => Id;

    public IReadOnlyList<short> Gates => VoltaRules.Gates;

    public LiveStakeLimits Limits => VoltaRules.StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => VoltaRules.ExclusiveGates;

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw) => VoltaRules.Returns(resultRaw);

    public string GateWords(short gate) => VoltaRules.GateWords(gate);

    public string ResultWords(string resultRaw) => VoltaRules.ResultWords(resultRaw);
}
