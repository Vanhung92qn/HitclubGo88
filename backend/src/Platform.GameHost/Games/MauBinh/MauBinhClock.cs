using Games.MauBinh;
using Platform.Protocol.MauBinh;

namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// How long Mậu Binh asks the frame to wait (docs/THIET-KE-MAU-BINH.md §2 L8; docs/HOP-DONG-MAU-BINH.md §5). Every number
/// is the client's own time and a margin after it: the server acts AFTER what the client shows has run out.
/// </summary>
internal static class MauBinhClock
{
    /// <summary>The countdown before a deal (607 <c>T</c>): 7 s, as Go88's wire measured it (HOP-DONG-MAU-BINH §4).</summary>
    public static readonly TimeSpan Countdown = TimeSpan.FromSeconds(7);

    /// <summary>The arranging clock the client draws: a literal 60 s, taken from no frame (AloneBinhFullScreenGameView.ts:690).</summary>
    public static readonly TimeSpan ArrangeBar = TimeSpan.FromMilliseconds(MauBinhWire.ArrangeMilliseconds);

    /// <summary>
    /// What the server waits after the bar before it lays out a seat that did not say "Xếp Xong". The client says it by
    /// itself when its bar is under 1 s (BV:803-817): the margin is for that 603 to arrive.
    /// </summary>
    public static readonly TimeSpan ArrangeMargin = TimeSpan.FromMilliseconds(3_000);

    /// <summary>The round's one clock, for the whole table: every seat arranges at once.</summary>
    public static readonly TimeSpan Arrange = ArrangeBar + ArrangeMargin;

    /// <summary>
    /// The shortest result the client shows — "So Binh" alone (BV:1057-1085): the frame never waits less than this after a
    /// round. The client reads no <c>tfeg</c>; each round says its own (<see cref="ResultPhase"/>).
    /// </summary>
    public static readonly TimeSpan ResultDisplay = TimeSpan.FromMilliseconds(7_000);

    /// <summary>What the table waits after the client's result before it may deal again.</summary>
    public static readonly TimeSpan ResultMargin = TimeSpan.FromMilliseconds(1_500);

    /// <summary>
    /// How long the client plays this result, then the margin (BV:948-1085; measured by probe B2: 29.818 s for the
    /// formula's 29.8, 7.003 s for 7): with k the seats compared, each row takes 0.8 × (k − 1) + 2 s and 3 s more; "Sập
    /// Hầm", "Sập Làng" and "So Binh" 3 s each when they play; "Kết Quả" 3 s and the table 1 s.
    /// </summary>
    public static TimeSpan ResultPhase(Settlement settlement)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        var compared = settlement.Seats.Count(seat => seat.Standing == SeatStanding.Compared);
        var row = (800L * Math.Max(compared - 1, 0)) + 2_000;
        var milliseconds = (settlement.AnyCompared ? 3 * (row + 3_000) : 0)
            + (settlement.AnyScoop ? 3_000 : 0)
            + (settlement.AnyScoopAll ? 3_000 : 0)
            + (settlement.AnyShowdown ? 3_000 : 0)
            + 4_000;
        return TimeSpan.FromMilliseconds(milliseconds) + ResultMargin;
    }

    /// <summary>What is left of the client's bar when so much is left of the round's clock: the bar ends a margin before it.</summary>
    public static TimeSpan BarLeft(TimeSpan clockLeft) =>
        clockLeft <= ArrangeMargin ? TimeSpan.Zero : clockLeft - ArrangeMargin > ArrangeBar ? ArrangeBar : clockLeft - ArrangeMargin;
}
