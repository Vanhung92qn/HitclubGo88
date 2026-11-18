using System.Collections.Frozen;
using System.Globalization;
using Platform.Core.Live;

namespace Games.Roulette.Live;

/// <summary>
/// The rules of Roulette C5 (gid 435, the C5 table 77886; docs/THIET-KE-ROULETTE-C5.md §3): the family's wheel and gates, paid as the page's
/// own rules image says (<see cref="RouletteLivePaytable"/>) on the Dealer's number and the round's lucky numbers (Lightning,
/// <see cref="RouletteLiveResult"/>). No rake, no gates a player may not mix (the page forbids none: red and black may both be held). Pure:
/// the result comes from the Dealer.
/// </summary>
public sealed class RouletteLiveRules : ILiveRules, ILiveResultDiagnosis
{
    /// <summary>The client's gid of Roulette C5 (c5-roullet r007/C5RoulletConfig.ts:43; base r000/Define.ts:423 C5_ROULLET).</summary>
    public const short Id = 435;

    /// <summary>
    /// The limits the owner approved on 2026-11-18 (RL2): the page's smallest chip (10K) at least and in whole steps of it — every chip, every
    /// "bet again" and "× 2" the page makes is one (r000/C5RoulletDataManager.ts:158, r000/C5RoulletBetView.ts:501-520) —, 500 million a gate
    /// (the page declares it, r000/C5RoulletBetView.ts:94, but never checks it), 3 billion a round.
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } =
        new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: 3_000_000_000);

    public short GameId => Id;

    public IReadOnlyList<short> Gates => RouletteLiveGates.All;

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates { get; } = [];

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (RouletteLiveResult.TryRead(resultRaw) is not { } result)
        {
            return null;
        }

        var returns = new Dictionary<short, int>(RouletteLiveGates.Count);
        foreach (var gate in RouletteLiveGates.All)
        {
            returns[gate] = RouletteLivePaytable.ReturnMultiple(RouletteLiveGates.InfoOf(gate), result) * LiveSettlement.BasisPoints;
        }

        return returns.ToFrozenDictionary();
    }

    /// <summary>
    /// A gate as the page's bet history says it (r007/C5RoulletStringUtils.ts:123-177: Đơn, Đôi, Dãy, Ba, Góc, Hai Hàng, Cột, Tá, Tài, Xỉu,
    /// Chẵn, Lẻ, Đỏ, Đen), an inside bet with its numbers joined by "-" (as the family's history joins them), a dozen with its range as the
    /// board prints it ("1-12").
    /// </summary>
    public string GateWords(short gate)
    {
        if (!RouletteLiveGates.IsValid(gate))
        {
            return string.Create(CultureInfo.InvariantCulture, $"Cửa {gate}");
        }

        var info = RouletteLiveGates.InfoOf(gate);
        var numbers = string.Join('-', info.Numbers.Select(number => number.ToString(CultureInfo.InvariantCulture)));
        return info.Group switch
        {
            GateGroup.Straight => "Đơn " + numbers,
            GateGroup.Split => "Đôi " + numbers,
            GateGroup.Street => (info.Numbers.Contains(0) ? "Ba " : "Dãy ") + numbers,
            GateGroup.Corner => "Góc " + numbers,
            GateGroup.Line => "Hai Hàng " + numbers,
            GateGroup.Column => string.Create(CultureInfo.InvariantCulture, $"Cột {info.Numbers[0]}"),
            GateGroup.Dozen => string.Create(CultureInfo.InvariantCulture, $"Tá {info.Numbers[0]}-{info.Numbers[^1]}"),
            GateGroup.RedBlack => info.Numbers.Contains(1) ? "Đỏ" : "Đen",
            GateGroup.OddEven => info.Numbers.Contains(1) ? "Lẻ" : "Chẵn",
            _ => info.Numbers.Contains(1) ? "Xỉu" : "Tài",
        };
    }

    /// <summary>
    /// The number and its colour — <c>"19 Đỏ"</c>, <c>"17 Đen"</c>, <c>"0"</c> — and, when the ball fell on a lucky number, its multiplier
    /// as the page draws it: <c>"19 Đỏ · X200"</c>. Anything this version cannot read is said as it is.
    /// </summary>
    /// <summary>
    /// Why the core cannot settle on <paramref name="resultRaw"/> (live-core-12): logged when it freezes the round to refund it; null exactly
    /// when <see cref="Returns"/> prices it (<see cref="RouletteLiveResult.Diagnose"/>).
    /// </summary>
    public LiveResultProblem? Diagnose(string resultRaw) => RouletteLiveResult.Diagnose(resultRaw);

    public string ResultWords(string resultRaw)
    {
        if (RouletteLiveResult.TryRead(resultRaw) is not { } result)
        {
            return resultRaw;
        }

        var number = result.Number.ToString(CultureInfo.InvariantCulture);
        var words = Wheel.ColorOf(result.Number) switch
        {
            PocketColor.Red => number + " Đỏ",
            PocketColor.Black => number + " Đen",
            _ => number,
        };

        return result.HitMultiplier is { } multiplier
            ? string.Create(CultureInfo.InvariantCulture, $"{words} · X{multiplier}")
            : words;
    }
}
