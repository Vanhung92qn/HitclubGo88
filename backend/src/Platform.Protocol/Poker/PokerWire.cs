namespace Platform.Protocol.Poker;

/// <summary>
/// Poker's own numbers, as the client spells them (docs/HOP-DONG-POKER.md; AlonePokerMessageCode.ts:17-53). Everything else at
/// its table is the shared table vocabulary (<see cref="Tables.TableWire"/>). They travel as room frames
/// <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game id: 750-760 mean this only at a table whose game is Poker, and
/// 699 / 698 / 204 / 5 are shared with every game of the family (CLAUDE.md §8).
/// </summary>
public static class PokerWire
{
    /// <summary>The client's <c>gid</c> (AloneConfig.ts:25).</summary>
    public const int GameId = 6;

    // Server to client (AlonePokerMessageCode.ts:20-24).
    public const long Deal = 750;
    public const long Turn = 751;
    public const long Finish = 752;
    public const long NewStreet = 753;

    /// <summary><c>START_BETTING</c>: the countdown to a deal, <c>{T}</c> in ms (AlonePokerMessageManager.ts:194).</summary>
    public const long BettingCountdown = 754;

    /// <summary>Both ways: 699 {m} buys chips, {uid, m} tells a seat's chips (AlonePokerMessageCode.ts:18).</summary>
    public const long BuyIn = 699;

    // Client to server (AlonePokerMessageManager.ts:18-34): 757 {b} raises b above a call; 758, 759, 760 carry nothing.
    public const long Raise = 757;
    public const long Call = 758;
    public const long Fold = 759;
    public const long Check = 760;

    /// <summary>The owner's BẮT ĐẦU (AlonePokerFullScreenGameView.ts:1951: <c>_autoReady</c> is on for every game but Phỏm).</summary>
    public const long Start = 698;

    /// <summary>A hole: two cards (AlonePokerFullScreenGameView.ts:935, 2267).</summary>
    public const int HoleSize = 2;

    /// <summary>The board: five cards, turned 3, 1, 1 (AlonePokerFullScreenGameView.ts:2326-2426).</summary>
    public const int BoardSize = 5;

    /// <summary>The flop: the board's first three cards.</summary>
    public const int FlopSize = 3;

    /// <summary>The board once the turn is turned: the flop and one card.</summary>
    public const int TurnSize = 4;

    /// <summary>The five cards a hand is made of: <c>ph</c> of a result row (AlonePokerFullScreenGameView.ts:1125-1167).</summary>
    public const int HandSize = 5;

    /// <summary>Cards are codes 0 to 51 (MauBinh_CardLib.ts:46-52): <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51.</summary>
    public const int DeckSize = 52;

    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 9;

    /// <summary><c>rh</c> of a result row: 0 "Mậu thầu" … 8 "Thùng Phá Sảnh", 9 "TPS Thượng" (AlonePokerMessageCode.ts:42-53; AlonePokerFullScreenGameView.ts:2116-2120).</summary>
    public const int HighestLabel = 9;

    /// <summary>The turn bar the client draws: a literal 20 s, taken from no frame (AlonePokerFullScreenGameView.ts:889).</summary>
    public const long TurnBarMilliseconds = 20_000;

    /// <summary><c>gS</c> of a 202 at a waiting table: anything but 4 makes the page WAIT (AlonePokerMessageManager.ts:90).</summary>
    public const long WaitingState = 1;

    /// <summary><c>gS</c> of a 202 while a round is played: the page VIEWS it, or resumes it with <c>re</c> (AlonePokerMessageManager.ts:90, 120).</summary>
    public const long PlayingState = 4;
}

/// <summary>
/// <c>pS</c> of a seat: the client's <c>PlayerState</c> (AlonePokerMessageCode.ts:30-37), and 6 for the seat in turn in a
/// snapshot — a row above 5 starts its turn clock (AlonePokerPlayerView.ts:155).
/// </summary>
public enum PokerSeatStatus
{
    None = 0,
    Fold = 1,
    Call = 2,
    Check = 3,
    Raise = 4,
    AllIn = 5,
    ToAct = 6,
}
