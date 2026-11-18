using Platform.Core.Live;

namespace Games.Volta;

/// <summary>
/// What the two Volta versions share as live rules (docs/THIET-KE-VOLTA.md §B.5.2, the owner's answers of 2026-11-18): the gates Home and
/// Away, which a player may not mix in one match (Q-V3); the version's fixed rate on the winning gate, nothing on the other (Q-V1); the
/// limits (Q-V4); no rake. The versions differ in their rate only. The result comes from the provider; a string that is not one of its
/// results returns nothing, so the round is refunded. Pure.
/// </summary>
public static class VoltaRules
{
    /// <summary>
    /// The limits the owner approved (Q-V4): the smallest chip both pages have (1.000) at least and in whole steps of it — every chip and every
    /// repeat or double of one is (313 r006/VoltaPopup.ts:44; 325 r004/JVoltaBettingView.ts:109) — and 50 million a gate, which, a player
    /// holding one gate only, is also the most of a match (the 325 page's own default <c>maxStake</c>, r004/JVoltaBettingView.ts:84-93).
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } =
        new(LeastBet: 1_000, StakeUnit: 1_000, MostPerGate: 50_000_000, MostPerRound: 50_000_000);

    /// <summary>The gates as the money layer stores them, home first.</summary>
    public static IReadOnlyList<short> Gates { get; } = [.. VoltaGates.All.Select(VoltaGates.IdOf)];

    /// <summary>Home and Away exclude each other: a player who holds one is refused the other in the same match (Q-V3).</summary>
    public static IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [Gates];

    /// <summary>
    /// What a bet on each gate returns under <paramref name="resultRaw"/> at the version's rate <paramref name="winBp"/>, or null when it is
    /// not a Volta result.
    /// </summary>
    public static IReadOnlyDictionary<short, int>? Returns(string resultRaw, int winBp)
    {
        if (VoltaResult.TryRead(resultRaw) is not { } result)
        {
            return null;
        }

        var returns = new Dictionary<short, int>(VoltaGates.All.Count);
        foreach (var gate in VoltaGates.All)
        {
            returns[VoltaGates.IdOf(gate)] = VoltaPaytable.ReturnBp(gate, result.Winner, winBp);
        }

        return returns;
    }

    /// <summary>
    /// Why a stored string is no Volta result (live-core-12's <see cref="ILiveResultDiagnosis"/>: the core logs it when it refunds a round on
    /// it), or null when it is one. A stable ASCII code, the words in Vietnamese, the string as found (tabs shown as " | ").
    /// </summary>
    public static LiveResultProblem? Diagnose(string resultRaw)
    {
        _ = VoltaResult.Read(resultRaw, out var problem);
        var detail = (resultRaw ?? "").Replace(VoltaResult.Separator.ToString(), " | ", StringComparison.Ordinal);
        detail = detail.Length > 120 ? detail[..120] : detail;
        return problem switch
        {
            VoltaResultProblem.None => null,
            VoltaResultProblem.Empty => new LiveResultProblem("empty", "Kết quả rỗng", detail),
            VoltaResultProblem.NotFourParts => new LiveResultProblem("not-four-parts", "Không đủ 4 phần (đội nhà, đội khách, bàn nhà, bàn khách)", detail),
            VoltaResultProblem.NoHomeName => new LiveResultProblem("no-home-name", "Thiếu tên đội nhà", detail),
            VoltaResultProblem.NoAwayName => new LiveResultProblem("no-away-name", "Thiếu tên đội khách", detail),
            VoltaResultProblem.NotAScore => new LiveResultProblem("not-a-score", "Tỷ số không phải số", detail),
            VoltaResultProblem.Level => new LiveResultProblem("level", "Hai đội bằng bàn: không có bàn thắng vàng", detail),
            VoltaResultProblem.NotGoldenGoal => new LiveResultProblem("not-golden-goal", "Tỷ số không phải 1-0 hay 0-1", detail),
            _ => new LiveResultProblem("unknown", "Không đọc được kết quả", detail),
        };
    }

    /// <summary>A gate's name for the player's profile history; an unknown id is said as a number.</summary>
    public static string GateWords(short gate) => VoltaGates.TryGateOfId(gate, out var known) ? VoltaGates.WordsOf(known) : $"Cửa {gate}";

    /// <summary>The result for the profile history (<c>"Napoli 0-1 Tottenham"</c>); a string that is no result is said with its tabs as spaces.</summary>
    public static string ResultWords(string resultRaw) =>
        VoltaResult.TryRead(resultRaw) is { } result ? result.Words : resultRaw.Replace(VoltaResult.Separator, ' ');
}
