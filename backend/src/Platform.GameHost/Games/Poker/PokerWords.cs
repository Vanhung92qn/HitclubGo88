namespace Platform.GameHost.Games.Poker;

/// <summary>
/// The words a Poker player reads when a command of the round is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone;
/// docs/HOP-DONG-POKER.md §11, the owner's choice of 2026-10-28). The client's buttons only offer what the rules take
/// (§7.4): these reach a page that sent a command late — after the machine moved for it — or that is not the client.
/// </summary>
internal static class PokerWords
{
    /// <summary>A bet while another seat is to act.</summary>
    public const string NotYourTurn = "Chưa tới lượt của bạn.";

    /// <summary>A bet before the deal is told, or while the board runs out: nobody bets now.</summary>
    public const string NotBetting = "Chưa tới lúc cược.";

    /// <summary>A check below the street's bet.</summary>
    public const string MustCallOrFold = "Bạn phải Theo hoặc Úp.";

    /// <summary>A raise outside what the seat may raise, none where it may raise nothing, or a <c>b</c> that is no whole number above 0.</summary>
    public const string BadRaise = "Mức tố không hợp lệ.";

    /// <summary>A command of a seat that folded.</summary>
    public const string Folded = "Bạn đã úp bài.";

    /// <summary>A command the round does not know, or a body that is no command of it.</summary>
    public const string BadCommand = "Lệnh không hợp lệ.";
}
