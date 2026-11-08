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

    /// <summary>Bầu Cua Live (gid 323). The other C5 tables are added as more of these as each is captured.</summary>
    public static C5GameOptions BauCua { get; } = new(
        323, "C5-BauCua", "77784", "bc_77784",
        "wss://baucua-api.streamingtp.com/ws", "https://sport.azhkthg1.com/?command=get-token");
}
