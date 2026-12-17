using Platform.Protocol.CaoRua;

namespace Platform.GameHost.Games.CaoRua;

/// <summary>
/// How long Cào Rùa asks the frame to wait (docs/cong/go88/HOP-DONG-CAO-RUA.md §13). Every number is the client's own time, or the
/// contract's where the client keeps none, and a margin after the client's result. BCC = subgames/bacay/scripts/T002/BaCayController.ts
/// of Go88 (Hitclub's T001, same lines).
/// </summary>
internal static class CaoRuaClock
{
    /// <summary>The countdown before a deal (1503 <c>T</c>): the page's bar divides by a literal 7 (GameController.ts:909-920; contract §5).</summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromMilliseconds(CaoRuaWire.CountdownMilliseconds);

    /// <summary>
    /// The reveal: the round's one clock, the whole table's, from the deal — the <c>T</c> its 1500 tells (contract §6, Q6). The page draws
    /// no clock of it; "Lật tất cả" shakes 1.5 s before its end (BCC:190-199).
    /// </summary>
    public static readonly TimeSpan Reveal = TimeSpan.FromMilliseconds(CaoRuaWire.RevealMilliseconds);

    /// <summary>
    /// The page's deal: the cards fly from 1.1 s and are all dealt at 2.46 s (<c>finishPhatBai</c>, BCC:491-492, :686; contract §6). No
    /// bot turns a card before it.
    /// </summary>
    public static readonly TimeSpan DealAnimation = TimeSpan.FromMilliseconds(2_460);

    /// <summary>
    /// Every seat dealt in has turned its three cards over: the round ends this much later, for the last card to turn and the effect of
    /// J♥ Q♥ K♥ to show (contract §7.4, Q6).
    /// </summary>
    public static readonly TimeSpan AllRevealed = TimeSpan.FromSeconds(1);

    /// <summary><c>tfeg</c>, told in every snapshot: the page of Cào Rùa never reads it (contract §13); a result shows no shorter.</summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(5_000);

    /// <summary>The page's result without a tie: the scores at once, the money 4 s later, back to waiting 1 s after that (BCC:796-806).</summary>
    public static readonly TimeSpan ResultShow = TimeSpan.FromSeconds(5);

    /// <summary>Each round of extra draws: the page turns the cards drawn and shows their points, 5 s more (BCC:796-806, :1109-1140).</summary>
    public static readonly TimeSpan PerExtraRound = TimeSpan.FromSeconds(5);

    /// <summary>What the table waits after the page's result before it may deal again: Catte's margin.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>The result phase of a round with <paramref name="extraRounds"/> rounds of extra draws: 6.5 + 5N s (contract §13).</summary>
    public static TimeSpan ResultPhase(int extraRounds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(extraRounds);
        return ResultShow + (PerExtraRound * extraRounds) + ResultMargin;
    }

    /// <summary><c>rmT</c> of a seat's resume: what is left of the round's clock, within the reveal (stored by the page, never read).</summary>
    public static long RevealLeft(TimeSpan clockLeft) => Math.Clamp((long)clockLeft.TotalMilliseconds, 0, CaoRuaWire.RevealMilliseconds);
}
