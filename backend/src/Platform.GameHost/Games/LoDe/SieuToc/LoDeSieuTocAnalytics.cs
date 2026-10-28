using System.Globalization;
using Games.LoDe;

namespace Platform.GameHost.Games.LoDe.SieuToc;

/// <summary>
/// The numbers' statistics of the client's analytics popup (docs/HOP-DONG-LO-DE.md §2.9): its three lists, under the scene's
/// titles by place (LongTimes at the left under "Chưa Về", Inc under "Xuất hiện nhiều", Aba under "Xuất hiện ít"). A number
/// is a lô — the last two digits of a prize — counted at every prize it comes out in, as a Lô 2 số ticket is paid
/// (<see cref="BetKinds.FaceOf"/>). Pure: the host reads the sheets, this counts them.
/// </summary>
/// <remarks>
/// What the client draws decides the rest, the original server's being unknown (contract §5, item 1): an item with
/// <c>existed</c> shows "N lần" and an arrow by the sign of <c>change</c> with its size (LDSTAnalyticsItem.ts:39-45); one
/// without shows <c>longtimes</c> as "N lần". So <c>existed</c> is how many times the number came out in the counted draws,
/// <c>change</c> that count less the one of as many draws before them, and <c>longtimes</c> how many draws have gone by since
/// it last came out — all of them when it never did in the counted draws.
/// </remarks>
internal static class LoDeSieuTocAnalytics
{
    /// <summary>A number and how often it came out in the counted draws, and how much more than in as many before them.</summary>
    internal sealed record NumberCount(string Number, int Appearances, int Change);

    /// <summary>A number and how many of the counted draws, newest first, went by before it came out.</summary>
    internal sealed record NumberGap(string Number, int DrawsSince);

    internal sealed record Statistics(IReadOnlyList<NumberGap> LongestOut, IReadOnlyList<NumberCount> Most, IReadOnlyList<NumberCount> Least);

    /// <param name="sheets">Newest first: the first <paramref name="counted"/> are counted, the next as many are what they are compared with.</param>
    /// <param name="listed">How many numbers each list has at most.</param>
    public static Statistics Count(IReadOnlyList<PrizeSheet> sheets, int counted, int listed)
    {
        ArgumentNullException.ThrowIfNull(sheets);
        ArgumentOutOfRangeException.ThrowIfLessThan(counted, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(listed, 1);
        var window = Math.Min(counted, sheets.Count);
        var appearances = new int[100];
        var before = new int[100];
        var since = new int?[100];
        for (var index = 0; index < sheets.Count && index < 2 * counted; index++)
        {
            var sheet = sheets[index];
            foreach (var position in sheet.Positions)
            {
                var lot = LotOf(sheet, position);
                if (index < counted)
                {
                    appearances[lot]++;
                    since[lot] ??= index;
                }
                else
                {
                    before[lot]++;
                }
            }
        }

        var numbers = Enumerable.Range(0, 100).ToList();
        return new Statistics(
            [.. numbers
                .Select(lot => new NumberGap(NumberOf(lot), since[lot] ?? window))
                .Where(gap => gap.DrawsSince > 0)
                .OrderByDescending(gap => gap.DrawsSince).ThenBy(gap => gap.Number, StringComparer.Ordinal)
                .Take(listed)],
            [.. numbers
                .Where(lot => appearances[lot] > 0)
                .Select(lot => new NumberCount(NumberOf(lot), appearances[lot], appearances[lot] - before[lot]))
                .OrderByDescending(count => count.Appearances).ThenBy(count => count.Number, StringComparer.Ordinal)
                .Take(listed)],
            // A number that never came out shows no count (falsy existed, LDSTAnalyticsItem.ts:43): it is in "Chưa Về".
            [.. numbers
                .Where(lot => appearances[lot] > 0)
                .Select(lot => new NumberCount(NumberOf(lot), appearances[lot], appearances[lot] - before[lot]))
                .OrderBy(count => count.Appearances).ThenBy(count => count.Number, StringComparer.Ordinal)
                .Take(listed)]);
    }

    private static int LotOf(PrizeSheet sheet, SheetPosition position) =>
        int.Parse(
            BetKinds.FaceOf(BetKind.AnyPrize2, sheet.Layout, position)
                ?? throw new InvalidOperationException($"{position.Prize} prize has no lô on a {sheet.Layout} sheet."),
            NumberStyles.None,
            CultureInfo.InvariantCulture);

    private static string NumberOf(int lot) => lot.ToString("D2", CultureInfo.InvariantCulture);
}
