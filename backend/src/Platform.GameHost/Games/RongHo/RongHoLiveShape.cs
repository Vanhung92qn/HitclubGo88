namespace Platform.GameHost.Games.RongHo;

/// <summary>
/// The shape of a measured Rồng Hổ table's betting (28 rounds, 2026-10-15, docs/THIET-KE-BAU-CUA.md §11 — a house table of the same
/// client family): how many chip entries a bettor puts down in a round, and how its money comes in along the betting time. Weights are
/// counts: a table of them is a distribution, not a sum to keep.
/// </summary>
internal static class RongHoLiveShape
{
    /// <summary>Chip entries a bettor puts down in a round — one gate, one amount each (901 <c>ps[].b[]</c>): count by entries.</summary>
    public static readonly IReadOnlyList<(int Entries, int Weight)> EntriesARound =
    [
        (1, 46), (2, 120), (3, 44), (4, 67), (5, 50), (6, 120), (7, 15), (8, 18), (9, 14), (10, 12),
        (11, 6), (12, 17), (13, 1), (14, 3), (15, 2), (16, 1), (17, 1), (18, 1), (20, 1),
    ];

    /// <summary>
    /// The money ramp: the share of a round's money in by a share of its betting time — 10 % of the time 9 %, 25 % 20 %, 50 %
    /// 36 %, 80 % 65 %, 90 % 82 % — straight between the measured points. Entries are spread along it.
    /// </summary>
    private static readonly (double Time, double Share)[] RampPoints = [(0, 0), (0.1, 0.09), (0.25, 0.20), (0.5, 0.36), (0.8, 0.65), (0.9, 0.82), (1, 1)];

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
}
