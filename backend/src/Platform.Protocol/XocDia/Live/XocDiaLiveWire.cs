namespace Platform.Protocol.XocDia.Live;

/// <summary>
/// Where Xóc Đĩa Live travels and its command numbers, as the client spells them (docs/HOP-DONG-XOC-DIA-LIVE.md). Its socket says zone
/// "Livestream" (Platform.Protocol.Live.LiveWire), plugin <see cref="Plugin"/>, JSON text (XocDiaLiveStreamNetworkHandler.ts:42-47, 90-92).
/// Client sources under Client/assets/xocdia_livestream/_restored_scripts/.
/// </summary>
public static class XocDiaLiveWire
{
    /// <summary>GameID.XOCDIA_LIVESTREAM (Client/assets/base/_restored_scripts/r000/Define.ts:367).</summary>
    public const long GameId = 306;

    /// <summary>The one plugin of every request (XocDiaLiveStreamNetworkHandler.ts:45, 52, 112, 120, 130, 142, 153).</summary>
    public const string Plugin = "ShakeDiskLivestreamPlugin";

    // XocDiaLive_Message (GameXDLiveStruct.ts:14-33). The client sends 1950-1954, 1958-1961, 1963; the server sends the rest.
    public const long Subscribe = 1950;
    public const long Unsubscribe = 1951;
    public const long Bet = 1952;
    public const long BetMulti = 1953;
    public const long BetHistory = 1954;
    public const long StartGame = 1955;
    public const long Finish = 1956;
    public const long UpdateBetInfo = 1957;
    public const long Chat = 1958;
    public const long ChatHistory = 1959;
    public const long FetchTop = 1960;
    public const long SendTip = 1961;
    public const long JackpotHistory = 1963;
    public const long UpdateSessionInfo = 1964;

    /// <summary>UPDATE_AMOUNT_USER_INGAME: on this client the MAINTENANCE flag, not a count (XocDiaLiveStreamController.ts:943-946).</summary>
    public const long Maintenance = 1967;

    /// <summary>The chips the client shows (XocDiaLiveStreamController.ts:251): it takes <c>coins</c> only when as long (:1148-1150).</summary>
    public static IReadOnlyList<long> Coins { get; } =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 500_000_000];

    /// <summary>
    /// The tips a page may send (1961 <c>m</c>): its tip popup's gifts (prefab_xocdialive.prefab, XDLiveStream_TipItemView <c>tipAmount</c>) —
    /// the lobby's "Tip Dealer 10k" button is one of them (XocDiaLiveStreamController.ts:1075-1080).
    /// </summary>
    public static IReadOnlyList<long> Tips { get; } = [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 10_000_000];

    /// <summary>The longest chat line: the page's input box (prefab_xocdialive.prefab, <c>input_chat</c> maxLength 150).</summary>
    public const int MostChatLength = 150;

    /// <summary>The balance a player needs to chat: the page refuses below it (XDLiveStreamChatController.ts:166).</summary>
    public const long LeastChatBalance = 20_000;

    /// <summary>The rows of the tip ranking (r004/XocDiaLiveStreamTipRankView.ts).</summary>
    public const int TopRows = 10;

    /// <summary>The ranking kinds the client asks for (XocDiaLiveStreamNetworkHandler.ts:111, 119).</summary>
    public const string TopBets = "BET";

    public const string TopTips = "TIP";

    /// <summary>A chat line's kinds (XDLiveStreamChatController.ts:104, 127).</summary>
    public const string ChatLine = "CHAT";

    public const string TipLine = "TIP";

    /// <summary>A history row's state the client marks "(Đã Huỷ)" (XocDiaLiveStreamBetHistoryItemView.ts:56); any other is shown plain.</summary>
    public const int VoidedState = 2;

    /// <summary>A settled history row's state (the client draws nothing of it).</summary>
    public const int SettledState = 1;

    /// <summary>The words the game says (the client's own where it has them, docs/THIET-KE-XOC-DIA-LIVE.md §8, Q10 of 2026-11-13).</summary>
    public static class Words
    {
        /// <summary>XocDiaLiveStreamController.ts:898.</summary>
        public const string BettingStopped = "Ngưng đặt cược!";

        /// <summary>XocDiaLiveStreamController.ts:898.</summary>
        public const string NotEnoughToBet = "Không đủ tiền để cược!";

        /// <summary>XocDiaLiveStreamController.ts:931, 935.</summary>
        public const string NotEnoughBalance = "Số dư của bạn không đủ!";

        /// <summary>The one message the client keeps silent (XocDiaLiveStreamController.ts:1044).</summary>
        public const string InvalidBet = "Cược không hợp lệ";

        public const string OverLimit = "Vượt mức cược tối đa!";

        public const string BothEvenAndOdd = "Không được cược cả Chẵn và Lẻ!";

        public const string SessionEnded = "Phiên đăng nhập đã kết thúc!";

        public const string Busy = "Hệ thống bận, vui lòng thử lại!";

        /// <summary>The game's switch closed (a tip refused GameClosed).</summary>
        public const string GameClosed = "Trò chơi đang bảo trì!";

        /// <summary>The page's own words for a balance below the chat's least (XDLiveStreamChatController.ts:166).</summary>
        public const string ChatTooPoor = "Số dư của bạn phải trên 20.000 để có thể chat";

        /// <summary>Sun Rồng's words for a chat over its budget.</summary>
        public const string ChatTooFast = "Bạn không thể spam chat";

        public const string ChatTooLong = "Tin nhắn quá dài!";

        /// <summary>The game has no chat room on this host.</summary>
        public const string ChatClosed = "Chat đang tạm khoá!";

        /// <summary>A round of ours refunded (UPDATE_SESSION_INFO's <c>msg</c>).</summary>
        public static string RoundRefunded(long sessionId) =>
            "Phiên #" + sessionId.ToString(System.Globalization.CultureInfo.InvariantCulture) + " đã huỷ, hoàn tiền cược";
    }
}
