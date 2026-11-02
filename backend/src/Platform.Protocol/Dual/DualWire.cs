namespace Platform.Protocol.Dual;

/// <summary>
/// The Dual socket (docs/HOP-DONG-DUAL.md): one socket, zone <c>"ShakeDisk"</c>, that carries several games at once — Bầu
/// Cua Lộc Thú (gid 16) and Xóc Đĩa Tứ Linh (gid 14) side by side (DualSocket.ts:44-60). The client sends
/// <c>[6, Zone, plugin, {cmd, …}]</c> — no gid: the plugin names the game — and reads <c>[5, {cmd, gid, …}]</c>. The
/// requests both games send share these numbers (Define.ts GLOBAL_MESSAGE, 1156-1200); each game's own are its own.
/// Numbers collide across games: route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class DualWire
{
    public const string Zone = "ShakeDisk";

    /// <summary>
    /// The zone Aviator's socket says (AviatorNetWorkHandler.ts:74). The gateway serves it where it serves <see cref="Zone"/>: the
    /// plugin names the game either way (docs/THIET-KE-AVIATOR.md section 4).
    /// </summary>
    public const string XGameZone = "XGame";

    /// <summary>Into a game's table (or the table list): its snapshot, then what it narrates.</summary>
    public const long Subscribe = 1950;

    /// <summary>Out of a game's table.</summary>
    public const long Unsubscribe = 1951;

    /// <summary>Several bets in one request: "đặt lại" and "x2".</summary>
    public const long BetMulti = 1953;

    public const long BetHistory = 1954;

    public const long FetchTop = 1960;

    public const long JackpotHistory = 1963;

    /// <summary>A table's state for a socket that joins it (INGAME_JOIN_TABLE_INFOS).</summary>
    public const long JoinTableInfo = 202;

    /// <summary>
    /// INGAME_USER_LEAVE_AND_JOIN_TABLE (Define.ts:1183): a player came to the table (<c>t:1</c>, <c>p</c> the player) or left
    /// it (<c>t:2</c>, <c>p.uid</c>).
    /// </summary>
    public const long UserLeaveOrJoin = 200;

    /// <summary>
    /// INGAME_USER_CHAT (Define.ts:1182): a chat line of a table, written <c>{cmd, mgs}</c> and told <c>{cmd, uid, mgs}</c>,
    /// shown in a bubble over its writer.
    /// </summary>
    public const long UserChat = 102;

    /// <summary>
    /// ERROR_MESSAGE: DualSocket hands it to every game it carries without reading its gid (DualSocket.ts:105-109).
    /// </summary>
    public const long ErrorMessage = 1;
}
