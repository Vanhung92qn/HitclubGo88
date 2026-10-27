namespace Platform.Protocol.Lieng;

/// <summary>
/// Liêng's own numbers, as the client spells them (docs/HOP-DONG-LIENG.md; AloneLiengMessageCode.ts:16-25). Everything else
/// at its table is the shared table vocabulary (<see cref="Tables.TableWire"/>). They travel as room frames
/// <c>[5, "Simms", rid, {cmd, …}]</c>, which carry no game id: 699-710 mean this only at a table whose game is Liêng — 704
/// is "báo sâm" in Sâm (CLAUDE.md §8).
/// </summary>
public static class LiengWire
{
    /// <summary>The client's <c>gid</c> (Define.ts:354, AloneConfig.ts:24).</summary>
    public const int GameId = 5;

    // Server to client.
    public const long Deal = 700;
    public const long Turn = 701;
    public const long Finish = 702;

    /// <summary><c>START_BETTING</c>: the countdown to a deal, <c>{T}</c> in ms (AloneLiengMessageManager.ts:174).</summary>
    public const long BettingCountdown = 708;

    // Both ways: 699 {m} buys chips, {uid, m} tells a seat's chips; 709 {cs} shows cards, {uid, cs} tells them.
    public const long BuyIn = 699;
    public const long Show = 709;

    // Client to server (AloneLiengMessageManager.ts:19-35): 704 {b} raises b above a call; 705, 706, 710 carry nothing.
    public const long Raise = 704;
    public const long Call = 705;
    public const long Fold = 706;
    public const long Check = 710;

    /// <summary>The owner's BẮT ĐẦU (AlonePokerFullScreenGameView.ts:1951: <c>_autoReady</c> is on for every game but Phỏm).</summary>
    public const long Start = 698;

    /// <summary>A hand: three cards (the client deals itself three, AloneLiengFullScreenGameView.ts:372).</summary>
    public const int HandSize = 3;

    /// <summary>A seat shows two of its cards at the most (AloneLiengFullScreenGameView.ts:733, 760).</summary>
    public const int MostShown = 2;

    /// <summary>Cards are codes 0 to 51 (MauBinh_CardLib.ts:46-52): <c>(face − 1) × 4 + suit</c>, A♠ = 0, K♥ = 51.</summary>
    public const int DeckSize = 52;

    public const int MinimumPlayers = 2;

    public const int MaximumPlayers = 9;

    /// <summary><c>rh</c> of a result row: 0-9 points, 10 "Bộ Đội", 11 "Liêng", 12 "Sáp" (AloneLiengFullScreenGameView.ts:134-138).</summary>
    public const int HighestLabel = 12;

    /// <summary>The turn bar the client draws: a literal 20 s, taken from no frame (AlonePokerFullScreenGameView.ts:889).</summary>
    public const long TurnBarMilliseconds = 20_000;

    /// <summary>The client's own squeeze countdown after its deal animation: 8 s (AloneLiengFullScreenGameView.ts:434).</summary>
    public const long SqueezeMilliseconds = 8_000;

    /// <summary><c>gS</c> of a 202 at a waiting table: anything but 4 makes the page WAIT (AloneLiengMessageManager.ts:90).</summary>
    public const long WaitingState = 1;

    /// <summary><c>gS</c> of a 202 while a round is played: the page VIEWS it, or resumes it with <c>re</c> (AloneLiengMessageManager.ts:90, 117-121).</summary>
    public const long PlayingState = 4;
}

/// <summary>
/// <c>pS</c> of a seat: the client's <c>PlayerState</c> (AlonePokerMessageCode.ts:30-37), and 6 for the seat in turn in a
/// snapshot — a row above 5 starts its turn clock (AlonePokerPlayerView.ts:155).
/// </summary>
public enum LiengSeatStatus
{
    None = 0,
    Fold = 1,
    Call = 2,
    Check = 3,
    Raise = 4,
    AllIn = 5,
    ToAct = 6,
}
