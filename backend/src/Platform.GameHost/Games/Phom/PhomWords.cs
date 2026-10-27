namespace Platform.GameHost.Games.Phom;

/// <summary>
/// The words a Phỏm player reads when a move is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone;
/// docs/HOP-DONG-PHOM.md §7). Six are the client's own sentences for its codes 400-406 (AlonePhomMessageManager.ts:201):
/// sent as <c>mgs</c> they show the same. One is Tiến Lên's approved sentence h; one is new and waits for the owner.
/// </summary>
internal static class PhomWords
{
    /// <summary>The client's sentence for code 400: an eat refused.</summary>
    public const string BadEat = "Ăn bài không hợp lệ!";

    /// <summary>The client's sentence for code 401: a declaration refused.</summary>
    public const string BadDeclaration = "Ù không hợp lệ!";

    /// <summary>The client's sentence for code 402: a lay refused.</summary>
    public const string BadLay = "Hạ phỏm không hợp lệ!";

    /// <summary>The client's sentence for code 403: a send refused.</summary>
    public const string BadSend = "Gửi bài không hợp lệ!";

    /// <summary>The client's sentence for code 405: a discard refused.</summary>
    public const string BadDiscard = "Đánh bài không hợp lệ!";

    /// <summary>The client's sentence for code 406: a discard in the laying turn before laying.</summary>
    public const string LayFirst = "Phải hạ trước khi đánh bài!";

    /// <summary>Tiến Lên's approved sentence h: any move while another seat is to act.</summary>
    public const string NotYourTurn = "Chưa tới lượt của bạn.";

    /// <summary>A draw refused for anything but the turn (a second draw). New, in the client's manner; the owner approved it (2026-10-28).</summary>
    public const string BadDraw = "Bốc bài không hợp lệ!";
}
