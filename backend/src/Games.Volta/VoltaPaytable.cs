using System.Globalization;
using Platform.Core.Live;

namespace Games.Volta;

/// <summary>
/// What a Volta bet returns — the owner's fixed rate of 2026-11-18 (Q-V1, docs/THIET-KE-VOLTA.md §B.4): <b>1.98 to 1, the stake included</b>,
/// on every match, on both gates, in both versions. The provider's own line showed 1.98 on both sides in every sample taken
/// (<c>"1.98*406203h 1.98*406203a"</c>, game-live 2026-11-18); the 313 page shows 1.98 when it is told nothing (<c>oddsDefault</c>, scene
/// #592). The display string is made from the basis points, so what the page shows and what is paid never part.
/// </summary>
public static class VoltaPaytable
{
    /// <summary>A winning bet: 1.98 times the stake back, the stake included.</summary>
    public const int WinBp = 19_800;

    /// <summary>A bet on <paramref name="gate"/> when <paramref name="winner"/> scored: all of <see cref="WinBp"/>, or nothing.</summary>
    public static int ReturnBp(VoltaGate gate, VoltaGate winner) => gate == winner ? WinBp : 0;

    /// <summary>
    /// What a winning <paramref name="stake"/> returns, as the money layer pays it (⌊stake × bp / 10 000⌋, no rake): the 313 bet answer's
    /// <c>winnings</c> and the 325 one's <c>winning</c>.
    /// </summary>
    public static long WinningOf(long stake)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(stake);
        return checked(stake * WinBp) / LiveSettlement.BasisPoints;
    }

    /// <summary>
    /// The rate as the pages show it and the 313 page sends it back (<c>displayOdds</c>, a decimal string the stake is multiplied by —
    /// r006/VoltaBetting.ts:103-108): <c>"1.98"</c>, written from <see cref="WinBp"/> in whole numbers.
    /// </summary>
    public static string DisplayOdds { get; } = Display(WinBp);

    /// <summary><paramref name="bp"/> basis points as the decimal the pages read: 19 800 ⇒ <c>"1.98"</c>, 20 000 ⇒ <c>"2"</c>.</summary>
    public static string Display(int bp)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bp);
        var whole = (bp / LiveSettlement.BasisPoints).ToString(CultureInfo.InvariantCulture);
        var fraction = (bp % LiveSettlement.BasisPoints).ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');
        return fraction.Length == 0 ? whole : whole + "." + fraction;
    }
}
