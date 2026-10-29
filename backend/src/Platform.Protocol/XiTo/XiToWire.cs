namespace Platform.Protocol.XiTo;

/// <summary>
/// Xì Tố's own numbers, as the client spells them (docs/HOP-DONG-XI-TO.md; AloneXitoMessageCode.ts:16-26). Everything else
/// at its table is the shared table vocabulary (<see cref="Tables.TableWire"/>). They travel as room frames
/// <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game id: 800-811 mean this only at a table whose game is Xì Tố, and
/// 699 is Liêng's and Poker's too (CLAUDE.md §8).
/// </summary>
public static class XiToWire
{
    /// <summary>The client's <c>gid</c> (AloneConfig.ts:26).</summary>
    public const int GameId = 7;

    // Server to client.
    public const long Deal = 801;
    public const long CardsRevealed = 802;
    public const long Turn = 803;
    public const long Finish = 804;

    /// <summary><c>START_BETTING</c>: the countdown to a deal, <c>{T}</c> in ms (AloneXitoMessageManager.ts:185).</summary>
    public const long BettingCountdown = 800;

    /// <summary>Both ways: 699 {m} buys chips, {uid, m} tells a seat's chips — the frame's (AloneXitoMessageManager.ts:185).</summary>
    public const long BuyIn = 699;

    // Client to server: 805 {cs: a code} chooses the card to turn up (AloneXitoFullScreenGameView.ts:696-698); 808 {b}
    // raises b above a call; 809, 810, 811 carry nothing (AloneXitoMessageManager.ts:19-35).
    public const long Reveal = 805;
    public const long Raise = 808;
    public const long Call = 809;
    public const long Fold = 810;
    public const long Check = 811;

    /// <summary>The owner's BẮT ĐẦU (AlonePokerFullScreenGameView.ts:1951).</summary>
    public const long Start = 698;

    /// <summary>A seat's cards in a round: five (the client keeps five slots a seat, AloneXitoFullScreenGameView.ts:283, 358).</summary>
    public const int HandSize = 5;

    /// <summary>The cards a seat gets at the deal: two (AloneXitoFullScreenGameView.ts:279, 302).</summary>
    public const int DealtFirst = 2;

    /// <summary>The most cards a seat has face up: one turned from the first two, then one a street.</summary>
    public const int MostFaceUp = 4;

    public const int MinimumPlayers = 2;

    /// <summary>A table of Xì Tố has five seats (AloneCreateTableView.ts:97).</summary>
    public const int MaximumPlayers = 5;

    /// <summary><c>rh</c> of a result row: 0 "Mậu thầu" … 8 "Thùng Phá Sảnh", 9 "TPS Thượng" (AloneXitoFullScreenGameView.ts:162-166).</summary>
    public const int HighestLabel = 9;

    /// <summary>The turn bar the client draws: a literal 20 s, taken from no frame (AlonePokerFullScreenGameView.ts:889).</summary>
    public const long TurnBarMilliseconds = 20_000;

    /// <summary>The client's own bar to choose the card to turn up, after its deal animation: 10 s (AloneXitoFullScreenGameView.ts:408).</summary>
    public const long RevealBarMilliseconds = 10_000;

    /// <summary><c>gS</c> of a 202 at a waiting table: anything but 4 makes the page WAIT (AloneXitoMessageManager.ts:88).</summary>
    public const long WaitingState = 1;

    /// <summary><c>gS</c> of a 202 while a round is played: the page VIEWS it, or resumes it with <c>re</c> (AloneXitoMessageManager.ts:88, 125).</summary>
    public const long PlayingState = 4;

    /// <summary>
    /// A card of Xì Tố, in the client's codes of the 52 (MauBinh_CardLib.ts:46-52): the aces 0-3 and 7 to K, 24-51. The
    /// codes 4-23 (2 to 6) are no card of the game ("Các lá bài từ 2 đến 6 sẽ bị loại bỏ", lc_xito.png).
    /// </summary>
    public static bool IsCard(long code) => code is (>= 0 and <= 3) or (>= 24 and <= 51);
}

/// <summary>
/// <c>pS</c> of a seat: the client's <c>PlayerState</c> (AlonePokerMessageCode.ts:31-36), and 6 for the seat in turn in a
/// snapshot — a row above 5 starts its turn clock (AlonePokerPlayerView.ts:155).
/// </summary>
public enum XiToSeatStatus
{
    None = 0,
    Fold = 1,
    Call = 2,
    Check = 3,
    Raise = 4,
    AllIn = 5,
    ToAct = 6,
}
