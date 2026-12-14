namespace Platform.Protocol.TaiXiu.Classic;

/// <summary>
/// Where Tài Xỉu travels and its command numbers, as the client spells them (docs/HOP-DONG-TAI-XIU.md). The client sends
/// <c>[6, Zone, Plugin, {cmd, …}]</c> on the minigame socket and reads <c>[5, {cmd, …}]</c>, routing every cmd from 1000
/// to 1099 to its Tài Xỉu handler (MiniGameNodeController.ts:898). Numbers collide across games: route by zone and
/// plugin first (CLAUDE.md §8).
/// </summary>
public static class TaiXiuClassicWire
{
    public const string Zone = "MiniGame";

    public const string Plugin = "taixiuPlugin";

    // Client to server (TaiXiuMessageHandler.ts:19-30).
    public const long Bet = 1000;
    public const long Subscribe = 1005;
    public const long SessionDetail = 1007;

    /// <summary>The generation-B clients' "stop watching", sent when the window closes (docs/cong/go88/HOP-DONG-TAI-XIU.md §2, TRH:40-43).</summary>
    public const long Unsubscribe = 1006;
    public const long BetHistory = 1009;
    public const long Chat = 1011;

    /// <summary>The generation-B clients' jackpot history, asked and answered under this number (docs/cong/go88/HOP-DONG-TAI-XIU.md §2, §3.8).</summary>
    public const long JackpotHistory = 1013;

    // Server to client.
    public const long NewRound = 1002;
    public const long Result = 1003;
    public const long Settlement = 1004;
    public const long Totals = 1008;

    /// <summary>
    /// The generation-B lobby icon's update, <c>{cmd:1015, d:{cmd:1002|1008|1004, …}}</c>: a change of the round told to a zone that does not
    /// watch the game (T095/TXMinigameNode.ts:242-263; docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9).
    /// </summary>
    public const long LobbyUpdate = 1015;

    /// <summary>
    /// The generation-B lobby icon's snapshot, <c>{cmd:1016, gS, rmT, tFP, d1..d3?}</c>: the round's clock, and its dice once shown
    /// (T095/TXMinigameNode.ts:221-229; docs/cong/go88/HOP-DONG-TAI-XIU.md §3.9).
    /// </summary>
    public const long LobbySnapshot = 1016;

    /// <summary>The minigame socket's error frame: the client toasts its <c>mgs</c> (MiniGameNodeController.ts:892-897).</summary>
    public const long Error = 1;

    /// <summary>
    /// <c>aid</c>: the asset a bet is in. The client knows one, 1 (TaiXiuGameView.ts:245), and ignores frames about another.
    /// </summary>
    public const long Asset = 1;

    /// <summary><c>eid</c> of each side (TaiXiuGameView.ts:340-341).</summary>
    public const int Tai = 1;

    public const int Xiu = 2;
}
