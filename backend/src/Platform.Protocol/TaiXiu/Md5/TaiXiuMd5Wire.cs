namespace Platform.Protocol.TaiXiu.Md5;

/// <summary>
/// Where Tài Xỉu MD5 travels and its command numbers, as the generation-B clients spell them (Go88, Hitclub; docs/cong/go88/
/// HOP-DONG-TAI-XIU-MD5.md §1). The client sends <c>["6", Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads
/// <c>[5, {cmd, …}]</c>. Plugin, base command and gid come from <c>GameReplace.TaiXiuMD5Variant</c> (GRV:62 = T607/GameReplaceVariant.ts),
/// the numbers from MCH:57-69 (T642/MessageCardGameHandler.ts; Hitclub T643). Numbers collide with no other game on this plugin, and the
/// plugin with none: route by zone and plugin first (CLAUDE.md §8) — Tài Xỉu 100 is <c>taixiuPlugin</c>.
/// </summary>
public static class TaiXiuMd5Wire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "taixiuKCBPlugin";

    /// <summary>The game as the client numbers it (MCH:101, <c>GAME.TAIXIU_MD5</c>): its REST keys say <c>vgmn_101</c> (MCH:147).</summary>
    public const int ClientGameId = 101;

    // Client to server (TXR = T104/TaiXiuMD5RequestHandle.ts:20-73).
    public const long Subscribe = 2000;

    /// <summary>The window closed (TXR:46-51); also the <c>c</c> of the MD5 error frame (<see cref="ErrorCode"/>).</summary>
    public const long Unsubscribe = 2001;

    public const long Bet = 2002;
    public const long Chat = 2008;
    public const long SessionDetail = 2009;
    public const long JackpotHistory = 2010;

    // Server to client.
    public const long NewRound = 2005;
    public const long Result = 2006;
    public const long Totals = 2007;

    /// <summary>
    /// The lobby icon's snapshot, <c>SUBSCRIBLE_TAIXIU_MD5_LOBBY</c> (MCH:249 Hitclub, 251 Go88): only the MD5 bubble reads it (TXN5:185,
    /// 254-283 = T103/TXMd5MinigameNode.ts); no client sends it — the server tells it from the lobby's 10001 (contract §3.10).
    /// </summary>
    public const long LobbySnapshot = 2011;

    /// <summary>
    /// The lobby icon's update, Tài Xỉu's <c>UPDATE_TO_ZONE</c> (MCH:55), never renumbered: <c>{d:{cmd:2005|2006|2007, …}}</c> (TXN5:185-213).
    /// </summary>
    public const long LobbyUpdate = 1015;

    /// <summary>The minigame socket's error frame: <c>[5,{cmd:1, c, mgs}]</c> (MGN:943-949 = T589/MiniGameNode.ts).</summary>
    public const long Error = 1;

    /// <summary>
    /// <c>c</c> of the MD5 error frame: the client routes <c>c == toWireCmd(UNSUBSCRIBLE)</c> to the MD5 window's popup
    /// (MGN:947-949 ⇒ TXM:268, 286 = T105/TaiXiuMd5Controller.ts) — the same popup as a refunded round's <c>errMsg</c> (TXM:784).
    /// </summary>
    public const long ErrorCode = Unsubscribe;

    /// <summary><c>aid</c>: the one asset the client bets in (TXR:24).</summary>
    public const long Asset = 1;

    /// <summary><c>eid</c> of each side (TXM:614-617, 995-1012).</summary>
    public const int Tai = 1;

    public const int Xiu = 2;
}

/// <summary>
/// What a round's close shows on the MD5 wire (2006, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.3), the same for every zone but what each
/// zone's player gets back: the dice shown (those that pay), the result string <c>rs</c> of those dice, and each side's players.
/// </summary>
public readonly record struct TaiXiuMd5Result(int Die1, int Die2, int Die3, string ResultString, long TaiPlayers, long XiuPlayers);
