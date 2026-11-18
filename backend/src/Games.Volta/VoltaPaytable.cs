using System.Globalization;
using Platform.Core.Live;

namespace Games.Volta;

/// <summary>
/// What a Volta bet returns: a fixed rate, the stake included, on the winning gate, nothing on the other — the owner's Q-V1 of 2026-11-18
/// (docs/THIET-KE-VOLTA.md §B.4): one fixed rate on every match, the provider's own when the capture shows it uses one. The capture
/// (game-live, 2026-11-18 03:11–03:31 UTC) did: 1.98 for Volta 313, 1.96 for Volta S 325 — each version names its rate. The display string
/// is made from the same basis points, so what a page shows and what is paid never part.
/// </summary>
public static class VoltaPaytable
{
    /// <summary>A bet on <paramref name="gate"/> when <paramref name="winner"/> scored: all of <paramref name="winBp"/>, or nothing.</summary>
    public static int ReturnBp(VoltaGate gate, VoltaGate winner, int winBp) => gate == winner ? winBp : 0;

    /// <summary>
    /// What a winning <paramref name="stake"/> returns at <paramref name="winBp"/>, as the money layer pays it (⌊stake × bp / 10 000⌋, no rake):
    /// the 313 bet answer's <c>winnings</c> and the 325 one's <c>winning</c>.
    /// </summary>
    public static long WinningOf(long stake, int winBp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        ArgumentOutOfRangeException.ThrowIfNegative(winBp);
        return checked(stake * winBp) / LiveSettlement.BasisPoints;
    }

    /// <summary>
    /// <paramref name="bp"/> basis points as the decimal the pages read and the 313 page multiplies a stake by (<c>displayOdds</c>,
    /// r006/VoltaBetting.ts:103-108), written in whole numbers: 19 800 ⇒ <c>"1.98"</c>, 20 000 ⇒ <c>"2"</c>.
    /// </summary>
    public static string Display(int bp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bp);
        var whole = (bp / LiveSettlement.BasisPoints).ToString(CultureInfo.InvariantCulture);
        var fraction = (bp % LiveSettlement.BasisPoints).ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');
        return fraction.Length == 0 ? whole : whole + "." + fraction;
    }
}
