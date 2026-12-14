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
}
