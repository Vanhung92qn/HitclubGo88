namespace Platform.Protocol.Live;

/// <summary>
/// The Sunwin live pages' socket words (docs/THIET-KE-LIVE.md §6.1): the zone they speak and each game's plugin. The zone is served where
/// the Dual zone is (as Aviator's "XGame"), each plugin naming its game.
/// </summary>
public static class LiveWire
{
    /// <summary>The zone the live pages log in, ping and send on (TaiXiuLiveStreamNetwordHandler.ts:64, 77, 103).</summary>
    public const string Zone = "Livestream";

    /// <summary>Tài Xỉu Live's plugin (TaiXiuLiveStreamNetwordHandler.ts:64), gid 305.</summary>
    public const string TaiXiuPlugin = "TaiXiuLivestreamPlugin";

    /// <summary>Xóc Đĩa Live's plugin (bundle xocdia_livestream), gid 306.</summary>
    public const string XocDiaPlugin = "ShakeDiskLivestreamPlugin";

    /// <summary>Tài Xỉu Live's gid.</summary>
    public const short TaiXiuGameId = 305;

    /// <summary>Xóc Đĩa Live's gid.</summary>
    public const short XocDiaGameId = 306;
}
