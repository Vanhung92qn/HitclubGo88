namespace Platform.GameHost.Games.Lieng;

/// <summary>
/// The words a Liêng player reads when a command of the round is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone;
/// docs/HOP-DONG-LIENG.md §11). The client's buttons only offer what the rules take (§7.4): these reach a page that sent
/// a command late — after the machine moved for it — or that is not the client.
/// </summary>
internal static class LiengWords
{
    /// <summary>A bet while another seat is to act.</summary>
    public const string NotYourTurn = "Chưa tới lượt của bạn.";

    /// <summary>A bet during the squeeze: the betting has not opened.</summary>
    public const string Squeezing = "Đang nặn bài, chưa tới lúc cược.";

    /// <summary>A check below the table's bet.</summary>
    public const string MustCallOrFold = "Bạn phải Theo hoặc Úp.";

    /// <summary>A raise outside what the seat may raise, or none where it may raise nothing.</summary>
    public const string BadRaise = "Mức tố không hợp lệ.";

    /// <summary>Cards shown that are not the seat's, or shown before.</summary>
    public const string BadShow = "Không lật được lá bài này.";

    /// <summary>A third card shown.</summary>
    public const string TooManyShown = "Bạn chỉ được lật tối đa 2 lá.";

    /// <summary>A command of a seat that folded.</summary>
    public const string Folded = "Bạn đã úp bài.";

    /// <summary>A command the round does not know, or a body that is no command of it.</summary>
    public const string BadCommand = "Lệnh không hợp lệ.";
}
