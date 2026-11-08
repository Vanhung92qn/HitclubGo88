namespace Platform.Infrastructure.Games.Live.C5;

/// <summary>
/// One C5/TechPlay (StreamingTP) live table (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.3, captured from the real client). The 7 C5
/// live games share the flat-JSON protocol and differ only in these values, so each is one of these records. Verified for
/// Bầu Cua Live: table 77784, server game <c>bc_77784</c>, WS <c>wss://baucua-api.streamingtp.com/ws</c>, token from
/// <c>sport.azhkthg1.com/?command=get-token</c>.
/// </summary>
public sealed record C5GameOptions(
    int GameId, string Name, string TableId, string ServerGameId, string WsBaseUrl, string GetTokenUrl)
{
    /// <summary>The game WS URL for an agent token, exactly as the client builds it (C5BCLConfig.getGameURL).</summary>
    public string GameUrl(string agentToken) =>
        $"{WsBaseUrl}?token={agentToken}&tableId={TableId}&gameId={ServerGameId}";

    private const string GetToken = "https://sport.azhkthg1.com/?command=get-token";
    private static string Ws(string host) => $"wss://{host}.streamingtp.com/ws";

    /// <summary>
    /// The 7 C5/TechPlay live tables in the lobby (host, table and game id verified from the captured sockets; the game id
    /// is the one the WS actually uses). The flat-JSON protocol is shared; only the result format differs per game, which
    /// the mirror stores raw. Xóc Đĩa JP shares the xocdia host with Xóc Đĩa (its own socket was deduped behind the same
    /// host at capture; confirmed on deploy).
    /// </summary>
    public static IReadOnlyList<C5GameOptions> All { get; } =
    [
        new(323, "C5-BauCua", "77784", "bc_77784", Ws("baucua-api"), GetToken),
        new(321, "C5-XocDia", "77786", "xd_77786", Ws("xocdia-api"), GetToken),
        new(329, "C5-XocDiaJP", "77785", "xd_77785", Ws("xocdia-api"), GetToken),
        new(322, "C5-Sicbo", "77783", "sb_77783", Ws("sicbo-api"), GetToken),
        new(327, "C5-TaiXiuJP", "77782", "sb_77782", Ws("api"), GetToken),
        new(320, "C5-RongHo", "314", "dt_314", Ws("dragon-api"), GetToken),
        new(324, "C5-Baccarat", "77778", "bacca_77778", Ws("baccarat-api"), GetToken),
    ];
}
