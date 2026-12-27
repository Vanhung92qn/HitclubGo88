namespace Games.Sicbo;

/// <summary>
/// The badge the client draws beside a raised rate: none, "×2" or "×3" (GameDefine3932.js:236-240 <c>BONUS_TYPES</c>
/// {SINGLE: 1, DOUBLE: 2, TRIPLE: 3}; AssetsManager3932.js:95-111 picks the sprite, and SINGLE has none). It is only
/// decoration, so it must never lie: <see cref="RaisedGate"/> refuses a <see cref="Doubled"/> that is not exactly twice
/// the gate's own rate and a <see cref="Tripled"/> that is not exactly three times it.
/// </summary>
public enum GateBonusBadge
{
    /// <summary>No badge: a raise that is neither double nor triple (the ladder's smallest step).</summary>
    None = 1,

    Doubled = 2,

    Tripled = 3,
}

/// <summary>
/// One gate whose rate "Tụ Phú Quý" raised for this round. Its three numbers are what the wire carries, absolute and
/// never recomputed: <c>gb</c> is a comma list of <c>gateType:normalPayout:payout:bonusType</c>
/// (GameWriter3932.js:298-317), read on the player frame and on joining (lines 1437, 721).
/// </summary>
/// <param name="GateId">The gate, 1 to 52.</param>
/// <param name="NormalPayout">The gate's own rate, before the raise — the client animates up from it.</param>
/// <param name="Payout">The raised rate: the number the client prints, and the multiple settlement pays.</param>
/// <param name="Badge">Which badge the client draws, if any.</param>
public readonly record struct RaisedGate
{
    public RaisedGate(int gateId, int normalPayout, int payout, GateBonusBadge badge)
    {
        GateId = Gates.IsValid(gateId) ? gateId : throw new ArgumentOutOfRangeException(nameof(gateId), gateId, "A gate id is 1 to 52.");
        if (normalPayout < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(normalPayout), normalPayout, "A gate's rate is at least 1.");
        }

        if (!Enum.IsDefined(badge))
        {
            throw new ArgumentOutOfRangeException(nameof(badge), badge, "The client knows three badges.");
        }

        // The former operator's own rules page: "Tỷ lệ trả thưởng mới sẽ luôn cao hơn tỷ lệ trả thưởng gốc"
        // (Sprites/content_bonus.png). And the badge says what it means.
        var expected = badge switch
        {
            GateBonusBadge.Doubled => 2 * normalPayout,
            GateBonusBadge.Tripled => 3 * normalPayout,
            _ => payout,
        };

        if (payout <= normalPayout || payout != expected)
        {
            throw new ArgumentOutOfRangeException(
                nameof(payout),
                payout,
                $"A raised rate is above {normalPayout}, and a {badge} badge means exactly {expected}.");
        }

        NormalPayout = normalPayout;
        Payout = payout;
        Badge = badge;
    }

    public int GateId { get; }

    public int NormalPayout { get; }

    public int Payout { get; }

    public GateBonusBadge Badge { get; }
}

/// <summary>
/// The ladder a raise climbs. Three steps, one per badge, so the client's two badges stay honest: half as much again
/// (rounded up, no badge), twice (×2), three times (×3). <see cref="HighestMultiple"/> is what a gate can ever pay per
/// coin above its own rate — what a bet's admission checks the JavaScript-safe range against.
/// </summary>
public static class GateBonusSteps
{
    /// <summary>The most a raise multiplies a gate's rate by.</summary>
    public const int HighestMultiple = 3;

    /// <summary>The three steps, smallest first — the order <see cref="GateBonusOdds.Weights"/> is given in.</summary>
    public static IReadOnlyList<GateBonusBadge> All { get; } = [GateBonusBadge.None, GateBonusBadge.Doubled, GateBonusBadge.Tripled];

    /// <summary>
    /// What <paramref name="normalRate"/> becomes on <paramref name="badge"/>: ⌈3r/2⌉, 2r or 3r. Whole numbers only —
    /// the client prints the rate as "x" + the number (GateBonus3932.js:100), so a fraction would show as one.
    /// </summary>
    public static int RaisedRate(int normalRate, GateBonusBadge badge)
    {
        if (normalRate < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(normalRate), normalRate, "A gate's rate is at least 1.");
        }

        return badge switch
        {
            GateBonusBadge.None => ((3 * normalRate) + 1) / 2,
            GateBonusBadge.Doubled => 2 * normalRate,
            GateBonusBadge.Tripled => HighestMultiple * normalRate,
            _ => throw new ArgumentOutOfRangeException(nameof(badge), badge, "The client knows three badges."),
        };
    }
}

/// <summary>
/// How often each gate rises and how far. The chance is PER GATE and differs by gate on purpose: it is chosen so that
/// every gate that can rise returns the same 95 % over the 216 rolls, the raise included — a gate whose own rate returns
/// less rises more often. No gate may return more than Tài/Xỉu's 210/216 = 97.22 % (pinned by
/// <c>GateBonusReturnTests</c>), which is why Chẵn, Lẻ, Tài and Xỉu never rise: they are already there.
/// </summary>
public sealed record GateBonusOdds
{
    private readonly int[] _chance;

    /// <param name="chanceBasisPoints">The chance of each of the 52 gates, by id, in basis points (0 to 10,000); 0 never rises.</param>
    /// <param name="weights">The relative weight of each of <see cref="GateBonusSteps.All"/>, in that order.</param>
    public GateBonusOdds(IReadOnlyList<int> chanceBasisPoints, IReadOnlyList<int> weights)
    {
        ArgumentNullException.ThrowIfNull(chanceBasisPoints);
        ArgumentNullException.ThrowIfNull(weights);
        if (chanceBasisPoints.Count != Gates.Count)
        {
            throw new ArgumentException("One chance for each of the 52 gates, by id.", nameof(chanceBasisPoints));
        }

        if (chanceBasisPoints.Any(chance => chance is < 0 or > 10_000))
        {
            throw new ArgumentOutOfRangeException(nameof(chanceBasisPoints), "A chance is 0 to 10,000 basis points.");
        }

        if (weights.Count != GateBonusSteps.All.Count || weights.Any(weight => weight < 0))
        {
            throw new ArgumentException("One non-negative weight for each of the three steps.", nameof(weights));
        }

        var totalWeight = weights.Sum(weight => (long)weight);
        var canRise = chanceBasisPoints.Any(chance => chance > 0);
        if (canRise && (totalWeight == 0 || totalWeight > int.MaxValue))
        {
            throw new ArgumentException("A gate that can rise needs weights adding up to 1 … int.MaxValue.", nameof(weights));
        }

        _chance = [.. chanceBasisPoints];
        Weights = [.. weights];
        TotalWeight = (int)totalWeight;
        CanRise = canRise;
    }

    /// <summary>No gate ever rises: a version without Tụ Phú Quý.</summary>
    public static GateBonusOdds Never { get; } = new([.. Enumerable.Repeat(0, Gates.Count)], [0, 0, 0]);

    /// <summary>
    /// Sicbo Super's table (docs/cong/go88/THIET-KE-SICBO-SUPER.md §4). Steps weighted 40 / 35 / 25, and each gate's
    /// chance solved from them so the gate's whole return is 95 %: q = (0.95 / base − 1) / (E[step] − 1), rounded to
    /// basis points. Đôi 2281 · Bão bất kỳ 977 · Bộ ba 1272 · Cặp số 1333 · Tổng 4 and 17 1152 · 5 and 16 977 ·
    /// 6 and 15 1333 · 7 and 14 491 · 8 and 13 799 · 9 and 12 1600 · 10 and 11 795. Chẵn, Lẻ, Tài and Xỉu never rise
    /// (already 97.22 %); nor does Cược một mặt, whose rate is a ladder of three (x2 / x3 / x4) that one <c>payout</c>
    /// cannot carry and whose x3 and x4 labels are a list shared by all six faces, with no gate id
    /// (GameWriter3932.js:474-484, CompoBet3932.js:91-97). Expect 5.66 raised gates a round; 99.78 % of rounds have one.
    /// </summary>
    public static GateBonusOdds Super { get; } = new([.. Gates.All.Select(SuperChance)], [40, 35, 25]);

    public IReadOnlyList<int> Weights { get; }

    public int TotalWeight { get; }

    /// <summary>Whether any gate can rise at all: the frames of a version where none can never mention Tụ Phú Quý.</summary>
    public bool CanRise { get; }

    /// <summary>The chance of the gate, in basis points; 0 when it never rises.</summary>
    public int ChanceOf(int gateId) => _chance[Gates.Of(gateId).Id - 1];

    private static int SuperChance(Gate gate) => gate.Kind switch
    {
        GateKind.Even or GateKind.Odd or GateKind.Tai or GateKind.Xiu or GateKind.SingleFace => 0,
        GateKind.SpecificDouble => 2_281,
        GateKind.AnyTriple => 977,
        GateKind.SpecificTriple => 1_272,
        GateKind.TwoDiceCombination => 1_333,
        GateKind.Total => gate.Total switch
        {
            4 or 17 => 1_152,
            5 or 16 => 977,
            6 or 15 => 1_333,
            7 or 14 => 491,
            8 or 13 => 799,
            9 or 12 => 1_600,
            _ => 795,
        },
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate.Kind, "Unknown gate kind."),
    };
}

/// <summary>
/// "Tụ Phú Quý", the rich gate of Sicbo Super (3407). The former operator's own rules page says what it is
/// (Client/hitclub/assets/subgames/ktek_rng_3932/Sprites/content_bonus.png, the help popup's second tab): "Sau khi kết
/// thúc cược, mỗi tụ sẽ có cơ hội biến thành Tụ Phú Quý · Tụ Phú Quý sẽ thay đổi tỷ lệ trả thưởng trên tụ thành tỷ lệ
/// trả thưởng mới một cách ngẫu nhiên · Tỷ lệ trả thưởng mới sẽ luôn cao hơn tỷ lệ trả thưởng gốc · Tỷ lệ trả thưởng
/// trên Tụ Phú Quý sẽ trở về tỷ lệ trả thưởng gốc vào cuối ván."
/// <para>
/// It is NOT the toad (<see cref="BonusDraw"/>): the toad is drawn with the dice at the open and lands only on a gate
/// the dice win; this is drawn when BETTING CLOSES, before the reveal, and lands on any gate — nobody, the house
/// included, knows yet which gates win. Every gate is drawn on its own, so a round has as many raised gates as it has.
/// </para>
/// </summary>
public static class GateBonusDraw
{
    /// <summary>
    /// The round's raised gates, by ascending gate id. For each gate in turn the draw asks the source once for the
    /// chance and, only when that hits, once more for the step — a fixed order, so a round replays from a recorded
    /// source exactly. Drawn at the close and stored with it: settlement reads what was stored and never draws again,
    /// so a round that is cut off mid-way comes back with the same raised gates.
    /// </summary>
    public static IReadOnlyList<RaisedGate> Draw(GateBonusOdds odds, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(odds);
        ArgumentNullException.ThrowIfNull(random);
        if (!odds.CanRise)
        {
            return [];
        }

        var raised = new List<RaisedGate>();
        foreach (var gate in Gates.All)
        {
            var chance = odds.ChanceOf(gate.Id);
            if (chance == 0 || random.NextBelow(10_000) >= chance)
            {
                continue;
            }

            var badge = PickStep(odds, random);
            var normal = Paytable.ListedReturn(gate);
            raised.Add(new RaisedGate(gate.Id, normal, GateBonusSteps.RaisedRate(normal, badge), badge));
        }

        return raised;
    }

    private static GateBonusBadge PickStep(GateBonusOdds odds, IRandomSource random)
    {
        var pick = random.NextBelow(odds.TotalWeight);
        for (var i = 0; i < odds.Weights.Count; i++)
        {
            if (pick < odds.Weights[i])
            {
                return GateBonusSteps.All[i];
            }

            pick -= odds.Weights[i];
        }

        throw new InvalidOperationException("The random source returned a value out of range.");
    }
}
