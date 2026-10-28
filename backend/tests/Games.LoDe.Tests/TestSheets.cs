namespace Games.LoDe.Tests;

/// <summary>Sheets for the tests: two published draws, and blank sheets with chosen numbers.</summary>
internal static class TestSheets
{
    /// <summary>
    /// The North draw of 28 October 2026 as published (xskt.com.vn RSS and minhngoc.net.vn agree). Its lô, in sheet order:
    /// 75 90 31 68 39 73 08 41 27 88 48 83 50 61 28 17 85 52 75 61 01 97 49 58 30 05 41 — 75, 41 and 61 twice.
    /// </summary>
    public static PrizeSheet North28Oct2026 { get; } = new(
        SheetLayout.North,
        [
            "74175",
            "18190",
            "62731", "30468",
            "95839", "63573", "61608", "11741", "53427", "95088",
            "4748", "4683", "0750", "5861",
            "5728", "8517", "1385", "6152", "3575", "1561",
            "001", "997", "249",
            "58", "30", "05", "41",
        ]);

    /// <summary>
    /// Cần Thơ, 28 October 2026 (South) as published. Its lô, in sheet order:
    /// 55 98 76 41 60 10 84 90 04 04 38 28 95 01 04 05 43 59 — 04 three times.
    /// </summary>
    public static PrizeSheet CanTho28Oct2026 { get; } = new(
        SheetLayout.CentralAndSouth,
        [
            "155455",
            "71298",
            "81976",
            "02541", "36560",
            "63510", "35884", "14690", "59504", "54504", "43938", "42228",
            "2295",
            "7001", "1504", "3205",
            "043",
            "59",
        ]);

    /// <summary>A sheet of nines (lô 99, lô 3 số 999) except the numbers given, by prize and place in the prize.</summary>
    public static PrizeSheet With(SheetLayout layout, params (Prize Prize, int Index, string Number)[] numbers)
    {
        var all = new List<string>();
        foreach (var tier in layout.Tiers)
        {
            for (var index = 0; index < tier.Count; index++)
            {
                var given = numbers.Where(n => n.Prize == tier.Prize && n.Index == index).Select(n => n.Number).ToList();
                all.Add(given.Count == 1 ? given[0] : new string('9', tier.Digits));
            }
        }

        return new PrizeSheet(layout, all);
    }
}
