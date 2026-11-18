namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// One C5/TechPlay (StreamingTP) live table (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, captured from the real client). The 7 C5
/// live games share the flat-JSON protocol and differ only in these values, so each is one of these records. The data socket
/// uses <see cref="TableId"/>/<see cref="ServerGameId"/>/<see cref="WsBaseUrl"/>; the Dealer video uses
/// <see cref="StreamName"/>/<see cref="GroupId"/>/<see cref="VideoPage"/> — every value lifted verbatim from that game's
/// client config (e.g. Bầu Cua: C5BCLConfig STREAM_NAME/GROUND_ID/VIDEO_WEB_URL).
/// <para>
/// <see cref="HasLightning"/> (live-core-11): the table's Dealer names multipliers once a round's betting is locked (its
/// <c>multipliers</c>, 101 'locked' … 'starting' and each history row) and the game's rules pay by them: the feed keeps them on the round
/// (<c>game.live_round.lightning</c>) and records the round's result as '&lt;result&gt;|&lt;lightning&gt;' (Platform.Core.Live.LiveLightning).
/// A lane turns it on on its own table's line; off, the feed reads no multipliers.
/// </para>
/// <para>
/// <see cref="SlotLightning"/> (live-core-15): the table's lightning is not named in <c>multipliers</c> but read from its jackpot SLOT by the
/// lane's own rule (Xóc Đĩa JP 329: three reels of one number X multiply the bonus gate's winnings by X — the owner, 2026-11-18, "như
/// upstream"). The slot rides the 101 frames from 'locked' on, unchanged to the result (capture of 16/11): the feed records the lock with the
/// slot's lightning there, and the result — still from the 104, which alone carries the pop flag and the pop's pool — as
/// '&lt;result&gt;|&lt;lightning&gt;' with the lightning of the slot this connection saw for the round (a history row: of its
/// <c>minislot</c>). No slot read, or one the rule cannot read (null) ⇒ nothing recorded: the round voids and refunds, never pays without
/// its multiplier. The rule gives null (not readable), "" (none) or a lightning in its one form. Needs a slotted <see cref="Jackpot"/>;
/// never with <see cref="HasLightning"/>. A lane turns it on on its own table's line.
/// </para>
/// </summary>
public sealed record C5GameOptions(
    int GameId, string Name, string TableId, string ServerGameId, string WsBaseUrl, string GetTokenUrl,
    string StreamName, string GroupId, string VideoPage, bool VideoHasStreamName, C5JackpotShape? Jackpot = null,
    bool HasLightning = false, Func<string, string?>? SlotLightning = null)
{
    /// <summary>Whether the table's results carry a lightning: '&lt;result&gt;|&lt;lightning&gt;' (<see cref="HasLightning"/> or <see cref="SlotLightning"/>).</summary>
    public bool CarriesLightning => HasLightning || SlotLightning is not null;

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
            "XpjSI-MsrYO", "4d0d259f-4fb2-4254-9d97-1aba8d5da238", Page("c5_xdlivejp_withautoplay_0_s.html"), true,
            new C5JackpotShape("grandJP", "minorJP", HasSlot: true), SlotLightning: global::Games.XocDia.C5Jackpot.XocDiaC5JackpotSlot.LightningOf),
        new(322, "C5-Sicbo", "77783", "sb_77783", Ws("sicbo-api"), GetToken,
            "XpjSI-gzDej", "9cb5fda4-cd6c-4279-a9d6-eefa396b2d92", Page("c5_sicbolive_withautoplay_17w_s.html"), true),
        new(327, "C5-TaiXiuJP", "77782", "sb_77782", Ws("api"), GetToken,
            "XpjSI-yZJhd", "33d04293-6366-4534-bce4-2e0f4263667d", Page("c5_txjp_withautoplay_01S.html"), false,
            new C5JackpotShape("jackpot", null, HasSlot: true)),
        new(320, "C5-RongHo", "314", "dt_314", Ws("dragon-api"), GetToken,
            "XpjSI-HKkpS", "cf643c83-2132-4e7e-8a43-a9f9267ab3ad", Page("c5_rongholive_withautoplay_04S.html"), true),
        new(324, "C5-Baccarat", "77778", "bacca_77778", Ws("baccarat-api"), GetToken,
            "XpjSI-G2lCE", "28859792-d423-45e9-ac2f-b4065415d93e", Page("c5_bcrlive_withautoplay_03w_s.html"), true,
            new C5JackpotShape("jackpot", null, HasSlot: false)),
        // Baccarat Long Bảo (Đợt Live 2): table 77779 behind any of the shared hosts (the "game-live" session's capture of 2026-11-17); its
        // video from C5BCRLLB_Define.ts (STREAM_NAME, STREAM_GROUP_ID, STREAM_VIDEO_URL_WEB), minted and played live that day. No jackpot.
        new(328, "C5-BaccaratLongBao", "77779", "bacca_77779", Ws("baccarat-api"), GetToken,
            "XpjSI-Tct8l", "7d6aab0a-8306-4449-9b81-276d8ed046dd", Page("c5_bcrlivelongbao_withautoplay_01w_s.html"), true),
        // Roulette C5 (Roulette C5 lane, docs/THIET-KE-ROULETTE-C5.md §8.3): no 'roulette-api' host — the shared api gate serves table 77886
        // (the capture of 2026-11-17 subscribed 'roul_77886' there and got its frames; the page itself sends 'lctp_roulette_77886'). A
        // lightning table: the Dealer names lucky numbers once a round is locked and the rules pay by them (live-core-11); no jackpot.
        new(435, "C5-Roulette", "77886", "roul_77886", Ws("api"), GetToken,
            "XpjSI-LixfJ", "76073bcb-65cb-492b-ac9c-4592c2ff95f5", Page("c5_roullet_withautoplay_1_s.html"), true,
            HasLightning: true),
    ];
}

/// <summary>
/// How a C5 jackpot table's running meter(s) and slot sit in its frames (docs/THIET-KE-LIVE.md §5.14, captured from each game's real
/// client): which keys of <c>jackpotAmounts</c> hold the meter(s), and whether the round shows a <c>jackpot</c> slot. A table with no
/// jackpot has none of this (its <see cref="C5GameOptions.Jackpot"/> is null) and the feed keeps no jackpot for it.
/// </summary>
/// <param name="GrandKey">The meter key in <c>jackpotAmounts</c> (Baccarat and Tài Xỉu JP <c>jackpot</c>; Xóc Đĩa JP's GRAND tier <c>grandJP</c>).</param>
/// <param name="MinorKey">The second meter key of a two-tier table (Xóc Đĩa JP <c>minorJP</c>); null when the table shows one meter.</param>
/// <param name="HasSlot">
/// Whether the round carries a <c>jackpot</c> slot (Tài Xỉu JP and Xóc Đĩa JP spin reels; Baccarat has none). A table with no slot keeps
/// <see cref="SlotlessRaw"/> as its jackpot_raw at the result, so the pop rule and the pop history still read a non-empty string.
/// </param>
public sealed record C5JackpotShape(string GrandKey, string? MinorKey, bool HasSlot)
{
    /// <summary>
    /// The jackpot_raw a slotless table keeps at its result: a short placeholder so the pop rule is asked (it decides on the result alone)
    /// and the pop recorder's length check passes. Never read by a slotless game's rule — Baccarat decides its pop from the result.
    /// </summary>
    public const string SlotlessRaw = "jp";
}
