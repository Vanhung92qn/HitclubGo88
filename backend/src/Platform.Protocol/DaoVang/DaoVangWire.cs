namespace Platform.Protocol.DaoVang;

/// <summary>
/// Where Đào Vàng travels and its command numbers, as the Go88 and Hitclub clients spell them
/// (docs/cong/go88/HOP-DONG-DAO-VANG.md §3, §5; the two clients' code is the same line for line, §0). The client sends
/// <c>[6, "MiniGame", "goalMachinePlugin", {cmd, gid, …}]</c> on the minigame socket, as JSON — <c>JSON.stringify</c>,
/// never MessagePack (MineSweeperRequestHandle.ts:41) — and reads <c>[5, {cmd, …}]</c>. Its
/// <c>switch (i.cmd)</c> reads no gid but at 1304 (MineSweeperController.ts:147, :171), so no other minigame frame of these
/// clients may use 1501-1508. Route by zone and plugin first (CLAUDE.md §8).
/// </summary>
public static class DaoVangWire
{
    public const string Zone = "MiniGame";

    /// <summary>The one plugin of every request (MineSweeperRequestHandle.ts:37, 44, 54, 65, 76, 87, 96).</summary>
    public const string Plugin = "goalMachinePlugin";

    /// <summary>The client's game id: <c>DAO_VANG = 230</c> (MessageCardGameHandler.ts), canonical 607.</summary>
    public const long ClientGameId = 230;

    /// <summary><c>aid</c>: the one asset the client plays in (MineSweeperRequestHandle.ts:47, 57, 68, 79, 90).</summary>
    public const long Asset = 1;

    // MineSweeperMessage.ts:1-10.
    public const long Spin = 1501;
    public const long Subscribe = 1502;
    public const long Unsubscribe = 1503;
    public const long UpdatePlaying = 1504;
    public const long PlayerOnline = 1304;
    public const long BigWin = 1506;
    public const long AutoSpin = 1507;
    public const long StopAutoSpin = 1508;

    /// <summary>The minigame socket's error frame: the client toasts its <c>mgs</c> (MineSweeperController.ts:177-179).</summary>
    public const long Error = 1500;
}
