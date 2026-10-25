namespace Games.XocDia;

/// <summary>
/// What a winning gate returns, as basis points of the stake — the total return, stake included ("1 ăn N", where N may be
/// fractional, so it is kept in ten-thousandths). A losing gate returns 0. The client holds no rate of its own
/// (XocDiaTuLinhBetEntry.ts <c>setRate</c> is never called; xocdia reads the server's <c>ert</c>), so the server owns the table.
///
/// <para>The rates are set for an exact <b>1% house edge</b> on four fair coins (the owner's choice, 2026-10-15). A gate that
/// wins with probability <c>p</c> has a fair total return of <c>1/p</c>; a 1% edge makes it <c>0.99/p</c>:</para>
/// <list type="bullet">
/// <item>Chẵn / Lẻ (<c>p = 8/16</c>): 0.99 / 0.5 = 1.98 → 19,800 bps.</item>
/// <item>3 Đỏ / 3 Trắng (<c>p = 4/16</c>): 0.99 / 0.25 = 3.96 → 39,600 bps.</item>
/// <item>Sấp Đôi (<c>p = 6/16</c>): 0.99 / 0.375 = 2.64 → 26,400 bps.</item>
/// <item>4 Đỏ / 4 Trắng (<c>p = 1/16</c>): 0.99 / 0.0625 = 15.84 → 158,400 bps.</item>
/// </list>
/// <para>Over the sixteen equally-likely coin outcomes every gate returns the same total — 158,400 bps — so each gate's RTP
/// is exactly 0.99 and its house edge exactly 1% (see <c>PaytableTests</c>). The old Xóc Đĩa paid 1:4 and 1:16 on the
/// position gates, which lose the house money on fair coins — it survived only by rigging the result; the new system draws
/// fairly (CLAUDE.md rule 15), so the rates carry the edge instead.</para>
/// </summary>
public static class Paytable
{
    /// <summary>Basis points are ten-thousandths: <c>returned = floor(stake × bps / 10000)</c>.</summary>
    public const int BasisPointScale = 10_000;

    /// <summary>The most any gate returns: a four-of-a-kind gate, 158,400 bps (1 ăn 15.84).</summary>
    public const int HighestReturnBasisPoints = 158_400;

    /// <summary>
    /// The total return, in basis points, a bet on <paramref name="gate"/> gets on <paramref name="whiteCount"/> white
    /// coins; 0 when the gate loses.
    /// </summary>
    public static int ReturnBasisPoints(Gate gate, int whiteCount) =>
        Gates.Wins(gate, whiteCount) ? WinningReturnBasisPoints(gate) : 0;

    /// <summary>
    /// The total return, in basis points, a winning bet on <paramref name="gate"/> gets — what the client shows as its rate
    /// ("1 ăn N", N = bps / 10000).
    /// </summary>
    public static int WinningReturnBasisPoints(Gate gate) => gate switch
    {
        Gate.Even or Gate.Odd => 19_800,
        Gate.ThreeRed or Gate.ThreeWhite => 39_600,
        Gate.DoublePair => 26_400,
        Gate.FourRed or Gate.FourWhite => 158_400,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Unknown gate."),
    };
}
