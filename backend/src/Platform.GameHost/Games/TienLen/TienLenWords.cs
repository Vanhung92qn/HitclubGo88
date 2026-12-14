namespace Platform.GameHost.Games.TienLen;

/// <summary>
/// The words a Tiến Lên player reads when a move is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone), as the owner
/// approved them (docs/THIET-KE-P6.md §12; docs/HOP-DONG-TIEN-LEN.md §12, rows h, i, j).
/// </summary>
internal static class TienLenWords
{
    /// <summary>h — a play or a pass while another seat is to act.</summary>
    public const string NotYourTurn = "Chưa tới lượt của bạn.";

    /// <summary>
    /// i — cards that are no play: against the rules, not beating the table, not held, or a body that is not a play at
    /// all. The client's own sentence for it (TienLenFullScreenGameView.ts:461-463).
    /// </summary>
    public const string BadPlay = "Bài đánh không hợp lệ!";

    /// <summary>j — a pass by the seat that leads: the table is empty and it must play.</summary>
    public const string MustLead = "Bạn đang được đánh trước, hãy ra bài.";

    /// <summary>
    /// Four pair-straights led on a free trick under rules that forbid it (Miền Nam, 3001): the sentence of its rule sheet,
    /// "Lưu ý: 4 Đôi Thông không vô vòng tự do." (Help/luatCHoiTlmn.png of the Hitclub and Go88 clients; docs/cong/SO-LUAT-NHOM-A.md
    /// §11.1), which the client shows as sent (docs/cong/go88/HOP-DONG-BAN-CHOI.md §9.2, cmd 1).
    /// </summary>
    public const string FourPairStraightMayNotLead = "4 Đôi Thông không vô vòng tự do.";
}
