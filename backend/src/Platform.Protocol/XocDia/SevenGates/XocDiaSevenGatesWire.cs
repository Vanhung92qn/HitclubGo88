using System.Collections.Immutable;
using Platform.Protocol.Tables;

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
    /// The stakes of the six players' tables, one table each and in this order (§2.1; owner, 2026-10-16: fixed tables; 2026-12-18:
    /// nine seats each): a row's <c>b</c> in the lobby's 300, the stake a 308 asks a table by. A table's index is its place here, its
    /// rid the house room of that index. The four house rooms come after them (<see cref="FirstHouseRoom"/>).
    /// </summary>
    public static readonly ImmutableArray<long> Stakes = [100, 1_000, 5_000, 10_000, 50_000, 100_000];

    /// <summary>
    /// <c>Mu</c> of a players' table, and the players it takes (§2.1; owner, 2026-12-18, as the real list's "0/9"): below 1e3 the
    /// client lists the row as "b / mM / uC/Mu" (TCX:45, :101-109) and seats the table on its nine places (POS9, XDC:377, :1418-1442).
    /// The tenth player is refused, the table full.
    /// </summary>
    public const long TableSeats = 9;

    /// <summary>The index of the first house room, Long: the rooms of the six tables come first, so their rounds keep their room.</summary>
    public const int FirstHouseRoom = 6;

    /// <summary>The house rooms: Long, Hổ, Sư, Phụng (<see cref="XocDiaSevenGatesHouse"/>).</summary>
    public const int HouseRooms = 4;

    /// <summary>Every room of the version: the six tables, then the four house rooms.</summary>
    public const int Rooms = FirstHouseRoom + HouseRooms;

    /// <summary>
    /// <c>Mu</c> of a house room: at least 1e3 turns the client's "bàn chung" on at both its reads — <c>≥ 1e3</c> in a row (TCX:45),
    /// <c>&gt; 1e3</c> at the table (XDC:377): its seven richest and the player seated, the others behind a count. The client paints the
    /// house rows by their PLACE in the list — Long, Hổ, Sư, Phụng (<c>listImageXDBanChung</c> "1,-1,-2,-3", GameConfigManager.ts:967-976;
    /// TCX:62-93) — and puts them first, by <c>b</c> then <c>Mu</c> (TableListRoomChongQuayNew.ts:189-193): 1001, 1002, 1003, 1004 keep
    /// them in that order whatever the list's order on the wire. A house room takes <see cref="PlayersAtMost"/> players in truth; the
    /// client never refuses a join by <c>Mu</c>.
    /// </summary>
    public static long HouseSeats(XocDiaSevenGatesHouse house) => 1_001 + (long)house;

    /// <summary>The room of a house room: after the six tables.</summary>
    public static int RoomOf(XocDiaSevenGatesHouse house) => FirstHouseRoom + (int)house;

    /// <summary>
    /// The stake of every house room (<c>b</c>, the closing popup's, XDC:402) and the least one bet there: 1,000, as Tứ Linh's rooms
    /// (§2.1). A house row hides it (TCX:46); 1,000 is below <c>banVipMinBet</c> 4,000, so no VIP mark either (TCX:94-100).
    /// </summary>
    public const long HouseStake = 1_000;

    /// <summary>
    /// The chips of every house room, rising: Tứ Linh's thirteen, 1K … 500M (§2.1). The client puts a button and a flying chip of its
    /// own for each, by place (16 buttons and 18 chips in its prefab, more buttons made as needed: XDC:1114-1140, :885-926).
    /// </summary>
    public static readonly ImmutableArray<long> HouseChips =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 500_000_000];

    /// <summary>The players a house room takes: past them a join is refused, the room full (§2.1).</summary>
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

    /// <summary>FETCH_JACKPOT_HISTORY (XM:17): asked <c>{cmd}</c> by the jackpot's history button (XocDiaRequestHandler.ts:22-27), answered <c>{jpl}</c> (XDC:232-233).</summary>
    public const long JackpotHistory = 916;

    /// <summary>JACKPOT_UPDATED (XM:16): the jackpot's meter, <c>{jpa}</c> (XDC:220-230).</summary>
    public const long JackpotUpdated = 917;

    /// <summary>The pops 916 lists at most, newest first ("Hũ Phụng"; as Bầu Cua 2012's 1415).</summary>
    public const int PopsShown = 50;

    /// <summary>The time of a pop in 916's <c>tfeg</c>, in Asia/Ho_Chi_Minh — the client writes it as it comes (TableCellLSHXocDia.ts:73).</summary>
    public const string PopTimeFormat = "dd/MM/yyyy HH:mm:ss";

    /// <summary>The mini slot's cells (XDC:437-446, :643-652; the prefab's four <c>listXocDiaSlotCot</c>), each a figure 0 to 4 — a bowl's white coins.</summary>
    public const int SlotCells = 4;

    /// <summary>UPDATE_BATCH_PLAYER_IN_ROOM (MCH:243): the room's comings and goings, and its count (<c>tTU</c>, GameController.ts:239-254).</summary>
    public const long PeopleChanged = 206;

    /// <summary>The gates, by eid — the order of the prefab's <c>listBtnEntry</c> (§3): 4 red, 3 red, even, 3 white, 4 white, odd, two and two.</summary>
    public const int Gates = 7;

    /// <summary>The soi cầu's results a join carries at most: the client draws the newest 32 (XDC:1340-1347).</summary>
    public const int ResultsShown = 32;

    /// <summary>The page the client asks the players' list by (XDC:145, <c>requestSize</c>): the largest a 915 is answered with.</summary>
    public const int PageSize = 50;

    /// <summary>The characters the table's chat box takes: a line longer is no client's.</summary>
    public const int ChatLength = 150;
}

/// <summary>
/// The four house rooms (§2.1; owner, 2026-12-18, as the real list): their order is the client's paint order (<see
/// cref="XocDiaSevenGatesWire.HouseSeats"/>). Hổ, Sư and Phụng show their rounds' MD5; Phụng alone shows a jackpot, "Hũ Phụng", while it runs.
/// </summary>
public enum XocDiaSevenGatesHouse
{
    /// <summary>Long (ANIMBANLONG): no MD5.</summary>
    Dragon = 0,

    /// <summary>Hổ (ANIMBANHO): MD5.</summary>
    Tiger = 1,

    /// <summary>Sư (ANIMBANSU): MD5.</summary>
    Lion = 2,

    /// <summary>Phụng (ANIMBANPHUNG): MD5.</summary>
    Phoenix = 3,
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
/// <c>uid</c> (XDC:384-390, :612, :627), places it by <c>m</c>, and shows <c>dn</c> and <c>a</c>, a frame of its atlas.
/// </summary>
public sealed record XocDiaSevenGatesPerson(long PlayerId, string DisplayName, long Gold, string Avatar);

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
/// <param name="Seats">
/// <c>Mu</c>: <see cref="XocDiaSevenGatesWire.TableSeats"/> at a players' table, <see cref="XocDiaSevenGatesWire.HouseSeats"/> at a house room.
/// </param>
/// <param name="Md5">The MD5 of the table's newest round, at a room that shows it (Hổ, Sư, Phụng: §4.1); null elsewhere.</param>
/// <param name="Reveal">
/// What hashes to it — <c>rs</c>, the coins and the key — only while that round's bowl is open (<see cref="Opened"/>); null otherwise.
/// </param>
/// <param name="Jackpot">The jackpot's meter at the room that shows one (Phụng, while "Hũ Phụng" runs): <c>iJPG</c> and <c>jpa</c>. Null elsewhere.</param>
/// <param name="Cells">
/// The mini slot's cells of the round whose bowl is open (<see cref="Opened"/>) at the room that shows a jackpot: <c>jSRs</c>. Null otherwise —
/// never while a round takes bets.
/// </param>
/// <param name="Chat">The room's last lines, oldest first: <c>cH</c>. Null or empty, none is sent.</param>
public sealed record XocDiaSevenGatesTable(
    XocDiaSevenGatesPhase Phase,
    long RemainingMilliseconds,
    long Stake,
    IReadOnlyList<long> GateTotals,
    IReadOnlyList<XocDiaSevenGatesPlayer> Players,
    long People,
    IReadOnlyList<long> Chips,
    IReadOnlyList<int> Results,
    int? Opened,
    long Seats,
    string? Md5 = null,
    string? Reveal = null,
    long? Jackpot = null,
    IReadOnlyList<int>? Cells = null,
    IReadOnlyList<TableChatLine>? Chat = null);

/// <summary>
/// A player whose bets OTHERS_BET tells (XDC:1036-1060), with its gold after them. 🔴 <see cref="Totals"/> lists the gates the player
/// bet on since it was last told, each with what it holds there IN ALL: the client flies the difference with what it has drawn.
/// </summary>
public sealed record XocDiaSevenGatesBettor(long PlayerId, long Gold, IReadOnlyList<XocDiaSevenGatesStake> Totals);

/// <summary>
/// A player FINISH_GAME pays, found by uid (XDC:610-640): its gold once the round is settled, and what the round gave it back, the stake
/// included; and its share of a jackpot the round popped (<c>jpa</c>, XDC:627-637), 0 for none.
/// </summary>
public readonly record struct XocDiaSevenGatesPayee(long PlayerId, long Gold, long Returned, long JackpotWon = 0);

/// <summary>
/// What FINISH_GAME shows of the mini slot at the room that shows a jackpot (XDC:641-662): its four cells (<c>jSRs</c>), and the gate a
/// pop lit (<c>jPRId</c>, with <c>iJP</c>) — null when the round did not pop (<c>jPRId</c> −1: the client lets the reels stop, 3 s).
/// </summary>
public sealed record XocDiaSevenGatesSlotShown(IReadOnlyList<int> Cells, int? PoppedGate);

/// <summary>A pop as 916 lists it (TableCellLSHXocDia.ts:33-75): its round's number, its gate, its amount, its local time, its shares.</summary>
public sealed record XocDiaSevenGatesPop(long Gn, int Gate, long Amount, DateTime LocalTime, IReadOnlyList<XocDiaSevenGatesShare> Shares);

/// <summary>A share of a pop as 916 shows it: the name and what it won.</summary>
public readonly record struct XocDiaSevenGatesShare(string DisplayName, long Won);
