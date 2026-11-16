namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>
/// One C5 version of Xóc Đĩa as the shared page parts serve it (docs/THIET-KE-XOC-DIA-C5.md §2): its gid, the <c>gameId</c> of its page's
/// socket URL and commands, the table and chat room its opening frame names (the page overwrites its own with them:
/// r000/C5XDLDataManager.ts:176-177), its chat box's longest line, its name in the logs, and the section of its bots' switches
/// (<c>XocDia:C5Live:Bots</c>…: the virtual table, its chat, its top — docs/THIET-KE-XOC-DIA-C5.md §6), and whether its page has the
/// jackpot (329: the two meters, the slot, the jackpot history — §7).
/// </summary>
internal sealed record XocDiaC5Table(
    short GameId, string WireGameId, string TableId, string ChatRoomId, int ChatMostLength, string Name, string BotsSection, bool Jackpot = false);

/// <summary>
/// A C5 version of Xóc Đĩa, as a type: the shared parts are generic over it, so each version is its own service on the host
/// (<see cref="XocDiaC5Hosting.Add{TVersion}"/>) — one host serves 321 and 329 side by side.
/// </summary>
internal interface IXocDiaC5Version
{
    static abstract XocDiaC5Table Table { get; }
}
