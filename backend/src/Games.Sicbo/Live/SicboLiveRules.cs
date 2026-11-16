using System.Collections.Frozen;
using System.Globalization;
using Platform.Core.Live;

namespace Games.Sicbo.Live;

/// <summary>
/// The rules of Sicbo Live (gid 322, the C5 table 77783; docs/THIET-KE-SICBO-LIVE.md §3): the family's 52 gates and dice, paid as the page's
/// own rules image says (<see cref="SicboLivePaytable"/>), on the Dealer's three dice. No rake. A player may not hold both Tài and Xỉu, nor
/// both Chẵn and Lẻ, in one round (the owner's Q6, 2026-11-17, as on 305/306). Pure: the result comes from the Dealer.
/// </summary>
public sealed class SicboLiveRules : ILiveRules
{
    /// <summary>The client's gid of Sicbo Live (c5-sicbo-livestream r000/C5SBL_Define.ts:144).</summary>
    public const short Id = 322;

    /// <summary>
    /// The limits the owner approved on 2026-11-17 (Q5): the page's smallest chip (10K) at least and in whole steps of it — every chip and
    /// every "bet again × 2" the page makes is one (r000/C5SBL_GameController.ts:212, 676-691) —, 500 million a gate, as the page itself stops
    /// and says ("Bạn không thể cược quá 500M một cửa!": r000/C5SBL_BetButton.ts:86, r000/C5SBL_GameController.ts:657-661), and every gate
    /// full a round (the page knows no round limit).
    /// </summary>
    public static LiveStakeLimits StakeLimits { get; } =
        new(LeastBet: 10_000, StakeUnit: 10_000, MostPerGate: 500_000_000, MostPerRound: Sicbo.Gates.Count * 500_000_000L);

    private static readonly short Even = Gate(GateKind.Even);
    private static readonly short Odd = Gate(GateKind.Odd);
    private static readonly short Tai = Gate(GateKind.Tai);
    private static readonly short Xiu = Gate(GateKind.Xiu);

    private static readonly IReadOnlyList<IReadOnlyList<short>> Pairs = [[Tai, Xiu], [Even, Odd]];

    private static readonly string[] Faces = ["MỘT", "HAI", "BA", "BỐN", "NĂM", "SÁU"];

    public short GameId => Id;

    public IReadOnlyList<short> Gates => SicboLiveGates.All;

    public LiveStakeLimits Limits => StakeLimits;

    public IReadOnlyList<IReadOnlyList<short>> ExclusiveGates => Pairs;

    public int RakeBp => 0;

    public IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (SicboLiveGates.DiceOf(resultRaw) is not { } dice)
        {
            return null;
        }

        var returns = new Dictionary<short, int>(Sicbo.Gates.Count);
        foreach (var gate in Sicbo.Gates.All)
        {
            returns[(short)gate.Id] = SicboLivePaytable.ReturnMultiple(gate, dice) * LiveSettlement.BasisPoints;
        }

        return returns.ToFrozenDictionary();
    }

    /// <summary>
    /// A gate as the live board writes it (spr_full_board.png): Tài, Xỉu, Chẵn, Lẻ, "Bão Bất Kỳ", the single faces MỘT…SÁU; the dice it draws
    /// for the doubles, triples, combinations and totals said as the family's history says them — "Đôi(n)", "Bão(n)", "Cặp(a-b)", "Tổng(n)"
    /// (HistoryRounds.SicboGate).
    /// </summary>
    public string GateWords(short gate)
    {
        if (!Sicbo.Gates.IsValid(gate))
        {
            return string.Create(CultureInfo.InvariantCulture, $"Cửa {gate}");
        }

        var family = Sicbo.Gates.Of(gate);
        return family.Kind switch
        {
            GateKind.Even => "Chẵn",
            GateKind.Odd => "Lẻ",
            GateKind.Tai => "Tài",
            GateKind.Xiu => "Xỉu",
            GateKind.SpecificDouble => string.Create(CultureInfo.InvariantCulture, $"Đôi({family.Face})"),
            GateKind.AnyTriple => "Bão Bất Kỳ",
            GateKind.SpecificTriple => string.Create(CultureInfo.InvariantCulture, $"Bão({family.Face})"),
            GateKind.TwoDiceCombination => string.Create(CultureInfo.InvariantCulture, $"Cặp({family.Face}-{family.OtherFace})"),
            GateKind.SingleFace => Faces[family.Face - 1],
            _ => string.Create(CultureInfo.InvariantCulture, $"Tổng({family.Total})"),
        };
    }

    /// <summary>
    /// <c>"145"</c> ⇒ <c>"1-4-5(Tài, Chẵn)"</c>, a triple <c>"444"</c> ⇒ <c>"4-4-4(Bão)"</c> (Tài Xỉu Live's shape; a triple is neither side,
    /// as the page's history says it, r004/C5SBL_SessionHistory.ts:238); anything else as stored.
    /// </summary>
    public string ResultWords(string resultRaw)
    {
        if (SicboLiveGates.DiceOf(resultRaw) is not { } dice)
        {
            return resultRaw;
        }

        if (dice.IsTriple)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{dice.First}-{dice.Second}-{dice.Third}(Bão)");
        }

        var side = dice.Total >= 11 ? "Tài" : "Xỉu";
        var parity = dice.Total % 2 == 0 ? "Chẵn" : "Lẻ";
        return string.Create(CultureInfo.InvariantCulture, $"{dice.First}-{dice.Second}-{dice.Third}({side}, {parity})");
    }

    private static short Gate(GateKind kind) => (short)Sicbo.Gates.All.Single(gate => gate.Kind == kind).Id;
}
