namespace Platform.Protocol.Live;

/// <summary>
/// The Sunwin live pages' socket words (docs/THIET-KE-LIVE.md §6.1): the zone they speak, served where the Dual zone is (as Aviator's
/// "XGame"), each plugin naming its game.
/// </summary>
public static class LiveWire
{
    /// <summary>The zone the live pages log in, ping and send on (TaiXiuLiveStreamNetwordHandler.ts:64, 77, 103).</summary>
    public const string Zone = "Livestream";
}
