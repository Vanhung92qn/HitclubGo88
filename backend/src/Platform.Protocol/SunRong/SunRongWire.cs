namespace Platform.Protocol.SunRong;

/// <summary>
/// Where Sun Rồng travels and its command numbers, as the client spells them (docs/HOP-DONG-SUN-RONG.md). Its socket says zone
/// "XGame", which the gateway serves where it serves the Dual zone (DualWire.XGameZone), plugin <see cref="Plugin"/>, JSON
/// (SDBNetworkHandler.ts:144, 166, 253-255). Client sources under Client/assets/superdragonball/_restored_scripts/r001/.
/// </summary>
public static class SunRongWire
{
    /// <summary>GameID.SUPERDRAGONBALL (Client/assets/base/_restored_scripts/r000/Define.ts:425).</summary>
    public const long GameId = 501;

    /// <summary>The one plugin of every request (SDBNetworkHandler.ts:253).</summary>
    public const string Plugin = "DragonWheelPlugin";

    // SDB_Message (SDBNetworkHandler.ts:28-48). 1950, 1951, 1953, 1954, 1960 and 1963 are DualWire's numbers too. The client
    // never sends 1955-1957, 1961, 1962, 1964-1967 or 1969; 1961 (SEND_TIP), 1965 (SESSION_ANALYTIC) and 1969 (VERSION) are
    // never sent to it either.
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
    public const long SlotMachineResult = 1962;
    public const long JackpotHistory = 1963;
    public const long UpdateSessionInfo = 1964;
    public const long UserCount = 1967;
    public const long Players = 1968;

    /// <summary>The client's own version (SDBViewController.ts:64): any other forces its "update" screen (SDBViewController.ts:1022-1030).</summary>
    public const string ClientVersion = "1.0.2";

    /// <summary>The ranking the client asks for, and the only one it shows (SDBNetworkHandler.ts:214; SDBViewController.ts:682-686).</summary>
    public const string TopKind = "BET";

    /// <summary>
    /// The most results <c>htr</c> carries: the client keeps the last 109, and its loop starts at −1 — a TypeError — when it is
    /// given exactly 108 (SDBViewController.ts:552).
    /// </summary>
    public const int MostResults = 109;

    /// <summary>The length that breaks the client's results loop (SDBViewController.ts:552).</summary>
    public const int BrokenResultCount = 108;

    // The colours by code (1..7, the rules' Gem), as the client names its bet buttons (prefab entry_name) and its results
    // (SDBViewController.ts:996-1013; SDBLastSoiCau.ts:56-77; Jackpot_SlotMachineItemView.ts:66-68).
    private static readonly string[] GemNames = ["", "YELLOW", "PINK", "RED", "PURPLE", "BLUE", "GREEN", "WHITE"];

    /// <summary>
    /// The chips of the client's own panel (SDBViewController.ts:958), sent as <c>coins</c> for the dual screen's shared panel
    /// (SDBViewController.ts:709, 715 → ChipPanel.initChipPanel).
    /// </summary>
    public static IReadOnlyList<long> Chips { get; } = [1_000, 5_000, 10_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 50_000_000];

    /// <summary>The client's name of colour <paramref name="code"/> (1..7).</summary>
    public static string GemName(int code) =>
        code is >= 1 and <= 7 ? GemNames[code] : throw new ArgumentOutOfRangeException(nameof(code), code, "A gem code is 1 to 7.");

    /// <summary>The code (1..7) of a colour the client names; exact, as the client spells it.</summary>
    public static bool TryReadGem(string? name, out int code)
    {
        for (code = 1; code < GemNames.Length; code++)
        {
            if (string.Equals(GemNames[code], name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        code = 0;
        return false;
    }
}

/// <summary>Where a round is, as the table frame (1950) tells it (SDBViewController.ts:565-599).</summary>
public enum SunRongTableStatus
{
    /// <summary>Betting: the client counts <see cref="SunRongTable.CountdownSeconds"/> down; the wheel rests on the last result.</summary>
    Betting = 1,

    /// <summary>The wheel is turning to this round's result.</summary>
    Resulting = 2,

    /// <summary>This round's result is out; the next round has not opened (or the game is paused).</summary>
    Ended = 3,

    /// <summary>No betting and no result to show: a round being voided. The wheel rests on the last result.</summary>
    Waiting = 4,
}

/// <summary>A colour's odds as the bet buttons print them, "1 : <see cref="Rate"/>" (<c>odds</c>, SDBBetButton.ts:92-94).</summary>
public readonly record struct SunRongOdds(int GemCode, int Rate);

/// <summary>What a colour holds this round, everybody's (<c>bs</c>: <c>v</c>, and <c>uC</c> in the table; SDBViewController.ts:464-478, 515-526).</summary>
public readonly record struct SunRongGateTotal(int GemCode, long Stake, long Players);

/// <summary>What the reader holds on a colour this round: a total, never what was just added (SDBBetButton.ts:196-203).</summary>
public readonly record struct SunRongOwnStake(int GemCode, long Stake);

/// <summary>One past result of the soi cầu (<c>htr</c>: <c>result</c>, <c>sessionId</c>, <c>st</c>; SDBViewController.ts:552-559).</summary>
public readonly record struct SunRongResult(long RoundNumber, int GemCode, DateTimeOffset At);

/// <summary>Where the wheel rests or turns to, and how it comes to rest (<c>resultIndex</c> or <c>lastResultIndex</c>, <c>anim</c>).</summary>
public readonly record struct SunRongWheelAt(int Segment, int StopStyle);

/// <summary>The jackpot slot's three gems, by code, left to right (<c>jackpotResultRaw</c>: "RED,WHITE,GREEN").</summary>
public readonly record struct SunRongGems(int First, int Second, int Third);

/// <summary>
/// What frame 1950 says (docs/HOP-DONG-SUN-RONG.md §5.1). Never holds a result the client may not see yet: the current round's
/// segment only once it turns, its gems only once it ended.
/// </summary>
/// <param name="RoundNumber"><c>sessionId</c>.</param>
/// <param name="CountdownSeconds"><c>timeBetCountdown</c>: positive only while betting.</param>
/// <param name="Odds"><c>odds</c>: the seven colours.</param>
/// <param name="Gates"><c>bs</c>: the seven colours, everybody's.</param>
/// <param name="Own"><c>b</c>: the reader's own totals this round.</param>
/// <param name="Results"><c>htr</c>: settled rounds, oldest first.</param>
/// <param name="JackpotAmount"><c>jackpotAmount</c>, when the table knows one.</param>
/// <param name="Wheel">This round's turn (<see cref="SunRongTableStatus.Resulting"/>, <see cref="SunRongTableStatus.Ended"/>), else the last round's.</param>
/// <param name="SpinSecondsLeft"><c>second</c>: how long the turn has left (<see cref="SunRongTableStatus.Resulting"/> only).</param>
/// <param name="Gems">The gems of the round <see cref="Wheel"/> belongs to — never of a round still turning.</param>
public sealed record SunRongTable(
    long RoundNumber,
    SunRongTableStatus Status,
    long CountdownSeconds,
    IReadOnlyList<SunRongOdds> Odds,
    IReadOnlyList<SunRongGateTotal> Gates,
    IReadOnlyList<SunRongOwnStake> Own,
    IReadOnlyList<SunRongResult> Results,
    long? JackpotAmount,
    SunRongWheelAt Wheel,
    double? SpinSecondsLeft,
    SunRongGems? Gems);

/// <summary>
/// The reader's own line of a result frame (<c>wns</c>: <c>uid</c>, <c>wm</c>, <c>m</c>, <c>jW</c>; SDBViewController.ts:646-652).
/// </summary>
/// <param name="Returned">What the round gave back, stake included, the jackpot share included (<c>wm</c>).</param>
/// <param name="Balance">The main balance after the settlement and the share (<c>m</c>).</param>
/// <param name="JackpotWon">The jackpot share (<c>jW</c>), part of <see cref="Returned"/>.</param>
public readonly record struct SunRongFinishLine(long PlayerId, long Returned, long Balance, long JackpotWon);

/// <summary>One line of the reader's bet history (SDBViewController.ts:398-429; SDBBetHistoryItemView.ts:41-61).</summary>
/// <param name="RoundNumber"><c>sid</c>.</param>
/// <param name="GemCode"><c>rs</c>: the colour the wheel stopped on; null for a round voided before it turned.</param>
/// <param name="At"><c>et</c>: when the player first bet.</param>
/// <param name="Net"><c>wm</c>: what came back less what was staked — negative for a loss, 0 for a refund.</param>
/// <param name="Stakes"><c>bs</c>: the reader's total on each colour bet.</param>
public sealed record SunRongHistoryLine(long RoundNumber, int? GemCode, DateTimeOffset At, long Net, IReadOnlyList<SunRongOwnStake> Stakes);

/// <summary>One line of the ranking (<c>d</c>: <c>r</c>, <c>dn</c>, <c>m</c>; SDBBetRankView.ts:42-54).</summary>
public readonly record struct SunRongRankLine(int Rank, string DisplayName, long Money);

/// <summary>A share in a pop's detail (<c>wns</c>: <c>dn</c>, <c>bA</c>, <c>wm</c>; r000/SDBJackpotHistoryView.ts:146-153).</summary>
public readonly record struct SunRongJackpotWinnerShown(string DisplayName, long Stake, long Won);

/// <summary>A pop as the jackpot history shows it (r000/SDBJackpotHistoryView.ts:123-162): the colour of its three gems, its shares.</summary>
public sealed record SunRongJackpotPopShown(DateTimeOffset At, long RoundNumber, long Amount, int GemCode, IReadOnlyList<SunRongJackpotWinnerShown> Winners);

/// <summary>One line of who is in the room (<c>ps</c>: <c>dn</c>, <c>uid</c>, <c>m</c>, <c>a</c>, <c>tB</c>; SDBUserOnlinePopup.ts:81-94).</summary>
/// <param name="AvatarUrl"><c>a</c>: must hold "avatar_NN", or the client's match is null (SDBUserOnlinePopupItem.ts:72).</param>
/// <param name="Rank"><c>tB</c>: the place in today's ranking, 0 for none.</param>
public readonly record struct SunRongPlayerLine(string DisplayName, string Uid, long Money, string AvatarUrl, int Rank);

/// <summary>One line of the chat as the client reads it (<c>dn</c>, <c>mgs</c>; SDBChatController.ts:54-93).</summary>
public readonly record struct SunRongChatLine(string DisplayName, string Message);
