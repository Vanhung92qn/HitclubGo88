namespace Platform.GameHost.Games.XiTo;

/// <summary>
/// The words a Xì Tố player reads when a command of the round is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone;
/// docs/HOP-DONG-XI-TO.md §8, approved by the owner 2026-10-28). The client's buttons only offer what the rules take
/// (§4.4): these reach a page that sent a command late — after the machine moved for it — or that is not the client.
/// </summary>
internal static class XiToWords
{
    /// <summary>A bet while another seat is to act.</summary>
    public const string NotYourTurn = "Chưa tới lượt của bạn.";

    /// <summary>A bet while the seats choose the card they turn up.</summary>
    public const string Revealing = "Đang chọn bài tẩy, chưa tới lúc cược.";

    /// <summary>A check below the street's bet.</summary>
    public const string MustCallOrFold = "Bạn phải Theo hoặc Úp.";

    /// <summary>A raise outside what the seat may raise, or none where it may raise nothing.</summary>
    public const string BadRaise = "Mức tố không hợp lệ.";

    /// <summary>A card to turn up that is not one of the seat's two first, or chosen twice, or once the cards are turned.</summary>
    public const string BadReveal = "Không chọn được lá bài này.";

    /// <summary>A command of a seat that folded.</summary>
    public const string Folded = "Bạn đã úp bài.";

    /// <summary>A command the round does not know, or a body that is no command of it.</summary>
    public const string BadCommand = "Lệnh không hợp lệ.";
}
