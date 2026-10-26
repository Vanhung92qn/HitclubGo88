namespace Platform.GameHost.Games.SamLoc;

/// <summary>
/// The words a Sâm player reads when a move is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone; the Sâm screen shows
/// it as a toast, SamFullScreenGameView.ts:835-837), as the owner approved them on 2026-10-26 (docs/HOP-DONG-SAM-LOC.md §9).
/// </summary>
internal static class SamLocWords
{
    /// <summary>a — a play or a pass while another seat is to act (as Tiến Lên).</summary>
    public const string NotYourTurn = "Chưa tới lượt của bạn.";

    /// <summary>
    /// b — cards that are no play: against the rules, not beating the table, not held, two fours of a kind to lead, or a
    /// body that is not a move at all. The client's own sentence for it (SamFullScreenGameView.ts:467-469).
    /// </summary>
    public const string BadPlay = "Bài đánh không hợp lệ!";

    /// <summary>c — a pass by the seat that leads: the table is empty and it must play (as Tiến Lên).</summary>
    public const string MustLead = "Bạn đang được đánh trước, hãy ra bài.";

    /// <summary>d — a play or a pass while the seats are still asked "Báo Sâm?".</summary>
    public const string StillDeclaring = "Đang chờ báo Sâm, chưa đánh được.";

    /// <summary>e — an answer to "Báo Sâm?" once the asking is over.</summary>
    public const string DeclaringOver = "Đã hết thời gian báo Sâm.";

    /// <summary>f — a declaration when another seat has declared.</summary>
    public const string SamTaken = "Đã có người báo Sâm.";

    /// <summary>g — a second answer of the same seat.</summary>
    public const string AlreadyAnswered = "Bạn đã chọn rồi.";
}
