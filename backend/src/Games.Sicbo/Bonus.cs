namespace Games.Sicbo;

/// <summary>
/// The toad's bonus ("Thiềm Thừ", help_info_nhanthuong.png): a round may give one winning gate a multiplier of 2, 5, 10 or
/// 88, and every bet on that gate gets back stake × rate × multiplier ("Tiền thắng = Tiền cược x Tỷ lệ trả thưởng của tụ x
/// Tỷ lệ nhân thưởng"). The client draws each multiplier with its own sprite (Config3979.ts MAP_BONUS_INDEX_SPRITE
/// {2, 5, 10, 88}). Its gate is one the round's dice win (<see cref="RoundRules.Settle"/> refuses any other).
/// </summary>
public readonly record struct RoundBonus
{
    public RoundBonus(int gateId, int multiplier)
    {
        GateId = Gates.IsValid(gateId) ? gateId : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate id is 1 to 52.");
        Multiplier = BonusMultipliers.IsValid(multiplier)
            ? multiplier
            : throw new ArgumentOutOfRangeException(nameof(multiplier), multiplier, "A bonus multiplies by 2, 5, 10 or 88.");
    }

    public int GateId { get; }

    public int Multiplier { get; }
}

public static class BonusMultipliers
{
    public const int Highest = 88;

    /// <summary>The four multipliers, in the client's sprite order.</summary>
    public static IReadOnlyList<int> All { get; } = [2, 5, 10, Highest];

    public static bool IsValid(int multiplier) => multiplier is 2 or 5 or 10 or Highest;
}

/// <summary>
/// How often a round has a bonus and how its multiplier is chosen. Neither is printed anywhere in the client: the values
/// come from measuring the live game (docs/THIET-KE-SICBO.md).
/// </summary>
/// <param name="ChanceBasisPoints">The chance a round has a bonus, in basis points (0 to 10,000).</param>
/// <param name="Weights">The relative weight of each of <see cref="BonusMultipliers.All"/>, in that order.</param>
/// <param name="EligibleKinds">The kinds of gate a bonus may fall on.</param>
public sealed record BonusOdds
{
    public BonusOdds(int chanceBasisPoints, IReadOnlyList<int> weights, IReadOnlyCollection<GateKind> eligibleKinds)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(eligibleKinds);
        if (chanceBasisPoints is < 0 or > 10_000)
        {
            throw new ArgumentOutOfRangeException(nameof(chanceBasisPoints), chanceBasisPoints, "The chance is 0 to 10,000 basis points.");
        }

        if (weights.Count != BonusMultipliers.All.Count || weights.Any(weight => weight < 0))
        {
            throw new ArgumentException("One non-negative weight for each of 2, 5, 10 and 88.", nameof(weights));
        }

        var totalWeight = weights.Sum(weight => (long)weight);
        if (chanceBasisPoints > 0 && (totalWeight == 0 || totalWeight > int.MaxValue))
        {
            throw new ArgumentException("A bonus that can happen needs weights adding up to 1 … int.MaxValue.", nameof(weights));
        }

        if (chanceBasisPoints > 0 && (eligibleKinds.Count == 0 || eligibleKinds.Any(kind => !Enum.IsDefined(kind))))
        {
            throw new ArgumentException("A bonus that can happen needs at least one known kind of gate to fall on.", nameof(eligibleKinds));
        }

        ChanceBasisPoints = chanceBasisPoints;
        Weights = [.. weights];
        TotalWeight = (int)totalWeight;
        EligibleKinds = [.. eligibleKinds.Distinct().Order()];
    }

    /// <summary>No round ever has a bonus.</summary>
    public static BonusOdds Never { get; } = new(0, [0, 0, 0, 0], []);

    /// <summary>
    /// The odds the owner approved on 2026-10-11 (docs/THIET-KE-SICBO.md §4.1, Q1): 3 % of rounds; the gate drawn evenly among
    /// the winning doubles, two-dice combinations and totals; ×2 40 %, ×5 30 %, ×10 25 %, ×88 5 %. The live game gives 6 %
    /// of rounds ×10 on those kinds — which returns 104.9 % on totals 7 and 14, and 103.77 % on Tài/Xỉu/Chẵn/Lẻ were every
    /// winning gate eligible; these keep every gate at or below Tài/Xỉu's 97.22 % (pinned by BonusReturnTests).
    /// </summary>
    public static BonusOdds Approved { get; } =
        new(300, [40, 30, 25, 5], [GateKind.SpecificDouble, GateKind.TwoDiceCombination, GateKind.Total]);

    public int ChanceBasisPoints { get; }

    public IReadOnlyList<int> Weights { get; }

    public int TotalWeight { get; }

    public IReadOnlyList<GateKind> EligibleKinds { get; }

    public bool IsEligible(GateKind kind) => EligibleKinds.Contains(kind);
}

public static class BonusDraw
{
    /// <summary>
    /// Whether the round has a bonus, and if so on which gate and with which multiplier. The gate is drawn with equal
    /// chance among the gates <paramref name="dice"/> win whose kind is eligible — whatever was bet on them (the owner,
    /// 2026-10-11: "chọn cửa thưởng đều ngẫu nhiên", within the kinds of Q1); the multiplier by
    /// <see cref="BonusOdds.Weights"/>. Draws, in order: the chance (if it is above 0), the gate, the multiplier. A roll that
    /// wins no eligible gate (1-1-1 and 6-6-6 under the approved odds) has no bonus, whatever the chance drew.
    /// </summary>
    public static RoundBonus? Draw(Dice dice, BonusOdds odds, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(odds);
        ArgumentNullException.ThrowIfNull(random);
        if (odds.ChanceBasisPoints == 0 || random.NextBelow(10_000) >= odds.ChanceBasisPoints)
        {
            return null;
        }

        var eligible = Gates.Winning(dice).Where(id => odds.IsEligible(Gates.Of(id).Kind)).ToList();
        if (eligible.Count == 0)
        {
            return null;
        }

        var gateId = eligible[random.NextBelow(eligible.Count)];
        var pick = random.NextBelow(odds.TotalWeight);
        for (var i = 0; i < odds.Weights.Count; i++)
        {
            if (pick < odds.Weights[i])
            {
                return new RoundBonus(gateId, BonusMultipliers.All[i]);
            }

            pick -= odds.Weights[i];
        }

        throw new InvalidOperationException("The random source returned a value out of range.");
    }
}
