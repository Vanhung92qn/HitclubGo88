using System.Collections.Immutable;
using Platform.Protocol.House;

namespace Platform.Protocol.XocDia.Classic;

/// <summary>
/// The classic Xóc Đĩa (gid 9, client bundle <c>xocdia</c>) on zone "Simms", its tables house rooms (docs/HOP-DONG-XOC-DIA.md
/// §11, docs/HOP-DONG-PHONG-NHA.md): its tables, their rids, and the numbers of its own frames — the room and lobby numbers it
/// shares with the card tables are <see cref="Tables.TableWire"/>'s. No frame carries a gid: the page at a table reads every frame
/// of its socket as the table's. Client sources under Client/assets/: XV = xocdia/_restored_scripts/r000/
/// XocDiaFullScreenGameView.ts, BGD = base-betting-game/_restored_scripts/r000/BetGameDefine.ts, DEF = base/_restored_scripts/
/// r000/Define.ts, CP = base/_restored_scripts/r001/ChipPanel.ts, CTP = base-tableview/_restored_scripts/r000/
/// CreateTablePopup.ts, PF = xocdia/data/prefab_xocdia.prefab.
/// </summary>
public static class XocDiaClassicWire
{
    /// <summary><c>GameID.XOCDIA</c> (DEF:356).</summary>
    public const long GameId = 9;

    /// <summary>
    /// The stakes of the tables, one table each and in this order (owner, 2026-10-16: fixed tables, "Tạo bàn" and "Chơi nhanh"
    /// join one) — the create-table popup's choices (CTP:87, <c>bet_mapping</c>). A table's index is its place here, its rid the house
    /// room of that index (<see cref="RoomOf"/>). The six of the generation-B tables, whose host parts this version is played on.
    /// </summary>
    public static ImmutableArray<long> Stakes => SevenGates.XocDiaSevenGatesWire.Stakes;

    /// <summary>Seats of every table (<c>Mu</c>): the create-table popup offers 9 or 50; every table has 50 (owner, 2026-10-16).</summary>
    public const long Seats = 50;

    /// <summary>The players the client puts on its seats (PF: 8 player views): the richest; the others are in its players' popup.</summary>
    public const int SeatsShown = 8;

    // XocDia_Message (BGD:22-32). PAY_MONEY (908) is never sent: FINISH_GAME carries the payment, and a second frame would write
    // a second soi cầu entry (XV:847-872, 1473).
    public const long SelfBet = 900;
    public const long OthersBet = 901;
    public const long StartGame = 904;
    public const long FinishGame = 907;

    // GLOBAL_MESSAGE (DEF:1162, 1187, 1190) the table reads beyond the card tables' (TableWire).
    public const long MessageInGame = 7;
    public const long UpdateMoney = 205;
    public const long HiddenUserCount = 1105;

    /// <summary>The gates, by eid (XV:774: <c>my_bet</c> has six): 0 four red, 1 three red, 2 even, 3 three white, 4 four white, 5 odd.</summary>
    public const int Gates = 6;

    /// <summary>The soi cầu keeps the newest 32 results (XV:1491-1493): a join carries as many at most.</summary>
    public const int ResultsShown = 32;

    /// <summary>
    /// The chip slots of the panel (PF:1745-1761, <c>chip_items</c>): a table offers 3 to 5 chips, rising — slots past the list
    /// are hidden, the third chip is the one selected when the panel opens (CP:40, 77-89), and a bet takes the image of the
    /// largest chip not above it (XV:1341-1344).
    /// </summary>
    public const int ChipSlots = 5;

    /// <summary>The fewest chips a table offers: the panel opens on the third (CP:40, 77-79).</summary>
    public const int FewestChips = 3;

    /// <summary>
    /// The words a zero bet is answered with: "đặt lại" and "x2" send one SELF_BET per gate of the last round, <c>v: 0</c>
    /// included (XV:417-447), and the client toasts every ERROR_MESSAGE but this one (XV:873-878).
    /// </summary>
    public const string InvalidBet = "Cược không hợp lệ";

    /// <summary>
    /// The client's own words for a line too long: it shows them only over its own player's place (BetGamePlayerView.ts:395),
    /// so they are told to the writer alone, as Tứ Linh's.
    /// </summary>
    public const string ChatTooLong = "Không được chat quá dài!";

    /// <summary>The characters the table's chat box takes (PF:23971, its EditBox's <c>_maxLength</c>): a line longer is no client's.</summary>
    public const int ChatLength = 150;

    /// <summary>The rid of table <paramref name="table"/>: 2.1e9 + 9 × 10,000 + its index (docs/HOP-DONG-PHONG-NHA.md §2).</summary>
    public static long RoomOf(int table) =>
        table >= 0 && table < Stakes.Length
            ? HouseRoomId.Of(GameId, table)
            : throw new ArgumentOutOfRangeException(nameof(table), table, $"A table is 0 to {Stakes.Length - 1}.");
}

/// <summary>
/// <c>gS</c> of a table (XV:767-776): 4, 5 or 6, the client counts the bets down from <c>rmT</c>; anything else, it waits for
/// START_GAME. It tells 4, 5 and 6 apart in nothing: the server sends 4, as Tứ Linh's.
/// </summary>
public enum XocDiaClassicPhase
{
    /// <summary>No bets now: the client waits for START_GAME.</summary>
    Waiting = 0,

    /// <summary>Taking bets: the client counts <c>rmT</c> down to the close.</summary>
    Betting = 4,
}

/// <summary>What one player holds on one gate: <c>{eid, v}</c>.</summary>
public readonly record struct XocDiaClassicStake(int Gate, long Amount);

/// <summary>
/// A player at the table as INGAME_JOIN_TABLE_INFOS lists it (XV:777-788): the client keeps its players richest first by
/// <see cref="Gold"/> (XV:954-964), seats the eight richest but itself, finds itself by its display name (XV:993) and a player
/// by its uid — the lobby's uid, the player id.
/// </summary>
/// <param name="Bets">What the player holds on each gate this round, IN ALL (setCurrentBetState, XV:903-929); empty between rounds.</param>
public sealed record XocDiaClassicPlayer(long PlayerId, string DisplayName, long Gold, string AvatarUrl, IReadOnlyList<XocDiaClassicStake> Bets);

/// <summary>Everything INGAME_JOIN_TABLE_INFOS (202) carries for one socket that joins a table.</summary>
/// <param name="RemainingMilliseconds">Of the bets, while <see cref="XocDiaClassicPhase.Betting"/>; 0 otherwise.</param>
/// <param name="GateTotals">What lies on each of the six gates this round, by eid: the totals the table shows (XV:1305-1316).</param>
/// <param name="Players">The players listed at the table, the joining one among them.</param>
/// <param name="HiddenPlayers">Players at the table not listed: the client adds them to the count it shows (<c>ruc</c>, XV:686-689).</param>
/// <param name="Chips">The table's chips, rising (<see cref="XocDiaClassicWire.ChipSlots"/>).</param>
/// <param name="Results">
/// The newest results for the soi cầu — each the white coins of a round, 0 to 4 — oldest first, at most
/// <see cref="XocDiaClassicWire.ResultsShown"/>: the client starts its list again from them on every join (XV:894-901, 1058-1083).
/// </param>
public sealed record XocDiaClassicTable(
    XocDiaClassicPhase Phase,
    long RemainingMilliseconds,
    IReadOnlyList<long> GateTotals,
    IReadOnlyList<XocDiaClassicPlayer> Players,
    long HiddenPlayers,
    IReadOnlyList<long> Chips,
    IReadOnlyList<int> Results);

/// <summary>
/// A player whose bets OTHERS_BET tells (XV:1403-1419), with its gold after them. 🔴 <see cref="Totals"/> lists only the gates
/// the player bet on since it was last told, each with what it holds there IN ALL: for a player on a seat the client flies the
/// difference with what it has drawn, for one it does not show it flies a chip for every gate listed with more than 0.
/// </summary>
public sealed record XocDiaClassicBettor(long PlayerId, string DisplayName, long Gold, IReadOnlyList<XocDiaClassicStake> Totals);

/// <summary>A player FINISH_GAME pays, found by display name (XV:1198-1212): its gold once the round is settled, and what the round gave it back.</summary>
public readonly record struct XocDiaClassicPayee(string DisplayName, long Gold, long Returned);

/// <summary>A gate that won, and the players shown at the table who had bet on it: their chips fly back to them (XV:1234-1244).</summary>
public sealed record XocDiaClassicWinningGate(int Gate, IReadOnlyList<long> PlayerIds);

/// <summary>A player's gold as INGAME_UPDATE_MONEY sets it on its place (XV:620-626).</summary>
public readonly record struct XocDiaClassicGold(long PlayerId, long Gold);
