namespace Platform.Protocol.Live;

/// <summary>
/// The generation-B clients' Live socket (Hitclub, Go88; docs/cong/go88/HOP-DONG-LIVE.md §1): the zone the portal's profile names as
/// <c>configLivestream.zoneNameLiveGames</c> (WLGH:84 = T642/WSLiveGamesHandle.ts of the Go88 sources, T643 in Hitclub's), which the client
/// logs in on (WHB:528-532 = T642/WSHandlerBase.ts; :529 in Hitclub), pings on (WLH:25 = T642/WSLiveGameHandle.ts) and sends its commands
/// on, and the code the Live frames carry for a game under maintenance. Frames down are <c>[5, {cmd, …}]</c>, with no plugin and no zone:
/// the client hands every one to every Live listener, which picks it by <c>cmd</c> (WLH:91-103), so Tài Xỉu Live (15xxx) and Xóc Đĩa Live
/// (14xxx) share one socket. The host serves the zone where the Dual zone is, as Sunwin's live pages' (<see cref="LiveWire"/>).
/// </summary>
public static class LiveGenerationBWire
{
    /// <summary>
    /// <c>MiniGame2</c>: the zone the operator's own Live socket speaks for these two games (backend/src/Platform.Infrastructure/Games/Live/
    /// Hit/HitGame.cs, measured live 2026-11-08). The client's Live config has no default for it (T606/LivestreamConfigManager.ts:3-13): the
    /// profile names it.
    /// </summary>
    public const string Zone = "MiniGame2";

    /// <summary>
    /// <c>errC</c> of a game under maintenance (HOP-DONG-LIVE.md §7): the open game shows its maintenance popup, and the lobby marks its
    /// tile from the same frames (T589/LobbyViewController.ts:1655-1671 of the Go88 sources, :1639-1655 of Hitclub's).
    /// </summary>
    public const int Maintenance = 10005;

    /// <summary>
    /// ERROR_MESSAGE, cmd 1 <c>{c, mgs}</c> on the Live socket (MGN:931-968 = T589/MiniGameNode.ts): a non-empty <c>mgs</c> goes up in a
    /// popup, but for the codes the page keeps silent (<see cref="BettingClosed"/>, 3010); "Lỗi khi thực hiện số dư" reads "Bạn không đủ số dư".
    /// </summary>
    public const long Error = 1;

    /// <summary>STOPPING_BET_TIME (GLB:12 = T084/GameLiveBaseData.ts): silent — the page's own countdown says it (MGN:951-953).</summary>
    public const long BettingClosed = 3001;

    /// <summary>
    /// NOT_ENOUGH_MONEY (GLB:13). Tài Xỉu Live's only: Xóc Đĩa Live's page leaves the game on it (T774/XDLiveController.ts:620-626), so that
    /// game says it with <see cref="Refused"/> (the lead of the portals, 2026-12-14).
    /// </summary>
    public const long NotEnoughMoney = 3006;

    /// <summary>
    /// Ours, for every other refusal told in words: the pages name no code for them, and any code MGN does not keep silent shows the words
    /// (MGN:955-962). Not one the pages branch on (1005, 3001, 3006, 3007, 3010, Tài Xỉu MD5's).
    /// </summary>
    public const long Refused = 3000;

    /// <summary>The chat box's longest line, the pages' own default (T097/ChatController.ts:67; T774/ChatXDLiveController.ts:63), told in <c>mLC</c>.</summary>
    public const int MostChatLength = 40;

    /// <summary>A chat line's <c>c</c>: a player's (G T099/TXLiveController.ts:1009; T774/XDLiveController.ts:637).</summary>
    public const long PlayerLine = 0;

    /// <summary>A chat line's <c>c</c> that is neither a player's (0) nor a tip's (999): the pages write it red, without a name.</summary>
    public const long SystemLine = 1;

    /// <summary>A tip's chat line's <c>c</c> (G T099/TXLiveController.ts:1021; T774/XDLiveController.ts:662): the only way a page shows a tip.</summary>
    public const long TipLine = 999;
}
