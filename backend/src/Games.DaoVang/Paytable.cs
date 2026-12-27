using Platform.Core.Ledger;

namespace Games.DaoVang;

/// <summary>
/// What a session pays (docs/cong/go88/HOP-DONG-DAO-VANG.md §2; the portal lead, 2026-12-27). The client prints no table of its
/// own and its bundle holds no rules image: it draws whatever the <c>al</c> of the subscribe frame sends
/// (DaoVangRewardPanel.ts:56-58, DaoVangRewardItem.ts:205-206). So the table is ours, and ONE table serves both the frame the
/// player reads and the money paid — the lead's rule: what the player is shown is what the player is paid.
/// </summary>
/// <remarks>
/// <para>
/// With <paramref name="mines"/> bombs among <see cref="Board.Cells"/> rocks, opening <c>gold</c> of them without a bomb has
/// probability C(20−m, k) / C(20, k), so the fair factor is its reciprocal and the game's is
/// <c>RTP × C(20, k) / C(20−m, k)</c>, floored to two decimals. The factor is held in HUNDREDTHS, a whole number: no
/// <c>double</c> ever touches money (CLAUDE.md rule 8).
/// </para>
/// <para>
/// The largest factor is 179 213.32 (ten bombs, all ten gold); with <see cref="BetAdmission.MostStake"/> the largest payout is
/// about 1.79·10¹³, well inside what the client's JavaScript holds exactly (rule 13). <see cref="Paid"/> checks it all the same.
/// </para>
/// </remarks>
public static class Paytable
{
    /// <summary>The return to the player, in parts of ten thousand: 97 % (the lead, 2026-12-27).</summary>
    public const int RtpBasisPoints = 9_700;

    /// <summary>A factor is kept in hundredths: 102 is 1.02×, what the client prints as "1.02x".</summary>
    public const long FactorScale = 100;

    private const int BasisPointScale = 10_000;

    /// <summary>C(n, k) for n up to <see cref="Board.Cells"/>: the largest is C(20, 10) = 184 756.</summary>
    private static readonly long[][] Choose = BuildChoose();

    /// <summary>Row <c>m</c> is the factors of a board with <c>m</c> bombs, in hundredths, for 1…20−m gold found.</summary>
    private static readonly long[][] Rows = BuildRows();

    /// <summary>
    /// The factor, in hundredths, of a board of <paramref name="mines"/> bombs with <paramref name="gold"/> rocks of gold already
    /// broken (1…20−mines).
    /// </summary>
    public static long FactorOf(int mines, int gold)
    {
        var row = RowOf(mines);
        return gold >= 1 && gold <= row.Count
            ? row[gold - 1]
            : throw new ArgumentOutOfRangeException(nameof(gold), gold, $"A board of {mines} bombs holds {row.Count} rocks of gold.");
    }

    /// <summary>Every factor of a board of <paramref name="mines"/> bombs, in hundredths, one gold found at a time.</summary>
    public static IReadOnlyList<long> RowOf(int mines) => Board.IsMineCount(mines)
        ? Rows[mines]
        : throw new ArgumentOutOfRangeException(nameof(mines), mines, "Not a bomb count the client can send.");

    /// <summary>
    /// What <paramref name="stake"/> pays with <paramref name="gold"/> rocks of gold broken on a board of
    /// <paramref name="mines"/> bombs: the factor applied and floored to the coin. Nothing is paid before the first gold.
    /// </summary>
    public static long Paid(long stake, int mines, int gold)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        if (gold == 0)
        {
            return 0;
        }

        var paid = (long)((Int128)stake * FactorOf(mines, gold) / FactorScale);
        return paid <= MoneyLimits.MaxAbsoluteAmount
            ? paid
            : throw new ArgumentOutOfRangeException(nameof(stake), stake, "A stake this large pays more than the client holds exactly.");
    }

    private static long[][] BuildChoose()
    {
        var table = new long[Board.Cells + 1][];
        for (var n = 0; n <= Board.Cells; n++)
        {
            table[n] = new long[n + 1];
            table[n][0] = 1;
            for (var k = 1; k <= n; k++)
            {
                table[n][k] = (k == n ? 0 : table[n - 1][k]) + table[n - 1][k - 1];
            }
        }

        return table;
    }

    private static long[][] BuildRows()
    {
        var rows = new long[Board.MostMines + 1][];
        for (var mines = Board.LeastMines; mines <= Board.MostMines; mines++)
        {
            var golds = Board.GoldOf(mines);
            var row = new long[golds];
            for (var gold = 1; gold <= golds; gold++)
            {
                // RTP × C(20, k) / C(20 − m, k), in hundredths, floored: whole numbers throughout.
                row[gold - 1] = (long)(
                    (Int128)RtpBasisPoints * Choose[Board.Cells][gold] * FactorScale
                    / ((Int128)BasisPointScale * Choose[golds][gold]));
            }

            rows[mines] = row;
        }

        return rows;
    }
}
