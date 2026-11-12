namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// One C5/TechPlay (StreamingTP) live table (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, captured from the real client). The 7 C5
/// live games share the flat-JSON protocol and differ only in these values, so each is one of these records. The data socket
/// uses <see cref="TableId"/>/<see cref="ServerGameId"/>/<see cref="WsBaseUrl"/>; the Dealer video uses
/// <see cref="StreamName"/>/<see cref="GroupId"/>/<see cref="VideoPage"/> — every value lifted verbatim from that game's
/// client config (e.g. Bầu Cua: C5BCLConfig STREAM_NAME/GROUND_ID/VIDEO_WEB_URL).
/// </summary>
public sealed record C5GameOptions(
    int GameId, string Name, string TableId, string ServerGameId, string WsBaseUrl, string GetTokenUrl,
    string StreamName, string GroupId, string VideoPage, bool VideoHasStreamName)
{
    /// <summary>The game WS URL for an agent token, exactly as the client builds it (C5BCLConfig.getGameURL).</summary>
    public string GameUrl(string agentToken) =>
        $"{WsBaseUrl}?token={agentToken}&tableId={TableId}&gameId={ServerGameId}";

    /// <summary>
    /// The Dealer video player URL on the current web domain (the iframe target), exactly as the game's client builds it
    /// (getBauCuaVideoURL / getVideoStreamURL): the Nanocosmos autoplay page under <paramref name="webBase"/> with the
    /// freshly-minted video <paramref name="token"/>. Tài Xỉu JP's page bakes its stream name in, so it takes only the token.
    /// </summary>
    public string VideoPlayerUrl(string webBase, string token)
    {
        var page = $"{webBase.TrimEnd('/')}/{VideoPage.TrimStart('/')}";
        var jw = Uri.EscapeDataString(token);
        return VideoHasStreamName
            ? $"{page}?stream-name={Uri.EscapeDataString(StreamName)}&jwtoken={jw}&muted=0&platform=browser"
            : $"{page}?jwtoken={jw}&muted=0&platform=browser";
    }

    /// <summary>
    /// The C5 video-token mint (acs config <c>c5_stream_token_api_url</c>, confirmed live): an UNauthenticated
    /// <c>POST {groupId, streamId, site}</c> returns a short-lived (~5 min) Nanocosmos JWT whose domain claim is
    /// <c>site</c>. Shared by every C5 game; the broker mints one per video load so the token is always fresh.
    /// </summary>
    public const string StreamTokenApiUrl = "https://api-csn-s.gameland.today/api/v1/stream/";

    private const string GetToken = "https://sport.azhkthg1.com/?command=get-token";
    private static string Ws(string host) => $"wss://{host}.streamingtp.com/ws";
    private static string Page(string file) => $"internal/livestream_page/{file}";

    /// <summary>
    /// The 7 C5/TechPlay live tables in the lobby. Data socket (host, table, game id) verified from the captured sockets;
    /// the video config (stream name, group id, autoplay page) lifted from each game's client config. Xóc Đĩa JP shares the
    /// xocdia host with Xóc Đĩa (its own socket was deduped behind the same host at capture; confirmed on deploy).
    /// </summary>
    public static IReadOnlyList<C5GameOptions> All { get; } =
    [
        new(323, "C5-BauCua", "77784", "bc_77784", Ws("baucua-api"), GetToken,
            "XpjSI-h4o0U", "c639fc58-878b-414c-9ba3-9536088d430a", Page("c5_baucualive_withautoplay.html"), true),
        // Xóc Đĩa's own autoplay page (c5_xocdialive_withautoplay_03w.html) is gone from the web server (404) and the acs
        // config no longer overrides it; the Xóc Đĩa JP page is a generic Nanocosmos player that plays whatever stream-name
        // it is given, so route 321 through it with 321's own stream (verified live: XpjSI-YY2G2 plays the regular table).
        new(321, "C5-XocDia", "77786", "xd_77786", Ws("xocdia-api"), GetToken,
            "XpjSI-YY2G2", "8a84663e-4778-4512-acb3-60f73cc66209", Page("c5_xdlivejp_withautoplay_0_s.html"), true),
        new(329, "C5-XocDiaJP", "77785", "xd_77785", Ws("xocdia-api"), GetToken,
            "XpjSI-MsrYO", "4d0d259f-4fb2-4254-9d97-1aba8d5da238", Page("c5_xdlivejp_withautoplay_0_s.html"), true),
        new(322, "C5-Sicbo", "77783", "sb_77783", Ws("sicbo-api"), GetToken,
            "XpjSI-gzDej", "9cb5fda4-cd6c-4279-a9d6-eefa396b2d92", Page("c5_sicbolive_withautoplay_17w_s.html"), true),
        new(327, "C5-TaiXiuJP", "77782", "sb_77782", Ws("api"), GetToken,
            "XpjSI-yZJhd", "33d04293-6366-4534-bce4-2e0f4263667d", Page("c5_txjp_withautoplay_01S.html"), false),
        new(320, "C5-RongHo", "314", "dt_314", Ws("dragon-api"), GetToken,
            "XpjSI-HKkpS", "cf643c83-2132-4e7e-8a43-a9f9267ab3ad", Page("c5_rongholive_withautoplay_04S.html"), true),
        new(324, "C5-Baccarat", "77778", "bacca_77778", Ws("baccarat-api"), GetToken,
            "XpjSI-G2lCE", "28859792-d423-45e9-ac2f-b4065415d93e", Page("c5_bcrlive_withautoplay_03w_s.html"), true),
    ];
}
