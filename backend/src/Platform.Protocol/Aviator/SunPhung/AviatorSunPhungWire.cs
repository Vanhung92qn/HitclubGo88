namespace Platform.Protocol.Aviator.SunPhung;

/// <summary>
/// Where Aviator travels and its command numbers, as the client spells them (docs/HOP-DONG-AVIATOR.md). Its socket says zone
/// "XGame", which the gateway serves where it serves the Dual zone (DualWire.XGameZone), plugin <see cref="Plugin"/>, JSON
/// (AviatorNetWorkHandler.ts:73-74, 166). Client sources under Client/assets/aviator/_restored_scripts/.
/// </summary>
public static class AviatorSunPhungWire
{
    /// <summary>GameID.AVIATOR (Client/assets/base/_restored_scripts/r000/Define.ts:426).</summary>
    public const long GameId = 506;

    /// <summary>The one plugin of every request (AviatorNetWorkHandler.ts:73).</summary>
    public const string Plugin = "SunPhungPlugin";

    // AviatorCMD (AviatorNetWorkHandler.ts:27-64). 901 is read and ignored (AviatorDataManager.ts:159-161), 666 only shows
    // under ?SHOW_IT: never sent. 1105 is the same answer as 1967.
    public const long Bet = 900;
    public const long TotalsAndBets = 902;
    public const long StartGame = 904;
    public const long EndGame = 907;
    public const long Jackpot = 908;

    /// <summary>INGAME_GET_JACKPOTS: the jackpot's meter, <c>{ba}</c> (AviatorDataManager.ts:227-231). The client never asks: it is told.</summary>
    public const long JackpotMeter = 207;
    public const long StartFlying = 912;
    public const long Flying = 914;
    public const long CashOut = 1952;
    public const long AutoCashOut = 1953;
    public const long OtherCashOut = 1955;
    public const long Chat = 102;
    public const long Brag = 103;
    public const long ChatHistory = 1969;
    public const long Players = 1106;
    public const long RoomCount = 1967;
    public const long Maintain = 369;

    /// <summary>The panel a brag names for the jackpot (AviatorJackpotObject.ts:233-237): panels are 1 and 2.</summary>
    public const long BragJackpot = 3;

    /// <summary>The mark of a brag line: "Ě rate money" (AviatorChatItemView.ts:242-255).</summary>
    public const char BragMark = 'Ě';

    /// <summary>The mark of a jackpot brag line: "Ř money" (AviatorChatItemView.ts:256-267).</summary>
    public const char JackpotBragMark = 'Ř';
}

/// <summary><c>gS</c> of a table (AviatorController.ts:112-117, 187): below 4 the client counts its rest and moves to betting by itself.</summary>
public enum AviatorSunPhungTablePhase
{
    Rest = 3,
    Betting = 4,
    TakeOff = 5,
    Flying = 6,
}

/// <summary>One moment of the sky on the wire: <c>cL</c>, <c>aL</c>, <c>bId</c>, <c>aId</c> (AviatorController.ts:205-216).</summary>
public readonly record struct AviatorSunPhungMoment(int Lane, int EventLane, int Kind, int Shift);

/// <summary>
/// The numbers a table pins the client's own counts to: <c>gsr</c>, <c>tFS</c>, <c>tfb</c> (AviatorController.ts:197-199), and
/// <c>tfjp</c> (AviatorController.ts:200), how much longer it rests after a round that popped the jackpot — not sent when 0.
/// </summary>
public readonly record struct AviatorSunPhungPace(double Speed, long RestMilliseconds, long BettingMilliseconds, long JackpotRestMilliseconds = 0);

/// <summary>A share of a pop as frame 908 names it (<c>Jws</c>: <c>uid</c>, <c>jW</c>; AviatorController.ts:253-261).</summary>
public readonly record struct AviatorSunPhungJackpotWin(long PlayerId, long Won);

/// <summary>A player's own balance in frame 908 (<c>ps</c>: <c>uid</c>, <c>m</c>; AviatorDataManager.ts:168-181): the client sets it as said.</summary>
public readonly record struct AviatorSunPhungOwnGold(long PlayerId, long Gold);

/// <summary>A share in a pop's detail (<c>wns</c>: <c>dn</c>, <c>bA</c>, <c>wm</c>; AviatorJackpotHistoryPanel.ts:159-166).</summary>
public readonly record struct AviatorSunPhungJackpotWinnerShown(string DisplayName, long Stake, long Won);

/// <summary>
/// A pop as the jackpot's history shows it (<c>items</c>, AviatorJackpotHistoryPanel.ts:145-171): <c>jackpotValue</c>, <c>T</c> (the
/// time, read by <c>new Date(T)</c>: milliseconds), <c>jackpotResult</c> (the round's crash, shown "x" + its digits as they come),
/// <c>sid</c>, and the shares, the largest first: the client numbers them in the order they come.
/// </summary>
public sealed record AviatorSunPhungJackpotPopShown(DateTimeOffset At, long RoundNumber, long Amount, int CrashRate, IReadOnlyList<AviatorSunPhungJackpotWinnerShown> Winners);

/// <summary>A panel's open bet, as a table joined late gives it back (<c>ps</c>, AviatorController.ts:225-233).</summary>
public readonly record struct AviatorSunPhungOpenStake(long Panel, long Stake);

/// <summary>
/// One line of the table's list of bets (<c>r</c>, AviatorDataManager.ts:193-205): a rate or a win not known yet is told
/// as −1, shown "---" (AviatorUserBetItemPanel.ts:117-118).
/// </summary>
public readonly record struct AviatorSunPhungBetLine(string Uid, string DisplayName, long Stake, long Panel, int? Rate, long? Won);

/// <summary>The money line of a table: totals of the round, and who is in the room (<c>ruc</c> pages the list).</summary>
public readonly record struct AviatorSunPhungTotals(long Staked, long Won, long Bettors);

/// <summary>What frame 202 says. Never holds a crash point of a live round: none reaches this type.</summary>
/// <param name="Phase"><c>gS</c>.</param>
/// <param name="RoundNumber"><c>sid</c>.</param>
/// <param name="RemainingMilliseconds"><c>rmT</c>: of the rest, or until the flight while betting (the client takes 3 s off, AviatorController.ts:192-193).</param>
/// <param name="FlownSeconds"><c>T</c>: only in flight (AviatorGamePlay.ts:146).</param>
/// <param name="Rate"><c>rs</c>, in whole hundredths.</param>
/// <param name="Lane"><c>cL</c>.</param>
/// <param name="Feathers"><c>cji</c>.</param>
/// <param name="Results"><c>gr</c>: rates in whole hundredths, oldest first, at most 100.</param>
/// <param name="Bets"><c>r</c>.</param>
/// <param name="Totals"><c>tb</c>, <c>twm</c>, <c>uC</c>.</param>
/// <param name="InRoom"><c>ruc</c>.</param>
/// <param name="OpenStakes"><c>ps</c>: the reader's own bets still open.</param>
public sealed record AviatorSunPhungTable(
    AviatorSunPhungTablePhase Phase,
    long RoundNumber,
    long RemainingMilliseconds,
    double? FlownSeconds,
    int Rate,
    int Lane,
    int Feathers,
    IReadOnlyList<int> Results,
    IReadOnlyList<AviatorSunPhungBetLine> Bets,
    AviatorSunPhungTotals Totals,
    long InRoom,
    IReadOnlyList<AviatorSunPhungOpenStake> OpenStakes);

/// <summary>One line of a player's history (AviatorHistoryBetView.ts:92-115).</summary>
/// <param name="RoundNumber"><c>sid</c>.</param>
/// <param name="CrashRate"><c>mul</c>, the round's crash point; null for a round voided before it flew.</param>
/// <param name="CashRate"><c>aM</c>: the rate cashed at, zero when lost (the client takes the stake from <c>wm</c> then).</param>
/// <param name="Won"><c>wm</c>: what came back, the stake less for a lost bet.</param>
public readonly record struct AviatorSunPhungHistoryLine(long RoundNumber, int? CrashRate, int CashRate, long Won);

/// <summary>One line of the ranking (<c>d</c>, AviatorRankingView.ts:60-69).</summary>
public readonly record struct AviatorSunPhungRankLine(int Rank, string DisplayName, long Money);

/// <summary>One line of who is in the room (<c>ps</c>, AviatorUserInRoomView.ts:98-110).</summary>
public readonly record struct AviatorSunPhungRoomLine(string DisplayName, string Uid, long Money, string AvatarUrl, int Rank);

/// <summary>One line of the chat as the client reads it (AviatorChatController.ts:82-98).</summary>
public readonly record struct AviatorSunPhungChatLine(string DisplayName, string Message);
