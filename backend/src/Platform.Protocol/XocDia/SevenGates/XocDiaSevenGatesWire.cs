using System.Collections.Immutable;

namespace Platform.Protocol.XocDia.SevenGates;

/// <summary>
/// The Xóc Đĩa of the generation-B clients (Hitclub, Go88; docs/cong/go88/HOP-DONG-XOC-DIA.md), its tables house rooms of the card
/// socket on zone "Simms": the numbers of its own frames — the room and lobby numbers it shares with the card tables are
/// <see cref="Tables.TableWire"/>'s. No frame of a room carries a gid: the page at a table reads every frame of its socket as the
/// table's. The canonical game is 2009 (SevenGates, seven gates); its rooms are of 2009's range, and the client names it 9. Client
/// sources under the Go88 client's <c>assets/</c> (Hitclub's are the same lines, §17): XDC = subgames/xocdia/scripts/T773/
/// XocDiaController.ts, XRH = subgames/xocdia/scripts/T773/XocDiaResponseHandler.ts, XM = scripts/T773/XocDiaMessage.ts, MCH = scripts/T642/MessageCardGameHandler.ts, TCX = scripts/T638/
/// TableCellRoomXocDia.ts, PUM = scripts/T009/PopupUserBauCuaMoreNew.ts.
/// </summary>
public static class XocDiaSevenGatesWire
{
    /// <summary><c>GAME.XOCDIA</c> (MCH:89): the gid of the lobby's rows and of a table found's <c>ri</c>.</summary>
    public const long GameId = 9;

    /// <summary>
    /// <c>Mu</c> on the wire: the least number that turns the client's "bàn chung" on at both its reads — <c>≥ 1e3</c> in a row
    /// (TCX:45), <c>&gt; 1e3</c> at the table (XDC:377): the owner's seven richest and itself seated, the others behind a count
    /// (§2.1). A table seats <see cref="PlayersAtMost"/> in truth; the client never refuses a join by <c>Mu</c>.
    /// </summary>
    public const long Seats = 1001;

    /// <summary>
    /// The stakes of the six tables, one table each and in this order (§2.1; owner, 2026-10-16: fixed tables): a row's <c>b</c> in the
    /// lobby's 300, the stake a 308 asks a table by. A table's index is its place here, its rid the house room of that index.
    /// </summary>
    public static readonly ImmutableArray<long> Stakes = [100, 1_000, 5_000, 10_000, 50_000, 100_000];

    /// <summary>The players a table takes, as Sunwin's classic tables: past them a join is refused, the table full (§2.1).</summary>
    public const int PlayersAtMost = 50;

    /// <summary>The places the client seats at a "bàn chung" (XDC:1538, <c>maxPositionPlayer</c>): its count shows the others (<c>tTU</c> − 8).</summary>
    public const int SeatsShown = 8;

    // XocDiaMessage (XM:2-17).
    public const long SelfBet = 900;
    public const long OthersBet = 901;
    public const long StartGame = 904;
    public const long FinishGame = 907;
    public const long Rebet = 909;
    public const long TableClosed = 910;
    public const long PlayerList = 915;

    /// <summary>UPDATE_BATCH_PLAYER_IN_ROOM (MCH:243): the room's comings and goings, and its count (<c>tTU</c>, GameController.ts:239-254).</summary>
    public const long PeopleChanged = 206;

    /// <summary>The gates, by eid — the order of the prefab's <c>listBtnEntry</c> (§3): 4 red, 3 red, even, 3 white, 4 white, odd, two and two.</summary>
    public const int Gates = 7;

    /// <summary>The soi cầu's results a join carries at most: the client draws the newest 32 (XDC:1340-1347).</summary>
    public const int ResultsShown = 32;

    /// <summary>The page the client asks the players' list by (XDC:145, <c>requestSize</c>): the largest a 915 is answered with.</summary>
    public const int PageSize = 50;

    /// <summary>The characters the table's chat box takes, as Sunwin's classic table's: a line longer is no client's.</summary>
    public const int ChatLength = 150;
}

/// <summary><c>gS</c> of a table (XDC:380-382): 4, 5 or 6 count the bets down from <c>rmT</c>; anything else waits for 904. The server sends 4.</summary>
public enum XocDiaSevenGatesPhase
{
    /// <summary>No bets now: the client waits for 904.</summary>
    Waiting = 0,

    /// <summary>Taking bets: the client counts <c>rmT</c> down to the close.</summary>
    Betting = 4,
}

/// <summary>What one player holds on one gate — or adds to it: <c>{eid, v}</c>.</summary>
public readonly record struct XocDiaSevenGatesStake(int Gate, long Amount);

/// <summary>
/// A person in a room as a list names it — the 202's rows, a 200's <c>p</c>, a 915's rows: the client finds a person by
/// <c>uid</c> (XDC:384-390, :612, :627), places it by <c>m</c>, and shows <c>dn</c> and <c>a</c>.
/// </summary>
public sealed record XocDiaSevenGatesPerson(long PlayerId, string DisplayName, long Gold, string AvatarUrl);

/// <summary>A row of the 202's <c>ps</c>: a person, and what it holds on each gate this round, IN ALL (XDC:349-372); empty between rounds.</summary>
public sealed record XocDiaSevenGatesPlayer(XocDiaSevenGatesPerson Person, IReadOnlyList<XocDiaSevenGatesStake> Bets);

/// <summary>Everything INGAME_JOIN_TABLE_INFOS (202) carries for one socket that joins a table (§4).</summary>
/// <param name="RemainingMilliseconds">Of the bets, while <see cref="XocDiaSevenGatesPhase.Betting"/>; 0 otherwise.</param>
/// <param name="Stake">The table's stake (<c>b</c>): the client says it in the closing popup only (XDC:402; §10).</param>
/// <param name="GateTotals">What lies on each of the seven gates this round, by eid.</param>
/// <param name="Players">The persons listed at the table, the joining one first.</param>
/// <param name="People">Everyone in the room — players and the virtual table's guests: <c>tTU</c>.</param>
/// <param name="Chips">The table's chips, rising.</param>
/// <param name="Results">The white coins of the newest rounds whose bowl was opened, 0 to 4 each, oldest first: <c>tr</c> and <c>trd</c>.</param>
/// <param name="Opened">The white coins of the round whose bowl is open now — its 907 told, the next 904 not yet: <c>rsB</c>. Null otherwise.</param>
public sealed record XocDiaSevenGatesTable(
    XocDiaSevenGatesPhase Phase,
    long RemainingMilliseconds,
    long Stake,
    IReadOnlyList<long> GateTotals,
    IReadOnlyList<XocDiaSevenGatesPlayer> Players,
    long People,
    IReadOnlyList<long> Chips,
    IReadOnlyList<int> Results,
    int? Opened);

/// <summary>
/// A player whose bets OTHERS_BET tells (XDC:1036-1060), with its gold after them. 🔴 <see cref="Totals"/> lists the gates the player
/// bet on since it was last told, each with what it holds there IN ALL: the client flies the difference with what it has drawn.
/// </summary>
public sealed record XocDiaSevenGatesBettor(long PlayerId, long Gold, IReadOnlyList<XocDiaSevenGatesStake> Totals);

/// <summary>A player FINISH_GAME pays, found by uid (XDC:610-640): its gold once the round is settled, and what the round gave it back, the stake included.</summary>
public readonly record struct XocDiaSevenGatesPayee(long PlayerId, long Gold, long Returned);
