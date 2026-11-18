using Games.XocDia.C5;
using Platform.Core.Live;

namespace Games.XocDia.C5Jackpot;

/// <summary>The two jackpots of Xóc Đĩa Jackpot (329): the page's "JACKPOT" (GRAND, <c>grandJP</c>) and "MINOR" (<c>minorJP</c>).</summary>
public enum XocDiaC5JackpotTier
{
    Grand,
    Minor,
}

/// <summary>
/// The jackpot slot of a round of Xóc Đĩa Jackpot as the mirror keeps it (<c>jackpot_raw</c>: the upstream's <c>jackpot</c> cells, comma-joined,
/// verbatim — the core's contract of 2026-11-17): three reels, each a tier's key (<c>"grandJP"</c>, <c>"minorJP"</c>) or a picture's number
/// (<c>"6"</c>), and the bonus gate, a gate's wire name (<c>"2_red"</c>) — e.g. <c>"6,minorJP,minorJP,2_red"</c> (live capture 2026-11-16,
/// docs/HOP-DONG-XOC-DIA-C5.md §6; the page reads them so: C5XDLJP_JackpotViewController.ts:78-86, C5XDLJPHelper.ts:168).
/// </summary>
public sealed record XocDiaC5JackpotSlot(string First, string Second, string Third, Gate BonusGate)
{
    /// <summary>The reel key of the GRAND jackpot.</summary>
    public const string GrandKey = "grandJP";

    /// <summary>The reel key of the MINOR jackpot.</summary>
    public const string MinorKey = "minorJP";

    /// <summary>The tier the three reels show alike, or none: a pop needs all three on one tier's key.</summary>
    public XocDiaC5JackpotTier? Tier =>
        First == Second && Second == Third
            ? First switch
            {
                GrandKey => XocDiaC5JackpotTier.Grand,
                MinorKey => XocDiaC5JackpotTier.Minor,
                _ => null,
            }
            : null;

    /// <summary>
    /// Whether the three reels show one picture's NUMBER alike (<c>"5,5,5,1_red"</c>, <c>"2,2,2,odd"</c>) — the page's multiplier pictures X2…X9
    /// (C5XDLJPHelper.ts:168). No tier pops (<see cref="Tier"/>): none is in the pop history 117. Where the bowl wins the bonus gate the upstream
    /// raises its pop flag (the prod mirror, 17–18/11: 7 flagged, each a won bonus gate; 8 not, each a lost one) and pays the gate's bets its
    /// multiplier X — the 118's <c>jackpot.multiplier</c>, a winner paid stake × (1 + (rate − 1) × X), no <c>winJpAmount</c>: not a jackpot,
    /// not the core's to pay (the lane's report to the lead and the owner, 2026-11-18).
    /// </summary>
    public bool IsOneNumber => First == Second && Second == Third && First.All(char.IsAsciiDigit);

    /// <summary>
    /// The slot in <paramref name="jackpotRaw"/>, or none: exactly four cells split by commas, no space; each reel a tier's key or a picture's
    /// number of one or two digits; the fourth one of the seven gates' wire names. Anything else is not this page's slot, and is never guessed at.
    /// </summary>
    public static bool TryRead(string? jackpotRaw, out XocDiaC5JackpotSlot slot)
    {
        slot = null!;
        if (jackpotRaw is null || jackpotRaw.Length > 64)
        {
            return false;
        }

        var cells = jackpotRaw.Split(',');
        if (cells.Length != 4 || !IsReel(cells[0]) || !IsReel(cells[1]) || !IsReel(cells[2])
            || !XocDiaC5Gates.TryParseWireName(cells[3], out var gate))
        {
            return false;
        }

        slot = new XocDiaC5JackpotSlot(cells[0], cells[1], cells[2], gate);
        return true;
    }

    private static bool IsReel(string cell) =>
        cell is GrandKey or MinorKey || (cell.Length is 1 or 2 && cell.All(char.IsAsciiDigit));
}

/// <summary>
/// The rules of Xóc Đĩa Jackpot (gid 329, the C5 table 77785; docs/THIET-KE-XOC-DIA-C5.md §3, §7): what a winning gate returns, the stake
/// included, as the page's bet table and its guide show it — 1:1.95 · 1:2.6 · 1:3.9 · 1:15.5 (scenes/C5XDLJPScene.scene's <c>rate</c> labels;
/// sprites2/Popup/Huong Dan/text.png) — the upstream's own 118 frame paying 3_red at 3.9 the stake (#859441). The rest is the page's, shared
/// with 321 (<see cref="XocDiaC5Rules"/>).
/// <para>
/// Its jackpot (the owner's XC5 = (a), 2026-11-17: a real jackpot through the core, as 305/306; how it is shared, the owner's 2026-11-18: as
/// 305/306): <see cref="PoppedGates"/> says on which gate of OUR table a pop the upstream announced is shared, the pool being the popped
/// tier's at the result (<see cref="PoolSource"/>: the 104's <c>jackpotAmount</c>). It is the pop rule the core asks through
/// <see cref="ILiveJackpotRules"/>, declared with the core's step B2 in the same change as the money tables' checks (V435) and the guard.
/// </para>
/// </summary>
public sealed class XocDiaC5JackpotRules : XocDiaC5Rules, ILiveJackpotRules
{
    /// <summary>The client's gid of Xóc Đĩa Jackpot (r008/C5XDLJPConfig.ts:48).</summary>
    public const short Id = 329;

    /// <summary>Chẵn, Lẻ: 1:1.95.</summary>
    public const int EvenOddReturnBp = 19_500;

    /// <summary>Sấp Đôi (two red, two white): 1:2.6.</summary>
    public const int DoublePairReturnBp = 26_000;

    /// <summary>3 Đỏ, 3 Trắng: 1:3.9.</summary>
    public const int ThreeOneReturnBp = 39_000;

    /// <summary>4 Đỏ, 4 Trắng: 1:15.5.</summary>
    public const int FourReturnBp = 155_000;

    public override short GameId => Id;

    /// <summary>
    /// The gates a jackpot pops on under the Dealer's <paramref name="resultRaw"/> and the round's slot <paramref name="jackpotRaw"/>: the bonus
    /// gate, when the three reels show one tier alike AND the bowl wins that gate — "kết quả của vòng quay MiniSlot giống với kết quả trên dĩa
    /// thì nổ hũ" (the page's guide), as every one of the upstream's last five pops did (117: 3_red on "3", odd on "1", 2_red on "2"). Empty
    /// when it does not pop; null when either string is not this game's — nothing is shared on a guess. Which tier pops is the slot's own
    /// (<see cref="XocDiaC5JackpotSlot.Tier"/>), its amount the core's. The core asks it only when the upstream said the round popped.
    /// </summary>
    public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw)
    {
        if (!XocDiaC5Gates.TryReadReds(resultRaw, out var reds) || !XocDiaC5JackpotSlot.TryRead(jackpotRaw, out var slot))
        {
            return null;
        }

        var gate = XocDiaC5Gates.GateOf(slot.BonusGate);
        return slot.Tier is not null && XocDiaC5Gates.Wins(slot.BonusGate, reds) && Gates.Contains(gate) ? [gate] : [];
    }

    /// <summary>
    /// The pool is the popped tier's amount at the round's result — the 104's <c>jackpotAmount</c>, kept as jackpot_amount_at_result (the
    /// live pop of 18/11: 45,473,620 = the locked minorJP meter = the history's progressive) —, not the open meter: that is the GRAND's.
    /// </summary>
    public LiveJackpotPoolSource PoolSource => LiveJackpotPoolSource.ResultAmount;

    /// <summary>
    /// The upstream's pop flag on a slot whose three reels show one number (<see cref="XocDiaC5JackpotSlot.IsOneNumber"/>) AND whose bonus gate
    /// the bowl wins is its multiplier, no pop: the rules naming no gate there is expected. Anything else flagged is not this — a slot of one
    /// tier whose bonus gate the bowl does not win, or one number whose gate it does not win (the upstream flagged none such in the mirror):
    /// a flag there may be a pop the rules miss, or the upstream changed, and the reconciliation says so.
    /// </summary>
    public bool FlagIsNotAPop(string resultRaw, string jackpotRaw) =>
        XocDiaC5JackpotSlot.TryRead(jackpotRaw, out var slot) && slot.IsOneNumber
        && XocDiaC5Gates.TryReadReds(resultRaw, out var reds) && XocDiaC5Gates.Wins(slot.BonusGate, reds);

    protected override int WinningReturnBp(Gate gate) => gate switch
    {
        Gate.Even or Gate.Odd => EvenOddReturnBp,
        Gate.DoublePair => DoublePairReturnBp,
        Gate.ThreeRed or Gate.ThreeWhite => ThreeOneReturnBp,
        Gate.FourRed or Gate.FourWhite => FourReturnBp,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa."),
    };
}
