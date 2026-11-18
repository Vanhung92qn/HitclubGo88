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
    /// multiplier X — the 118's <c>jackpot.multiplier</c>, a winner paid stake × (1 + (rate − 1) × X), no <c>winJpAmount</c> (44 of 44 winners
    /// of the bonus gate in three such rounds, 18/11): not a jackpot. Our table pays it too, as a gate's return (the owner's (A), 18/11:
    /// <see cref="LightningOf"/>, <see cref="XocDiaC5JackpotRules.Returns"/>).
    /// </summary>
    public bool IsOneNumber => First == Second && Second == Third && First.All(char.IsAsciiDigit);

    /// <summary>The least multiplier a slot of one number names: the page's first multiplier picture, X2 (scenes/C5XDLJPScene.scene).</summary>
    public const int LeastMultiplier = 2;

    /// <summary>The largest: the page's last multiplier picture, X9.</summary>
    public const int MostMultiplier = 9;

    /// <summary>
    /// The multiplier X the three reels name alike — one digit <c>'2'</c>..<c>'9'</c>, one of the page's pictures X2…X9 —, or none: a slot
    /// that is not <see cref="IsOneNumber"/>, or one number the page has no picture of (<c>"1"</c>, <c>"10"</c>, <c>"02"</c>).
    /// </summary>
    public int? Multiplier =>
        IsOneNumber && First is [>= '2' and <= '9'] ? First[0] - '0' : null;

    /// <summary>
    /// The lightning of a round of Xóc Đĩa Jackpot as its slot names it (<see cref="LiveLightning"/>, live-core-15 — the owner's choice (A)
    /// of 2026-11-18: 329 pays the bonus gate's multiplier as the upstream does): <c>"&lt;bonus gate&gt;=&lt;X&gt;"</c> — <c>"1_red=3"</c>
    /// for <c>"3,3,3,1_red"</c> — when the three reels name a multiplier (<see cref="Multiplier"/>); <c>""</c> when they name none (a tier,
    /// a mix); null when <paramref name="jackpotRaw"/> is not this page's slot, or its three reels show one number the page has no picture
    /// of: the core then records no result — the round voids and refunds — rather than pay on a guess. The feed composes the round's result
    /// with it (<c>"1|1_red=3"</c>, <c>"4|"</c>), and the rules pay what that says (<see cref="XocDiaC5JackpotRules.Returns"/>). Pure.
    /// </summary>
    public static string? LightningOf(string? jackpotRaw)
    {
        if (!TryRead(jackpotRaw, out var slot))
        {
            return null;
        }

        if (!slot.IsOneNumber)
        {
            return "";
        }

        return slot.Multiplier is { } times
            ? LiveLightning.Canonical([new KeyValuePair<string, long>(XocDiaC5Gates.WireName(slot.BonusGate), times)])
            : null;
    }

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
/// <para>
/// Its slot's multiplier (the owner's (A), 2026-11-18): a slot whose three reels name a multiplier X (<see cref="XocDiaC5JackpotSlot.Multiplier"/>)
/// pays its bonus gate, when the bowl wins it, stake × (1 + (rate − 1) × X) — the upstream's own 118 frames, 44 of 44 winners —, the house
/// paying the extra. The core keeps X in the round's result (<see cref="LiveLightning"/>, live-core-15: <c>"1|1_red=3"</c>), which every
/// round of this game's carries from then on, so the settlement and the reconciliation price the one string (<see cref="Returns"/>); the
/// plain results of the rounds before it read as they were paid, with no multiplier (<see cref="TryReadResult"/>).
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
    /// The Dealer's red faces and the multiplier the result carries, read from the result of a round of this game in either of its forms:
    /// <list type="bullet">
    /// <item>the lightning one every round keeps from live-core-15 on (<see cref="LiveLightning"/>): <c>"&lt;reds&gt;|&lt;lightning&gt;"</c>,
    /// the lightning empty (<c>"4|"</c>: none) or exactly one entry, a gate's wire name and a multiplier
    /// <see cref="XocDiaC5JackpotSlot.LeastMultiplier"/>..<see cref="XocDiaC5JackpotSlot.MostMultiplier"/> (<c>"1|1_red=3"</c>) — what
    /// <see cref="XocDiaC5JackpotSlot.LightningOf"/> writes;</item>
    /// <item>the plain one of the rounds settled before it (<c>"4"</c>): no multiplier — they were paid so, and the reconciliation settles
    /// them again for two days. That no NEW round is kept plain, where a multiplier may hide, is the core's: its store refuses a plain
    /// result for a game whose feed composes one (live-core-15, <c>C5GameOptions.CarriesLightning</c>).</item>
    /// </list>
    /// False on anything else.
    /// </summary>
    public static bool TryReadResult(string? resultRaw, out int reds, out (Gate Gate, int Times)? multiplier)
    {
        multiplier = null;
        if (XocDiaC5Gates.TryReadReds(resultRaw, out reds))
        {
            return true;
        }

        if (!LiveLightning.TryRead(resultRaw, out var result, out var lightning) || !XocDiaC5Gates.TryReadReds(result, out var read))
        {
            return false;
        }

        switch (lightning)
        {
            case []:
                break;

            case [var entry] when XocDiaC5Gates.TryParseWireName(entry.Key, out var gate)
                && entry.Value is >= XocDiaC5JackpotSlot.LeastMultiplier and <= XocDiaC5JackpotSlot.MostMultiplier:
                multiplier = (gate, entry.Value);
                break;

            default:
                return false;
        }

        reds = read;
        return true;
    }

    /// <summary>
    /// What each gate returns on a result of this game (<see cref="TryReadResult"/>; null when it cannot be read): the bet table's returns
    /// (<see cref="WinningReturnBp"/>), and a multiplied gate the bowl wins <see cref="MultipliedReturnBp"/> instead. A multiplied gate the
    /// bowl does not win returns nothing, as any losing gate; the other gates are never multiplied.
    /// </summary>
    public override IReadOnlyDictionary<short, int>? Returns(string resultRaw)
    {
        if (!TryReadResult(resultRaw, out var reds, out var multiplier))
        {
            return null;
        }

        var returns = ReturnsOn(reds);
        if (multiplier is { } multiplied && XocDiaC5Gates.Wins(multiplied.Gate, reds))
        {
            returns[XocDiaC5Gates.GateOf(multiplied.Gate)] = MultipliedReturnBp(WinningReturnBp(multiplied.Gate), multiplied.Times);
        }

        return returns;
    }

    /// <summary>
    /// What a winning gate of return <paramref name="returnBp"/> returns under a multiplier of <paramref name="times"/>, the stake included,
    /// in basis points: the stake, and the gate's profit <paramref name="times"/> over — 1 + (rate − 1) × X (3_red at X3: 1 + 2.9 × 3 = 9.7;
    /// the upstream's 118, round 862091).
    /// </summary>
    public static int MultipliedReturnBp(int returnBp, int times) =>
        checked(LiveSettlement.BasisPoints + ((returnBp - LiveSettlement.BasisPoints) * times));

    /// <summary>
    /// The gates a jackpot pops on under the Dealer's <paramref name="resultRaw"/> and the round's slot <paramref name="jackpotRaw"/>: the bonus
    /// gate, when the three reels show one tier alike AND the bowl wins that gate — "kết quả của vòng quay MiniSlot giống với kết quả trên dĩa
    /// thì nổ hũ" (the page's guide), as every one of the upstream's last five pops did (117: 3_red on "3", odd on "1", 2_red on "2"). Empty
    /// when it does not pop; null when either string is not this game's (the result read in either form,
    /// <see cref="XocDiaC5Gates.TryReadRedsInEitherForm"/>) — nothing is shared on a guess. Which tier pops is the slot's own
    /// (<see cref="XocDiaC5JackpotSlot.Tier"/>), its amount the core's. The core asks it only when the upstream said the round popped.
    /// </summary>
    public IReadOnlyList<short>? PoppedGates(string resultRaw, string jackpotRaw)
    {
        if (!XocDiaC5Gates.TryReadRedsInEitherForm(resultRaw, out var reds) || !XocDiaC5JackpotSlot.TryRead(jackpotRaw, out var slot))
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
        && XocDiaC5Gates.TryReadRedsInEitherForm(resultRaw, out var reds) && XocDiaC5Gates.Wins(slot.BonusGate, reds);

    protected override int WinningReturnBp(Gate gate) => gate switch
    {
        Gate.Even or Gate.Odd => EvenOddReturnBp,
        Gate.DoublePair => DoublePairReturnBp,
        Gate.ThreeRed or Gate.ThreeWhite => ThreeOneReturnBp,
        Gate.FourRed or Gate.FourWhite => FourReturnBp,
        _ => throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate of Xóc Đĩa."),
    };
}
