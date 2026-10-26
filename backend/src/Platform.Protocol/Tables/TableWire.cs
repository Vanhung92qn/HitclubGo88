namespace Platform.Protocol.Tables;

/// <summary>
/// Where the card tables travel and the numbers every card game of the client's table framework shares, as the client
/// spells them (docs/HOP-DONG-TIEN-LEN.md). On the card-game socket, zone "Simms": lobby requests are
/// <c>[6, Zone, LobbyPlugin, {cmd, …}]</c>; a room is entered with <c>[3, Zone, rid, pwd]</c>, left with
/// <c>[4, Zone, rid]</c> and spoken to with <c>[5, Zone, rid, {cmd, …}]</c>; the server answers <c>[3, …]</c>,
/// <c>[4, …]</c> and <c>[5, {cmd, …}]</c>. A room frame carries NO game id and command numbers collide across games (704
/// is "báo sâm" in Sâm and a raise in Liêng): route by room, never by cmd alone (CLAUDE.md §8).
/// Client sources under Client/assets/: DEF = base/_restored_scripts/r000/Define.ts, GPM = lobby/_restored_scripts/r000/
/// GamePlayManager.ts, TLFS = tlmn/_restored_scripts/r000/TienLenFullScreenGameView.ts.
/// </summary>
public static class TableWire
{
    public const string Zone = "Simms";

    /// <summary>The plugin every lobby request names (GPM:171, 200, 495, 520).</summary>
    public const string LobbyPlugin = "channelPlugin";

    // Request types (DEF:1147-1153): [3, "Simms", rid, pwd] (GPM:100), [4, "Simms", rid] (GPM:225), [5, "Simms", rid, {cmd}] (GPM:333).
    public const long JoinRoomRequest = 3;
    public const long LeaveRoomRequest = 4;
    public const long RoomPluginRequest = 5;

    // Response types (DEF:1139-1144).
    public const long JoinRoomResponse = 3;
    public const long LeaveRoomResponse = 4;
    public const long ExtensionResponse = 5;

    // Lobby commands (DEF:1156-1180), both ways.
    public const long UserInfo = 100;
    public const long TableList = 300;
    public const long PlayersToInvite = 303;
    public const long QuickPlay = 307;
    public const long CreateTable = 308;
    public const long RefreshMoney = 310;
    public const long QuickPlayWithBet = 313;

    /// <summary>
    /// 315, BOOK_ROOM (TableItemView.ts:175-187; GamePlayManager.ts:44-92): C→S <c>{cmd, rid}</c> on the socket of the slot
    /// that holds the table — a table's own id from a row of the list, or the pool of a <c>ri</c> of a game that buys in
    /// (TableViewController.ts:418-433); S→C <c>{cmd, tfb, rid, b, MMBI, mMBI, sid, hpwd}</c> opens the buy-in slider for
    /// <c>tfb</c> ms and its "VÀO BÀN" sends JoinRoom(<c>rid</c>, <c>sid</c>) (TableViewController.ts:446-460;
    /// AloneBookRoomView.ts:96-160).
    /// </summary>
    public const long BookRoom = 315;

    /// <summary>316, CANCEL_BOOKING_ROOM (AloneBookRoomView.ts:141-146): C→S <c>{cmd, rid}</c>, the slider closed without a join. Nothing answers it.</summary>
    public const long CancelBooking = 316;

    // Room commands of every table (DEF:1156, 1166, 1181-1185).
    public const long Error = 1;
    public const long Ready = 5;
    public const long Chat = 102;
    public const long Report = 106;
    public const long SeatChange = 200;
    public const long Snapshot = 202;
    public const long OwnerChange = 203;

    /// <summary>
    /// 204, INGAME_SEND_READY_TO_COUNT_DOWN (DEF:1186): the invitation to say "ready" at a table of the client's family
    /// <c>BaseBettingGame</c> (Mậu Binh, Liêng). Its page, seated, answers with cmd 5 by itself when it is the owner's or
    /// has "auto ready" on, and shows its ready button otherwise — the ONE frame that shows that button — then clears the
    /// round before (AloneBinhMessageManager.ts:136-141; AloneLiengMessageManager.ts:174-179).
    /// </summary>
    public const long ReadyInvite = 204;

    /// <summary>
    /// 698, the owner's START at a table of the family <c>BaseBettingGame</c>: <c>sendReady(this._autoReady ? 698 :
    /// undefined)</c> (AlonePokerFullScreenGameView.ts:1951, 1954) — 698 for every game of the family but Phỏm.
    /// </summary>
    public const long StartNow = 698;

    /// <summary>
    /// 699, BUY_IN of the family <c>BaseBettingGame</c> (BaseMessageClass.ts:36-41): C→S <c>{cmd, m}</c> — the chips the
    /// player buys ON TOP of what the seat has, a choice of the slider from <c>mMBI</c> to <c>MMBI</c>; S→C <c>{cmd, uid, m}</c>
    /// — the seat's chips after it, absolute (<c>_money = m</c>, AlonePokerFullScreenGameView.ts:742-747). The frame's own
    /// command at a table of the table stack (docs/THIET-KE-VI-BAN.md §8 K1).
    /// </summary>
    public const long BuyIn = 699;

    /// <summary><c>aid</c>: the asset a table plays in. The client sends 1 everywhere (GPM:165, 180, 194, 518) and reads none back.</summary>
    public const long Asset = 1;

    /// <summary>
    /// The one refusal of LeaveRoom the client understands: compared with <c>==</c> to index 5 of <c>[4, false, …]</c>, and
    /// then it reconnects and resumes its game (TLFS:540). Any other text with <c>false</c> makes it LEAVE while its seat is
    /// still dealt in. Byte for byte the client's literal: never reword it, never normalise it.
    /// </summary>
    public const string CannotLeaveWhilePlaying = "Bạn không thể rời phòng khi đang chơi";

    /// <summary>
    /// Room numbers from here up are POOL numbers — a (game, stake, seats) to be matched into a table by the host that
    /// owns tables — never a table's own id, which stays below (docs/THIET-KE-P6.md §5.8). The client only carries the
    /// number from <c>ri.rid</c> back into JoinRoom (TableViewController.ts:419-434, GPM:94-102).
    /// </summary>
    public const long FirstPoolNumber = 2_000_000_000;

    /// <summary>
    /// A player on the wire: <c>uid</c>, the same text cmd 100 carries — the client finds its own seat by comparing the two
    /// with <c>==</c> (TLFS:635-637, 676). One spelling for every frame, so the two can never drift apart.
    /// </summary>
    public static string Uid(long playerId) =>
        playerId > 0
            ? playerId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : throw new ArgumentOutOfRangeException(nameof(playerId), playerId, "A player id is positive.");
}

/// <summary>
/// <c>gS</c> of a table snapshot (cmd 202). The client reads two things of it (TLFS:668-669, 699-700): 3 or 4 means "a game
/// is running" (it becomes a viewer, or resumes with <c>re: 1</c>), and above 1 at a table of more than two seats it shows
/// the other players' names. Which number means what beyond that is this server's own definition.
/// </summary>
public enum TablePhase
{
    /// <summary>No game is running, or its result is still on screen: the client waits, names hidden at a four-seat table.</summary>
    Waiting = 1,

    /// <summary>A game is running.</summary>
    Playing = 3,
}
