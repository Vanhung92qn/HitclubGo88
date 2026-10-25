namespace Platform.Protocol.XocDia.TuLinh;

/// <summary>
/// Xóc Đĩa Tứ Linh (gid 14, client bundle <c>xocdiatulinh</c>) on the Dual socket (docs/HOP-DONG-XOC-DIA.md §4–§5): its plugins
/// — a table list and four rooms, each room a plugin — and the numbers of its own frames. The numbers every Dual game shares
/// are <see cref="Dual.DualWire"/>'s. Client sources: GV = xocdiatulinh/_restored_scripts/r001/XocDiaTuLinhGameView.ts,
/// XH = …/XocDiaTuLinhNetworkHandler.ts, STRUCT = xocdiatulinh/_restored_scripts/r000/GameXDTLStruct.ts.
/// </summary>
public static class XocDiaTuLinhWire
{
    /// <summary><c>GameID.XOCDIA_TULINH</c> (Define.ts:358): the client drops every frame of another gid (XH:160-168).</summary>
    public const long GameId = 14;

    /// <summary>The table list (XH:95-101): asked with 1950, answered with the four rooms.</summary>
    public const string TableList = "ShakeDiskPlugin";

    // The four rooms (GV:2564-2567): the client names a room by its plugin, and every request in it carries that name.
    public const string HoangKimLong = "SD_HoangKimLongPlugin";
    public const string HoaChuTuoc = "SD_HoaChuTuocPlugin";
    public const string HaiHuyenVu = "SD_HaiHuyenVuPlugin";
    public const string PhongBachHo = "SD_PhongBachHoPlugin";

    /// <summary>A bet of one chip, <c>{eid, v}</c> — v the amount ADDED (XH:66-77); its answer the bettor's own (GV:952-966).</summary>
    public const long SelfBet = 900;

    /// <summary>New chips of the room's bettors and the gates' totals (GV:967-971, 2344-2396).</summary>
    public const long OthersBet = 901;

    /// <summary>A round opens: the client shakes 3 s, then counts the 20 s of betting down itself (GV:972-1006).</summary>
    public const long StartGame = 904;

    /// <summary>The plate is opened (GV:1007-1037).</summary>
    public const long FinishGame = 907;

    /// <summary>The money moved (GV:1038-1053, 1665-1695).</summary>
    public const long PayMoney = 908;

    /// <summary>A chat line, <c>{mgs}</c> in and <c>{uid, mgs}</c> out: shown as a bubble over its writer's seat (GV:553-561, 1526-1544).</summary>
    public const long Chat = 102;

    /// <summary>
    /// The client's own words for a line too long: it shows them only over its own player's seat (GV:1530) — the original server
    /// sent them as the writer's chat line, and every other client hid it.
    /// </summary>
    public const string ChatTooLong = "Không được chat quá dài!";

    /// <summary>
    /// A player comes into the room's list (<c>t</c> 1, with <c>p{uid, dn, m, a}</c>) or leaves it (<c>t</c> 2, <c>p{uid}</c>):
    /// the client keeps its list richest first and seats the eight richest others (GV:824-866, 1707-1775).
    /// </summary>
    public const long JoinOrLeave = 200;

    /// <summary>The room's people not in the list (<c>ruc</c>): the client adds them to the count it shows (GV:562-564, 1584-1590).</summary>
    public const long HiddenUsers = 1105;

    /// <summary>A page of the room's players (<c>{L, S}</c>), answered with their money and avatars (XocDiaTuLinhUserOnlinePopup.ts:62-84).</summary>
    public const long RoomPlayers = 1106;

    /// <summary>Players to invite — inviting is off in the client (XH:152-158); a spinner waits for the answer all the same.</summary>
    public const long PlayersToInvite = 303;

    /// <summary>
    /// USER_INFO (Define.ts:1157): DualSocket hands it to every Dual game open whatever its gid (DualSocket.ts:107); Tứ Linh's
    /// sets the player's money from it and has its table list show the player's name, money and avatar (GV:629-655,
    /// TableListViewTuLinh.ts:98-107) — and closes the game when it carries <c>lr</c>, or <c>lg</c> with a gid other than 12.
    /// </summary>
    public const long UserInfo = 100;

    /// <summary>
    /// A round in play, for a snapshot: the client tests <c>gS</c> for 4, 5 or 6 and then counts <c>rmT</c> down with betting
    /// open (GV:747-749); what each number meant to the original server is not known (docs/HOP-DONG-XOC-DIA.md §5.4).
    /// </summary>
    public const long Playing = 4;

    /// <summary>Anything else: the client waits for the next round (GV:751).</summary>
    public const long Waiting = 0;

    /// <summary>
    /// The chips the client's panel shows (GV:244), sent with every snapshot: a list shorter than these thirteen is ignored
    /// (GV:789), and the panel keeps its list when the first value is the same (ChipPanel.ts:83).
    /// </summary>
    public static IReadOnlyList<long> Chips { get; } =
        [1_000, 5_000, 10_000, 50_000, 100_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000, 100_000_000, 500_000_000];
}
