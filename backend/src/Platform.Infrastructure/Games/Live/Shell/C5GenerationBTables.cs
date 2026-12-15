namespace Platform.Infrastructure.Games.Live.Shell;

/// <summary>
/// One of the eight C5 tables as a generation-B client knows it (docs/cong/THIET-KE-C5-DOI-B.md §2.10, step C7a): the key its bundle reads
/// its <c>c5Config</c> entry by, the page's id and table number, the chat room its URL names, the gid behind them.
/// </summary>
/// <param name="ConfigKey">The bundle's key in <c>c5Config</c>, exactly as it reads it (<c>hostGameConfig("bauCua")</c>, BC:9071).</param>
/// <param name="PageId">The client's id of the table (<c>lctp_*</c>), its <c>gameId</c>: the game socket's URL names the table by it.</param>
/// <param name="TableId">The table's number, its <c>tableId</c>, as the upstream's own configuration gives it (a number).</param>
/// <param name="ChatRoom">The <c>room_id</c> of its chat socket: the C5 room id its lane registered on the game host.</param>
/// <param name="GameId">The gid of the lane's table.</param>
public sealed record C5GenerationBTable(string ConfigKey, string PageId, int TableId, string ChatRoom, short GameId);

/// <summary>
/// The eight C5 tables of the generation-B clients (docs/cong/THIET-KE-C5-DOI-B.md §2.10, step C7a): what the api's profile hands every
/// bundle in <c>c5Config</c>, the same on Go88 and Hitclub (their eight bundles are byte for byte the same). Here, where both processes see
/// it: the api builds the profile from it, the game host's tests hold it to the rooms the lanes registered and to the dialect's ids.
/// </summary>
public static class C5GenerationBTables
{
    /// <summary>
    /// The balance the page asks before it lets a player chat (<c>UserInfo.gold &lt; balanceRequiredToChat</c> ⇒ "Số dư của bạn phải trên X
    /// để chat", XD:1823-1825): the rooms' rule is more than this (LivestreamChatRules.LeastBalance 50 001 at all eight).
    /// </summary>
    public const long BalanceToChat = 50_000;

    /// <summary>In the order of the client's own configuration (XD:15-133 of each bundle's C5_CONFIGS).</summary>
    public static IReadOnlyList<C5GenerationBTable> All { get; } =
    [
        new("baccarat", "lctp_baccarat_77779", 77779, "baccarat_77779", 328),
        new("bauCua", "lctp_baucua_77784", 77784, "bau_cua_77784", 323),
        new("rongHo", "lctp_dragontiger_314", 314, "dragontiger_314", 320),
        new("baccarat2", "lctp_baccarat_77778", 77778, "baccarat_77778", 324),
        new("sicboBigWin", "lctp_sicbo_77783", 77783, "sicbo_77783", 322),
        new("xocdialbw", "lctp_xocdia_77786", 77786, "xocdia_77786", 321),
        new("rouletteBigWin", "lctp_roulette_77886", 77886, "roulette_77886", 435),
        new("taixiujp", "lctp_sicbo_77782", 77782, "sicbo_77782", 327),
    ];
}
