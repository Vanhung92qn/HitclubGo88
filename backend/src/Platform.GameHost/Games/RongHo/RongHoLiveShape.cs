namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// The shape Rồng Hổ's virtual table draws its guests' bets to (<see cref="RongHoVirtualPlan"/>). No live Rồng Hổ table was
/// measured: the amounts, the entries a round, the ramp and the golds are the live Rồng Hổ table's (28 rounds,
/// 2026-10-15, docs/THIET-KE-BAU-CUA.md §11) — a house table of the same client family —, the gates Rồng Hổ's own proposal.
/// Weights are counts: a table of them is a distribution, not a sum to keep.
/// </summary>
internal static class RongHoLiveShape
{
    /// <summary>
    /// The share of the guests WITH MONEY that bet in a round: the live table's 19 bettors of 43 at it (44 %) over the 77 %
    /// of them holding any money.
    /// </summary>
    public const double BetChance = 0.57;

    /// <summary>Chip entries a bettor puts down in a round — one gate, one amount each (901 <c>ps[].b[]</c>): count by entries.</summary>
    public static readonly IReadOnlyList<(int Entries, int Weight)> EntriesARound =
    [
        (1, 46), (2, 120), (3, 44), (4, 67), (5, 50), (6, 120), (7, 15), (8, 18), (9, 14), (10, 12),
        (11, 6), (12, 17), (13, 1), (14, 3), (15, 2), (16, 1), (17, 1), (18, 1), (20, 1),
    ];

    /// <summary>The amount of one entry, as told: count by amount (the few odd sums of several chips left out).</summary>
    public static readonly IReadOnlyList<(long Amount, int Weight)> EntryAmounts =
    [
        (1_000, 711), (2_000, 72), (3_000, 49), (5_000, 480), (10_000, 608), (15_000, 72), (20_000, 121),
        (50_000, 141), (100_000, 184), (500_000, 13), (1_000_000, 7),
    ];

    /// <summary>
    /// The gate of one entry, per thousand, by index (index i is eid i + 1: Rồng, Hổ, Hòa, Rồng Đen, Hổ Đen, Rồng Đỏ, Hổ Đỏ). No
    /// live Rồng Hổ table was measured: the proposal of docs/THIET-KE-RONG-HO.md §7 — the two sides alike, the tie and the
    /// colours thin.
    /// </summary>
    public static readonly IReadOnlyList<int> GateWeights = [380, 380, 60, 45, 45, 45, 45];

    /// <summary>
    /// The money ramp: the share of a round's money in by a share of its betting time — 10 % of the time 9 %, 25 % 20 %, 50 %
    /// 36 %, 80 % 65 %, 90 % 82 % — straight between the measured points. Entries are spread along it.
    /// </summary>
    private static readonly (double Time, double Share)[] RampPoints = [(0, 0), (0.1, 0.09), (0.25, 0.20), (0.5, 0.36), (0.8, 0.65), (0.9, 0.82), (1, 1)];

    /// <summary>
    /// The gold of the players at the table (202 <c>ps</c> and joiners, 186 of them) by quantile: a fifth with nothing, half
    /// under 100K, a tenth over 5 million, the richest ~96 million.
    /// </summary>
    private static readonly (double Quantile, long Gold)[] GoldQuantiles =
    [
        (0.20, 0), (0.25, 340), (0.30, 670), (0.40, 30_000), (0.50, 100_000), (0.60, 300_000), (0.70, 678_400),
        (0.75, 1_003_150), (0.80, 2_084_766), (0.90, 5_083_400), (0.95, 8_206_275), (0.99, 95_638_430), (1.00, 120_000_000),
    ];

    /// <summary>The share of the round's betting time by which <paramref name="moneyShare"/> of its money is in (the ramp's inverse).</summary>
    public static double TimeOf(double moneyShare)
    {
        var share = Math.Clamp(moneyShare, 0, 1);
        for (var i = 1; i < RampPoints.Length; i++)
        {
            var (time, reached) = RampPoints[i];
            if (share <= reached)
            {
                var (timeBefore, reachedBefore) = RampPoints[i - 1];
                return timeBefore + ((time - timeBefore) * (share - reachedBefore) / (reached - reachedBefore));
            }
        }

        return 1;
    }

    /// <summary>
    /// The gold at quantile <paramref name="u"/> of the live table's players (0..1): nothing below the fifth, then straight
    /// between the measured quantiles in the logarithm, whole thousands — as every amount a guest bets or wins.
    /// </summary>
    public static long GoldAt(double u)
    {
        var q = Math.Clamp(u, 0, 1);
        if (q <= GoldQuantiles[0].Quantile)
        {
            return 0;
        }

        for (var i = 1; i < GoldQuantiles.Length; i++)
        {
            var (quantile, gold) = GoldQuantiles[i];
            if (q <= quantile)
            {
                var (quantileBefore, goldBefore) = GoldQuantiles[i - 1];
                var lowLog = Math.Log(Math.Max(goldBefore, 1));
                var highLog = Math.Log(Math.Max(gold, 1));
                var drawn = Math.Exp(lowLog + ((highLog - lowLog) * (q - quantileBefore) / (quantile - quantileBefore)));
                return (long)Math.Round(drawn / 1_000) * 1_000;
            }
        }

        return GoldQuantiles[^1].Gold;
    }
}
